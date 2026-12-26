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

    /// <summary>Hours on one table.</summary>
    Hours,

    /// <summary>How often the player beat their own best score on one table.</summary>
    BestsBeaten,

    /// <summary>Scores on one table that were good enough for the machine's own list.</summary>
    Listed,

    /// <summary>Scores on one table that beat everything on the machine's own list.</summary>
    Topped,

    /// <summary>Different tables played.</summary>
    Tables,
    Makers,
    Decades,
    AllHours,

    /// <summary>Days in a row with a game.</summary>
    Days,
}

/// <summary>Something to reach. The id is kept with every unlock, so it never changes and is never used for anything else.</summary>
/// <param name="Symbol">What stands in the middle of its badge: "star", "crown" or "arrow", or a few characters.</param>
public sealed record Achievement(string Id, string Name, string Text, AchievementTier Tier, Measure Measure, int Target, string Symbol)
{
    /// <summary>True when every table has its own.</summary>
    public bool IsPerTable => Measure is Measure.Games or Measure.Hours or Measure.BestsBeaten or Measure.Listed or Measure.Topped;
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

/// <summary>The achievements there are, and which of them the plays so far have earned.</summary>
public static class Achievements
{
    public static IReadOnlyList<Achievement> All { get; } =
    [
        new("table-games-1", "First Plunge", "Play a game on this table.", AchievementTier.Regular, Measure.Games, 1, "1"),
        new("table-games-10", "Regular Customer", "Play 10 games on this table.", AchievementTier.Regular, Measure.Games, 10, "10"),
        new("table-games-50", "House Favorite", "Play 50 games on this table.", AchievementTier.Expert, Measure.Games, 50, "50"),
        new("table-hours-1", "Settling In", "Spend an hour on this table.", AchievementTier.Regular, Measure.Hours, 1, "1h"),
        new("table-hours-10", "Worn-Out Flippers", "Spend 10 hours on this table.", AchievementTier.Expert, Measure.Hours, 10, "10h"),
        new("table-bests-3", "Getting the Hang of It", "Beat your own best score on this table three times.", AchievementTier.Regular, Measure.BestsBeaten, 3, "arrow"),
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
        Measure.Hours or Measure.AllHours => (int)(plays.Sum(play => (long)play.Seconds) / 3600),
        Measure.BestsBeaten => BestsBeaten(plays),
        Measure.Listed => plays.Count(play => play.Place is not null),
        Measure.Topped => plays.Count(play => play.Place == 1),
        Measure.Tables => plays.Select(play => play.GameId ?? play.Table).Distinct(StringComparer.Ordinal).Count(),
        Measure.Makers => plays.Select(play => play.Maker).Where(maker => !string.IsNullOrWhiteSpace(maker)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
        Measure.Decades => plays.Where(play => play.Year is > 0).Select(play => play.Year!.Value / 10).Distinct().Count(),
        Measure.Days => MostDaysInARow(plays),
        _ => 0,
    };

    private static bool IsSame(string table, string? gameId, PlayRecord play) => table == play.Table || (gameId is not null && gameId == play.GameId);

    private static int BestsBeaten(IReadOnlyList<PlayRecord> plays)
    {
        long? best = null;
        var beaten = 0;
        foreach (var score in plays.SelectMany(play => play.OwnScores))
        {
            if (best is null || score > best)
            {
                beaten += best is null ? 0 : 1;
                best = score;
            }
        }

        return beaten;
    }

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
