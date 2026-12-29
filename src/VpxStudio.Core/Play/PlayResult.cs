using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Play;

/// <summary>What happened on a machine between switching it on and switching it off again.</summary>
/// <param name="Scores">Every player's score in the last game played. Empty when the machine does not keep them.</param>
/// <param name="Games">How many games were started. Null when the machine does not count them.</param>
/// <param name="Finished">False when the last game was left before its end. Null when it can't be told.</param>
/// <param name="Counted">What the machine counted meanwhile: only what went up, by the counter's key.</param>
public sealed record PlayResult(IReadOnlyList<long> Scores, int? Games, bool? Finished, int? Balls, IReadOnlyDictionary<string, long> Counted)
{
    public int Players => Scores.Count;

    /// <summary>The counters that say what was done in the last game alone, however many were played.</summary>
    public IReadOnlySet<string> LastGame { get; init; } = new HashSet<string>();

    /// <summary>
    /// The player's score in a game for one player.
    /// </summary>
    public long? OwnScore => Scores is [var score] ? score : null;

    /// <summary>Only a game that was played to its end can make a high score. One that can't be told to be over is taken for one.</summary>
    public bool CanBeHighScore => Finished != false;

    /// <summary>
    /// Compares a machine's memory from before and after. Null when no game was played.
    /// </summary>
    /// <param name="before">Null for a machine that was switched on for the first time.</param>
    public static PlayResult? Between(MachineReading? before, MachineReading after)
    {
        var counted = new Dictionary<string, long>(StringComparer.Ordinal);
        if (before is not null)
        {
            foreach (var (key, count) in after.Counters)
            {
                if (after.PerGame.Contains(key))
                {
                    // It says what was done in the last game, whatever it was before.
                    if (count > 0)
                    {
                        counted[key] = count;
                    }
                }

                // A counter that went down was cleared, so there is no telling how far it went up.
                else if (before.Counters.TryGetValue(key, out var old) && count > old)
                {
                    counted[key] = count - old;
                }
            }
        }

        var games = GamesStarted(before, after);
        var changed = after.Scores is { } now && now.Any(score => score > 0) && (before?.Scores is not { } then || !then.SequenceEqual(now));
        if (games is not > 0 && changed && after.Scores!.Count > 1 && after.Scores.Distinct().Count() == 1)
        {
            // The same score for everyone is what some machines show while they wait for a coin.
            changed = false;
        }

        // A machine that saves all its scores as one total. When nothing else counts its games, the total does.
        var total = after.Total;
        var earlier = before?.Total ?? (total?.Count == 1 ? new ScoreTotal(0, 0) : null);
        var hasEnded = total is not null && earlier is not null && total.Count > earlier.Count;
        if (games is not > 0 && !changed && !(hasEnded && GamesKey(after) is null))
        {
            return null;
        }

        var scores = changed ? ForPlayers(after) : [];
        var finished = scores.Count > 0 ? after.GameOver : null;
        if (scores.Count == 0 && games is null or 1 && total is not null && earlier is not null)
        {
            // The total grows when a game is over. With one more score in it, the difference is that score.
            finished = hasEnded ? true : total == earlier ? false : null;
            if (total.Count == earlier.Count + 1 && total.Scores > earlier.Scores)
            {
                scores = [total.Scores - earlier.Scores];
            }
        }

        return new PlayResult(scores, games > 0 ? games : null, finished, after.Balls, counted) { LastGame = after.PerGame };
    }

    /// <summary>
    /// The scores of those who played. Someone who was signed up and never scored did not. While a game is going on the
    /// machine knows how many there are, and what stands in the other places is from before.
    /// </summary>
    private static List<long> ForPlayers(MachineReading after)
    {
        var scored = after.Scores!.ToList().FindLastIndex(score => score > 0) + 1;
        return after.Scores!.Take(after is { GameOver: false, Players: { } players } ? Math.Min(players, scored) : scored).ToList();
    }

    /// <summary>The place a score takes on a list that has the best one first, or null when it takes none.</summary>
    public static int? PlaceOn(IReadOnlyList<long> list, long? score) =>
        score is > 0 && list.Count(better => better >= score) is var above && above < list.Count ? above + 1 : null;

    /// <summary>True when the machine keeps something that tells whether a game was played.</summary>
    public static bool CanTell(MachineReading reading) => reading.Scores is not null || GamesKey(reading) is not null;

    private static int? GamesStarted(MachineReading? before, MachineReading after)
    {
        var key = GamesKey(after);
        if (before is null)
        {
            // Such a machine had no file yet, so it counted from zero.
            return after.Total is not null && key is not null && after.Counters[key] == 1 ? 1 : null;
        }

        return key is not null && before.Counters.TryGetValue(key, out var old) && after.Counters[key] - old is >= 0 and < 1000 and var games ? (int)games : null;
    }

    private static string? GamesKey(MachineReading reading)
    {
        return Find("games started") ?? Find("total plays") ?? Find("total games") ?? Find("total regular plays");

        string? Find(string label) => reading.Counters.Keys.FirstOrDefault(name => name[(name.IndexOf('/', StringComparison.Ordinal) + 1)..] is var own
            && own.StartsWith(label, StringComparison.OrdinalIgnoreCase) && !own.EndsWith(" ended", StringComparison.OrdinalIgnoreCase));
    }
}
