using System.Globalization;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>
/// Reads a machine's memory while its table is being played, through the plugin in Visual Pinball. The two meet in two
/// small files: one says what to read, and the plugin writes what it finds into the other. Without the plugin there is
/// simply never anything to read. It touches the disk: use it from a worker.
/// </summary>
public sealed class LiveFeed : IDisposable
{
    /// <summary>What Visual Pinball is started with, so that the plugin finds the file that says what to read.</summary>
    public const string Variable = "VPXSTUDIO_LIVE";

    /// <summary>Gaps up to this many bytes are read too, which takes less than another range does.</summary>
    private const uint Gap = 8;
    private const int LongestRange = 1024, MostBytes = 4096, MostRanges = 256;

    private readonly string _folder;
    private readonly string _rom;
    private readonly MemoryMap _map;
    private readonly List<(uint Start, int Length)> _ranges;
    private string? _last;

    private LiveFeed(string folder, string rom, MemoryMap map, List<(uint, int)> ranges)
    {
        _folder = folder;
        _rom = rom;
        _map = map;
        _ranges = ranges;
    }

    public string RequestFile => Path.Combine(_folder, "request");
    private string AnswerFile => Path.Combine(_folder, "answer");

    /// <summary>Asks for what the map of a table's machine says about its games. Null for a table without a machine or one without a map.</summary>
    public static LiveFeed? Open(string program, LocalTable table, string folder)
    {
        if (table.RequiredRom is not { } rom || MemoryMap.Load(program, rom) is not { } map)
        {
            return null;
        }

        var play = map.Play;
        MappedValue?[] single = [play.Players, play.GameOver, play.Balls];
        var addresses = play.Scores.Concat(play.FinalScores).Concat(play.Counters).Concat(single.OfType<MappedValue>())
            .Where(value => value.Coding != ValueCoding.Switches).SelectMany(value => value.Addresses).Distinct().Order().ToList();
        var ranges = new List<(uint Start, int Length)>();
        foreach (var address in addresses)
        {
            if (ranges.Count > 0 && ranges[^1] is var (start, length) && address - (start + (uint)length) <= Gap && address - start < LongestRange)
            {
                ranges[^1] = (start, (int)(address - start) + 1);
            }
            else
            {
                ranges.Add((address, 1));
            }
        }

        if (ranges.Count is 0 or > MostRanges || ranges.Sum(range => range.Length) > MostBytes)
        {
            return null;
        }

        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var feed = new LiveFeed(folder, rom, map, ranges);
        File.WriteAllLines(feed.RequestFile, ranges.Select(range => string.Create(CultureInfo.InvariantCulture, $"{range.Start:x} {range.Length:x}")).Prepend(feed.AnswerFile));
        return feed;
    }

    /// <summary>
    /// What the machine's memory says now. Null when there is nothing new to tell, and also while it changes from one look to
    /// the next: a score is several bytes, and they can be caught half written.
    /// </summary>
    public MachineReading? Read()
    {
        string? line;
        try
        {
            using var file = new FileStream(AnswerFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            line = reader.ReadLine();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var steady = line is not null && line == _last;
        _last = line;
        return steady ? Parse(line!) : null;
    }

    internal MachineReading? Parse(string line)
    {
        // The machine goes by its ROM's name or by another one the user gave it.
        if (line.Split(' ') is not [var game, var rom, var text] || !text.EndsWith('.') || text.Length != (_ranges.Sum(range => range.Length) * 2) + 1
            || !(game.Equals(_rom, StringComparison.OrdinalIgnoreCase) || rom.Equals(_rom, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var bytes = new Dictionary<uint, byte>();
        var at = 0;
        foreach (var (start, length) in _ranges)
        {
            for (uint index = 0; index < length; index++, at += 2)
            {
                if (byte.TryParse(text.AsSpan(at, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
                {
                    bytes[start + index] = value;
                }
            }
        }

        return MachineReading.From(value => SavedMemory.ReadLive(value, _map, bytes), _map.Play);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next game clears it away.
        }
    }
}
