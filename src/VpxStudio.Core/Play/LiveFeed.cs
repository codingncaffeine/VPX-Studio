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
    private readonly string _program;
    private readonly HashSet<string> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private string _rom = "";
    private MemoryMap? _map;
    private List<(uint Start, int Length)> _ranges = [];
    private IReadOnlyList<WatchedRule> _rules = [];
    private string? _last;

    private LiveFeed(string folder, string program)
    {
        _folder = folder;
        _program = program;
    }

    /// <summary>How often each switch on the table has closed since the machine was switched on, by its number. Only those that have.</summary>
    public IReadOnlyDictionary<int, int> Switches { get; private set; } = new Dictionary<int, int>();

    public string RequestFile => Path.Combine(_folder, "request");
    private string AnswerFile => Path.Combine(_folder, "answer");

    /// <summary>
    /// Asks for what the map of a table's machine says about its games. Null for a table without a machine. The ROM that the
    /// table's script names is only the first guess, because some scripts choose between several.
    /// </summary>
    /// <param name="rules">What to keep an eye on besides the game.</param>
    public static LiveFeed? Open(string program, LocalTable table, string folder, MachineRules? rules = null)
    {
        if (table.RequiredRom is null && table.Emulator is null)
        {
            return null;
        }

        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        var feed = new LiveFeed(folder, program);
        if (table.RequiredRom is not { } rom || !feed.Ask(rom, rules))
        {
            // The answer names the machine that is running, and then it is asked about.
            feed.Write("", []);
        }

        return feed;
    }

    /// <summary>Asks about a ROM's machine from now on. False when nothing is known about it, and then nothing changes.</summary>
    private bool Ask(string rom, MachineRules? rules = null)
    {
        if (MemoryMap.Load(_program, rom) is not { } map)
        {
            return false;
        }

        // The game comes first. The rules are read as well where there is room for them.
        var watched = rules?.Rom == rom ? rules.Watched : [];
        var ranges = watched.Count > 0 ? RangesOf(map.Play, watched) : null;
        if (ranges is null)
        {
            watched = [];
            ranges = RangesOf(map.Play, watched);
        }

        if (ranges is null)
        {
            return false;
        }

        Write(rom, ranges);
        (_rom, _map, _ranges, _rules) = (rom, map, ranges, watched);
        return true;
    }

    private void Write(string rom, List<(uint Start, int Length)> ranges)
    {
        // The plugin may be reading it right now.
        var part = RequestFile + ".part";
        File.WriteAllLines(part, ranges.Select(range => string.Create(CultureInfo.InvariantCulture, $"{range.Start:x} {range.Length:x}")).Prepend(rom).Prepend(AnswerFile));
        File.Move(part, RequestFile, overwrite: true);
    }

    private static List<(uint Start, int Length)>? RangesOf(MappedPlay play, IReadOnlyList<WatchedRule> rules)
    {
        MappedValue?[] single = [play.Players, play.GameOver, play.Balls];
        var addresses = play.Scores.Concat(play.FinalScores).Concat(play.Counters).Concat(single.OfType<MappedValue>())
            .Where(value => value.Coding != ValueCoding.Switches).SelectMany(value => value.Addresses).Concat(rules.SelectMany(rule => rule.Place.Addresses)).Distinct().Order().ToList();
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

        return ranges.Count is 0 or > MostRanges || ranges.Sum(range => range.Length) > MostBytes ? null : ranges;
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

            // Each number only ever goes up, so a line that is all there can be used at once.
            if (ParseSwitches(reader.ReadLine()) is { } switches)
            {
                Switches = switches;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var steady = line is not null && line == _last;
        _last = line;
        return steady ? Parse(line!) : null;
    }

    /// <summary>Null for a line that is not all there.</summary>
    internal static IReadOnlyDictionary<int, int>? ParseSwitches(string? line)
    {
        if (line is null || !line.EndsWith('.'))
        {
            return null;
        }

        var switches = new Dictionary<int, int>();
        foreach (var part in line[..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(':') is not [var number, var count] || !int.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var key)
                || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var times))
            {
                return null;
            }

            switches[key] = times;
        }

        return switches;
    }

    internal MachineReading? Parse(string line)
    {
        // The machine goes by its ROM's name or by another one the user gave it.
        if (line.Split(' ') is not [var game, var rom, var text] || !text.EndsWith('.'))
        {
            return null;
        }

        if (!(game.Equals(_rom, StringComparison.OrdinalIgnoreCase) || rom.Equals(_rom, StringComparison.OrdinalIgnoreCase)))
        {
            // Another machine than the one asked about is running. A name that says nothing is not looked up again.
            foreach (var name in new[] { rom, game }.Where(name => name.Length > 0 && !_unknown.Contains(name)))
            {
                try
                {
                    if (Ask(name))
                    {
                        break;
                    }

                    _unknown.Add(name);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // The plugin has the file open. The next look tries again.
                    break;
                }
            }

            return null;
        }

        if (_map is null || text.Length != (_ranges.Sum(range => range.Length) * 2) + 1)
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

        var changes = _rules.Select(rule => SavedMemory.ReadLive(rule.Place, _map, bytes) is { } value && value != rule.Setting.Factory ? MachineRules.ChangeOf(rule.Setting, value) : null);
        return MachineReading.From(value => SavedMemory.ReadLive(value, _map, bytes), _map.Play) with { Rom = _rom, RuleChanges = [.. changes.OfType<RuleChange>()] };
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
