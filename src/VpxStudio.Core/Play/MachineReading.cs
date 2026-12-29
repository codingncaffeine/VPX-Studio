using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Play;

/// <summary>What a machine's saved memory says about the games played on it.</summary>
/// <param name="Scores">Every player's score in the last game. Null when the machine does not keep them.</param>
/// <param name="GameOver">False when the machine was switched off in the middle of a game. Null when it can't be told.</param>
/// <param name="Balls">How many balls a game has.</param>
/// <param name="Counters">What the machine counts, by the name of its group and its own label.</param>
public sealed record MachineReading(IReadOnlyList<long>? Scores, int? Players, bool? GameOver, int? Balls, IReadOnlyDictionary<string, long> Counters)
{
    /// <summary>The machine's own high score list, the best one first. Empty when it keeps none that can be read.</summary>
    public IReadOnlyList<ListedScore> List { get; init; } = [];

    /// <summary>All scores together, for a machine that saves that and no single score.</summary>
    public ScoreTotal? Total { get; init; }

    /// <summary>The ROM of the machine that said this, when it was read from one that is running.</summary>
    public string? Rom { get; init; }

    /// <summary>The rules that were changed since the table was started, when the machine is running.</summary>
    public IReadOnlyList<RuleChange> RuleChanges { get; init; } = [];

    /// <summary>How often each switch has closed and each picture has come up since the machine was switched on.</summary>
    public IReadOnlyDictionary<int, int> Switches { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<ulong, int> Pictures { get; init; } = new Dictionary<ulong, int>();

    /// <summary>The counters that start at zero in every game. The others go on from game to game.</summary>
    public IReadOnlySet<string> PerGame { get; init; } = new HashSet<string>();

    /// <summary>Only the scores of that list.</summary>
    public IReadOnlyList<long> HighScores => List.Select(place => place.Score).ToList();

    /// <summary>Reads a memory file, or gives null when the map does not fit it.</summary>
    public static MachineReading? From(byte[] file, MemoryMap map)
    {
        SavedMemory memory;
        ScoreTotal? total = null;
        try
        {
            if (map.IsFileOnly)
            {
                if (map.Records == 0)
                {
                    return ProgramRecords.Total(file) is { } only ? new MachineReading(null, null, null, null, new Dictionary<string, long>()) { Total = only } : null;
                }

                if (ProgramRecords.Unpack(file, map.Records) is not { } records)
                {
                    return null;
                }

                total = ProgramRecords.Total(file);
                file = [.. records, .. new byte[MemoryMap.Trailer]];
            }

            memory = new SavedMemory(file, map);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        return From(memory.Read, map.Play) with { Total = total };
    }

    /// <summary>Puts together what the map names, with something that reads one value.</summary>
    internal static MachineReading From(Func<MappedValue, long?> read, MappedPlay play)
    {
        bool? over = play.GameOver is { } flag && read(flag) is { } set ? set != 0 : null;

        // Some machines show other things where the scores are once a game is over, and keep the scores elsewhere.
        var current = over == false ? null : All(play.FinalScores);
        var counters = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var counter in play.Counters)
        {
            if (read(counter) is { } count)
            {
                counters.TryAdd(KeyOf(counter), count);
            }
        }

        return new MachineReading(
            play.HidesScores is { } hidden && read(hidden) is > 0 ? null : current ?? All(play.Scores),
            play.Players is { } players && read(players) is > 0 and <= 6 and var known ? (int)known : null,
            over,
            play.Balls is { } balls && read(balls) is > 0 and <= 10 and var each ? (int)each : null,
            counters)
        {
            List = play.HighScores.Select(place => read(place.Score) is > 0 and var score ? new ListedScore(score, Initials(place.Letters)) : null)
                .OfType<ListedScore>().OrderByDescending(place => place.Score).ToList(),
            PerGame = play.Counters.Where(counter => counter.IsPerGame).Select(KeyOf).ToHashSet(StringComparer.Ordinal),
        };

        // Whatever is not plain letters says nothing about who it was.
        string? Initials(IReadOnlyList<MappedValue> letters)
        {
            var all = letters.Select(read).TakeWhile(letter => letter is not (null or 0)).Select(letter => (char)letter!.Value).ToArray();
            return all.All(letter => letter is >= ' ' and <= '~') && all.Any(char.IsAsciiLetterOrDigit) ? new string(all).Trim() : null;
        }

        List<long>? All(IReadOnlyList<MappedValue> values)
        {
            var all = values.Select(read).ToList();
            return all.Count > 0 && all.All(value => value is >= 0) ? all.Select(value => value!.Value).ToList() : null;
        }
    }

    public static string KeyOf(MappedValue counter) => counter.Group + "/" + counter.Label;
}

/// <summary>A score on a machine's own list.</summary>
/// <param name="Initials">Who made it, or null when that is not known.</param>
public sealed record ListedScore(long Score, string? Initials);
