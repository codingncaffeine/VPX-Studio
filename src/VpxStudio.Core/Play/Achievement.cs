namespace VpxStudio.Core.Play;

public enum AchievementTier
{
    Regular,
    Expert,
}

/// <summary>What has to reach an achievement's target.</summary>
public enum Measure
{
    /// <summary>Games on one table.</summary>
    Games,

    /// <summary>Scores on one table that were good enough for the machine's own list.</summary>
    Listed,

    /// <summary>Scores on one table that beat everything on the machine's own list.</summary>
    Topped,

    /// <summary>What a machine's own goal says, in one game.</summary>
    Goal,

    /// <summary>Different tables played.</summary>
    Tables,
    Makers,
    Decades,
    AllHours,

    /// <summary>Days in a row with a game.</summary>
    Days,
}

/// <summary>Something to reach. The id is kept with every unlock, so it never changes and is never used for anything else.</summary>
/// <param name="Symbol">What stands in the middle of its badge: "star", "crown", or a few characters.</param>
public sealed record Achievement(string Id, string Name, string Text, AchievementTier Tier, Measure Measure, long Target, string Symbol)
{
    /// <summary>What has to happen, for one that was written for a certain machine.</summary>
    public Goal? Goal { get; init; }

    /// <summary>True when every table has its own.</summary>
    public bool IsPerTable => Measure is Measure.Games or Measure.Listed or Measure.Topped or Measure.Goal;
}

/// <summary>An achievement that was unlocked, as it is kept.</summary>
/// <param name="Table">The table it was unlocked on, also for one that is about the whole collection.</param>
public sealed record Unlock(string Achievement, string Table, string? GameId, DateTimeOffset At);

/// <summary>Keeps every unlock in a file, one line for each. It touches the disk: call it from a worker.</summary>
public sealed class UnlockLog(string path)
{
    private readonly LineFile<Unlock> _file = new(path, unlock => unlock is { Achievement: not null, Table: not null });

    public IReadOnlyList<Unlock> Read() => _file.Read();

    public void Add(IEnumerable<Unlock> unlocks) => _file.Add(unlocks);
}

/// <summary>
/// The achievements there are, and which of them the plays so far have earned. What a table has is earned in one game; only
/// the ones about the whole collection add up. The ids table-games-10, table-games-50, table-hours-1, table-hours-10 and
/// table-bests-3 are in some players' files and stay unused.
/// </summary>
public static class Achievements
{
    public static IReadOnlyList<Achievement> All { get; } =
    [
        new("table-games-1", "First Plunge", "Play a game on this table.", AchievementTier.Regular, Measure.Games, 1, "1"),
        new("table-listed", "Name in Lights", "Score enough for the machine's own high score list.", AchievementTier.Regular, Measure.Listed, 1, "star"),
        new("table-topped", "Top of the House", "Beat every score on the machine's own high score list.", AchievementTier.Expert, Measure.Topped, 1, "crown"),
        new("all-tables-5", "Looking Around", "Play 5 different tables.", AchievementTier.Regular, Measure.Tables, 5, "5"),
        new("all-tables-25", "Arcade Regular", "Play 25 different tables.", AchievementTier.Regular, Measure.Tables, 25, "25"),
        new("all-tables-50", "Every Machine in the Room", "Play 50 different tables.", AchievementTier.Expert, Measure.Tables, 50, "50"),
        new("all-makers-5", "No Brand Loyalty", "Play tables from 5 different makers.", AchievementTier.Regular, Measure.Makers, 5, "5"),
        new("all-decades-4", "Time Traveler", "Play tables from 4 different decades.", AchievementTier.Regular, Measure.Decades, 4, "4"),
        new("all-hours-10", "Pocketful of Quarters", "Spend 10 hours playing pinball.", AchievementTier.Regular, Measure.AllHours, 10, "10h"),
        new("all-hours-100", "Closing Time", "Spend 100 hours playing pinball.", AchievementTier.Expert, Measure.AllHours, 100, "100h"),
        new("all-days-7", "Daily Special", "Play on 7 days in a row.", AchievementTier.Regular, Measure.Days, 7, "7"),
    ];

    /// <summary>What the last of these plays unlocked. All of them are in the order they were played.</summary>
    public static IReadOnlyList<Achievement> Earned(IReadOnlyList<PlayRecord> plays, IReadOnlyList<Unlock> unlocks)
    {
        if (plays.Count == 0 || plays[^1].ChangedRules)
        {
            return [];
        }

        var last = plays[^1];
        plays = plays.Where(play => !play.ChangedRules).ToList();
        var here = plays.Where(play => IsSame(play.Table, play.GameId, last)).ToList();
        return All
            .Where(one => !unlocks.Any(unlock => unlock.Achievement == one.Id && (!one.IsPerTable || IsSame(unlock.Table, unlock.GameId, last))))
            .Where(one => Reached(one.Measure, one.IsPerTable ? here : plays) >= one.Target)
            .ToList();
    }

    /// <summary>How far these plays have come: all of them for the collection, or those of one table.</summary>
    public static int Reached(Measure measure, IReadOnlyList<PlayRecord> plays) => measure switch
    {
        // A machine that does not count its games was played at least once.
        Measure.Games => plays.Sum(play => play.Games ?? 1),
        Measure.AllHours => (int)(plays.Sum(play => (long)play.Seconds) / 3600),
        Measure.Listed => plays.Count(play => play.Place is not null),
        Measure.Topped => plays.Count(play => play.Place == 1),
        Measure.Tables => plays.Select(play => play.GameId ?? play.Table).Distinct(StringComparer.Ordinal).Count(),
        Measure.Makers => plays.Select(play => play.Maker).Where(maker => !string.IsNullOrWhiteSpace(maker)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
        Measure.Decades => plays.Where(play => play.Year is > 0).Select(play => play.Year!.Value / 10).Distinct().Count(),
        Measure.Days => MostDaysInARow(plays),
        _ => 0,
    };

    /// <summary>Those of a machine's goals that were not unlocked on this table before.</summary>
    public static IReadOnlyList<Achievement> New(IEnumerable<Achievement> goals, PlayRecord play, IReadOnlyList<Unlock> unlocks) => play.ChangedRules ? [] :
        goals.Where(goal => !unlocks.Any(unlock => unlock.Achievement == goal.Id && IsSame(unlock.Table, unlock.GameId, play))).DistinctBy(goal => goal.Id).ToList();

    private static bool IsSame(string table, string? gameId, PlayRecord play) => table == play.Table || (gameId is not null && gameId == play.GameId);

    private static int MostDaysInARow(IReadOnlyList<PlayRecord> plays)
    {
        var (most, row, before) = (0, 0, DateOnly.MinValue);
        foreach (var day in plays.Select(play => DateOnly.FromDateTime(play.Started.DateTime)).Distinct().Order())
        {
            row = row > 0 && day == before.AddDays(1) ? row + 1 : 1;
            most = Math.Max(most, row);
            before = day;
        }

        return most;
    }
}
