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
    /// <summary>A game that is just starting can have no players for a look or two.</summary>
    private const int MostEmpty = 5;
    private const int LongestRange = 1024, MostBytes = 4096, MostRanges = 256;

    private readonly string _folder;
    private readonly string _program;
    private readonly LocalTable _table;
    private readonly Func<string, IEnumerable<ulong>>? _picturesOf;
    private readonly string? _emulator;
    private readonly HashSet<string> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private string _rom = "";
    private MemoryMap? _map;
    private List<(uint Start, int Length)> _ranges = [];
    private IReadOnlyList<WatchedRule> _rules = [];
    private string? _last;

    /// <summary>Whether a machine that runs a program has been seen to wait for a player since it started, and how often it has had no players since.</summary>
    private bool _hasWaited;
    private int _empty;

    private LiveFeed(string folder, string program, LocalTable table, Func<string, IEnumerable<ulong>>? picturesOf, string? emulator)
    {
        _emulator = emulator;
        _picturesOf = picturesOf;
        _folder = folder;
        _program = program;
        _table = table;
    }

    /// <summary>How often each switch on the table has closed since the machine was switched on, by its number. Only those that have.</summary>
    public IReadOnlyDictionary<int, int> Switches { get; private set; } = new Dictionary<int, int>();

    /// <summary>How often each of the pictures that were asked for has come up on the machine's display.</summary>
    public IReadOnlyDictionary<ulong, int> Pictures { get; private set; } = new Dictionary<ulong, int>();

    /// <summary>
    /// The ROM that ran and what its machine sounded like since it was switched on, as the plugin last wrote it. Null
    /// when no machine ran, or the plugin is an older one that does not listen.
    /// </summary>
    public (string Rom, HeardSound Heard)? Sound()
    {
        try
        {
            using var file = new FileStream(AnswerFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            var names = reader.ReadLine()?.Split(' ');
            reader.ReadLine();
            reader.ReadLine();
            return names is [_, { Length: > 0 } rom, ..] && HeardSound.Parse(reader.ReadLine()) is { } heard ? (rom, heard) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string RequestFile => Path.Combine(_folder, "request");
    private string AnswerFile => Path.Combine(_folder, "answer");

    /// <summary>
    /// Asks for what the map of a table's machine says about its games. Null for a table without a machine. The ROM that the
    /// table's script names is only the first guess, because some scripts choose between several.
    /// </summary>
    /// <param name="rules">What to keep an eye on besides the game.</param>
    /// <param name="picturesOf">Gives the pictures to look for on the display of a ROM's machine, each as the sum the plugin makes of it.</param>
    /// <param name="records">Whether the emulator is to record the game, for which <see cref="GameRecording.Prepare"/> has made room.</param>
    public static LiveFeed? Open(string program, LocalTable table, string folder, MachineRules? rules = null, Func<string, IEnumerable<ulong>>? picturesOf = null, bool records = false)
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
        var feed = new LiveFeed(folder, program, table, picturesOf, records ? MachineProcess.LibraryFor(program) : null);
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
        if (MemoryMap.For(_program, _table, rom)?.Live is not { } map)
        {
            return false;
        }

        // The game comes first. The machine's list and the rules are read as well where there is room for them.
        var watched = rules?.Rom == rom ? rules.Watched : [];
        var list = map.Play.HighScores.SelectMany(place => place.Letters.Append(place.Score)).ToList();
        var ranges = RangesOf(map.Play, [.. list, .. watched.Select(rule => rule.Place)]);
        if (ranges is null)
        {
            watched = [];
            ranges = RangesOf(map.Play, list) ?? RangesOf(map.Play, []) ?? RangesOf(map.Play with { Counters = [] }, []);
        }

        if (ranges is null)
        {
            return false;
        }

        Write(rom, ranges.ConvertAll(range => (range.Start + map.LiveOffset, range.Length)), map.Program?.Marks);
        (_rom, _map, _ranges, _rules, _hasWaited, _empty) = (rom, map, ranges, watched, false, 0);
        return true;
    }

    private void Write(string rom, List<(uint Start, int Length)> ranges, IReadOnlyList<ProgramMark>? marks = null)
    {
        // The plugin may be reading it right now.
        var part = RequestFile + ".part";
        File.WriteAllLines(part, ranges.Select(range => string.Create(CultureInfo.InvariantCulture, $"{range.Start:x} {range.Length:x}"))
            .Concat((marks ?? []).Select(mark => string.Create(CultureInfo.InvariantCulture, $"{(mark.IsLoaded ? "program" : "file")} {mark.Address:x} {Convert.ToHexStringLower(mark.Bytes)}")))
            .Concat((_picturesOf?.Invoke(rom) ?? []).Select(picture => $"picture {picture:x16}"))
            .Concat(_emulator is null ? [] : [$"library {_emulator}", $"record {GameRecording.Name}"]).Prepend(rom).Prepend(AnswerFile));
        File.Move(part, RequestFile, overwrite: true);
    }

    internal static List<(uint Start, int Length)>? RangesOf(MappedPlay play, IReadOnlyList<MappedValue> more) => RangesOf(play, more, Gap) ?? RangesOf(play, more, 2 * Gap);

    private static List<(uint Start, int Length)>? RangesOf(MappedPlay play, IReadOnlyList<MappedValue> more, uint gap)
    {
        MappedValue?[] single = [play.Players, play.GameOver, play.Balls, play.HidesScores];
        var addresses = play.Scores.Concat(play.FinalScores).Concat(play.Counters).Concat(single.OfType<MappedValue>())
            .Concat(more).Where(value => value.Coding != ValueCoding.Switches).SelectMany(value => value.Addresses).Distinct().Order().ToList();
        var ranges = new List<(uint Start, int Length)>();
        foreach (var address in addresses)
        {
            if (ranges.Count > 0 && ranges[^1] is var (start, length) && address - (start + (uint)length) <= gap && address - start < LongestRange)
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

            if (ParsePictures(reader.ReadLine()) is { } pictures)
            {
                Pictures = pictures;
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

    internal static IReadOnlyDictionary<int, int>? ParseSwitches(string? line) =>
        ParseCounts(line, text => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : (int?)null);

    internal static IReadOnlyDictionary<ulong, int>? ParsePictures(string? line) =>
        ParseCounts(line, text => ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var sum) ? sum : (ulong?)null);

    /// <summary>Null for a line that is not all there.</summary>
    private static Dictionary<TKey, int>? ParseCounts<TKey>(string? line, Func<string, TKey?> parse) where TKey : struct
    {
        if (line is null || !line.EndsWith('.'))
        {
            return null;
        }

        var counts = new Dictionary<TKey, int>();
        foreach (var part in line[..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(':') is not [var name, var count] || parse(name) is not { } key
                || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var times))
            {
                return null;
            }

            counts[key] = times;
        }

        return counts;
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
        var reading = MachineReading.From(value => SavedMemory.ReadLive(value, _map, bytes), _map.Play) with { Rom = _rom, RuleChanges = [.. changes.OfType<RuleChange>()], Switches = Switches, Pictures = Pictures };
        return _map.Program is null || HasStarted(reading) ? reading : null;
    }

    /// <summary>
    /// While a program starts, its memory is empty at first and then has the last game's scores, which looks like a new game.
    /// So it says nothing until it has waited for a player. The same goes for one that starts again by itself.
    /// </summary>
    private bool HasStarted(MachineReading reading)
    {
        _empty = reading is { GameOver: false, Players: null } ? _empty + 1 : 0;
        _hasWaited = reading.GameOver == true || (_hasWaited && reading.GameOver is not null && _empty < MostEmpty);
        return _hasWaited;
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
