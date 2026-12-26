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
    public IReadOnlyList<long> HighScores { get; init; } = [];

    /// <summary>Reads a memory file, or gives null when the map does not fit it.</summary>
    public static MachineReading? From(byte[] file, MemoryMap map)
    {
        SavedMemory memory;
        try
        {
            memory = new SavedMemory(file, map);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        return From(memory.Read, map.Play);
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
            current ?? All(play.Scores),
            play.Players is { } players && read(players) is > 0 and <= 6 and var known ? (int)known : null,
            over,
            play.Balls is { } balls && read(balls) is > 0 and <= 10 and var each ? (int)each : null,
            counters)
        {
            HighScores = play.HighScores.Select(read).OfType<long>().Where(score => score > 0).OrderDescending().ToList(),
        };

        List<long>? All(IReadOnlyList<MappedValue> values)
        {
            var all = values.Select(read).ToList();
            return all.Count > 0 && all.All(value => value is >= 0) ? all.Select(value => value!.Value).ToList() : null;
        }
    }

    public static string KeyOf(MappedValue counter) => counter.Group + "/" + counter.Label;
}
