using VpxStudio.Core.Play;

namespace VpxStudio.Core.Online;

/// <summary>A row of a table's board.</summary>
/// <param name="At">When the game ended, in seconds since 1970.</param>
public sealed record BoardScore(long Player, string Initials, int? Avatar, long Score, long At, string? City, string? State, string? Country)
{
    public string? PlaceName => Country is null ? null : new OnlinePlace(0, City, State, Country).Name;
}

/// <summary>Picks the online scores that are worth chasing in a game.</summary>
public static class OnlineRivals
{
    /// <summary>The places on a board that are worth talking about. More of them would never let a game rest.</summary>
    private static readonly int[] Milestones = [1, 3, 10, 50];

    /// <param name="board">The best scores of everyone, the best first.</param>
    /// <param name="friends">The scores of the player's friends, with or without the player's own.</param>
    /// <param name="me">The player's number.</param>
    /// <param name="ownBest">The player's own best score online. What is below it was beaten before.</param>
    public static IReadOnlyList<ScoreToBeat> From(IReadOnlyList<BoardScore> board, IReadOnlyList<BoardScore> friends, long me, long? ownBest)
    {
        var others = board.Where(one => one.Player != me).OrderByDescending(one => one.Score).ToList();
        var known = friends.Where(one => one.Player != me).ToDictionary(one => one.Player);
        var targets = known.Values.Select(one => Target(one, others.FindIndex(other => other.Player == one.Player) is >= 0 and var index && Milestones.Contains(index + 1) ? index + 1 : null, true))
            .Concat(Milestones.Where(place => place <= others.Count && !known.ContainsKey(others[place - 1].Player)).Select(place => Target(others[place - 1], place, false)));
        return targets.Where(target => target.Score > 0 && !(target.Score < ownBest)).ToList();
    }

    private static ScoreToBeat Target(BoardScore one, int? place, bool isFriend) =>
        new(one.Score, place, one.Initials == "---" ? null : one.Initials, false) { Online = new OnlineRival(one.Avatar, isFriend) };
}
