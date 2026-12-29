using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>How far the player is with an achievement.</summary>
/// <param name="Reached">In the unit of its target, and never more than that.</param>
/// <param name="UnlockedAt">Null while it is locked.</param>
public sealed record AchievementProgress(Achievement Achievement, double Reached, DateTimeOffset? UnlockedAt)
{
    /// <summary>From 0 to 1.</summary>
    public double Part => UnlockedAt is not null ? 1 : Reached / Achievement.Target;
}

/// <summary>What the player has reached on the tables of one game.</summary>
public static class TableProgress
{
    /// <summary>Every achievement a table has, in the order they are listed.</summary>
    /// <param name="tables">The files of the game's tables.</param>
    /// <param name="goals">What was written for the machines of these tables.</param>
    /// <param name="hasList">False when no machine of these tables has a high score list that can be read, so nothing can be reached on it.</param>
    public static IReadOnlyList<AchievementProgress> Of(IReadOnlyList<PlayRecord> plays, IReadOnlyList<Unlock> unlocks, IReadOnlyCollection<string> tables, string? gameId, bool hasList = true, IReadOnlyList<Achievement>? goals = null)
    {
        bool IsHere(string table, string? id) => tables.Contains(table) || (gameId is not null && id == gameId);

        var here = plays.Where(play => !play.ChangedRules && IsHere(play.Table, play.GameId)).ToList();
        return Achievements.All.Where(one => one.IsPerTable).Concat(goals ?? []).DistinctBy(one => one.Id).Select(one => new AchievementProgress(
            one,
            Math.Min(one.Target, Achievements.Reached(one.Measure, here)),
            unlocks.Where(unlock => unlock.Achievement == one.Id && IsHere(unlock.Table, unlock.GameId)).Select(unlock => (DateTimeOffset?)unlock.At).Min()))
            .Where(one => hasList || one.UnlockedAt is not null || one.Achievement.Measure is not (Measure.Listed or Measure.Topped)).ToList();
    }

    /// <summary>
    /// The same, with what the machines of these tables add. Without anything saved a machine may still have a list, which
    /// shows after its first game. It touches the disk: call it from a worker.
    /// </summary>
    public static IReadOnlyList<AchievementProgress> Read(string? program, IReadOnlyList<LocalTable> tables, string? gameId, IReadOnlyList<PlayRecord> plays, IReadOnlyList<Unlock> unlocks, bool hasList) =>
        Of(plays, unlocks, tables.Select(table => table.TablePath).ToHashSet(StringComparer.Ordinal), gameId, hasList,
            tables.SelectMany(table => MachineGoals.For(program, table, RomOf(table, plays))).ToList());

    /// <summary>The achievements that are about the whole collection.</summary>
    public static IReadOnlyList<AchievementProgress> OfCollection(IReadOnlyList<PlayRecord> plays, IReadOnlyList<Unlock> unlocks)
    {
        var counted = plays.Where(play => !play.ChangedRules).ToList();
        return Achievements.All.Where(one => !one.IsPerTable).Select(one => new AchievementProgress(
            one,
            Math.Min(one.Target, Achievements.Reached(one.Measure, counted)),
            unlocks.Where(unlock => unlock.Achievement == one.Id).Select(unlock => (DateTimeOffset?)unlock.At).Min())).ToList();
    }

    /// <summary>True when a table's machine has a high score list, also when nothing has been saved in it yet.</summary>
    public static bool HasList(string? program, LocalTable table, IReadOnlyList<PlayRecord> plays) => MachineList(program, table, plays) is not { Count: 0 };

    /// <summary>The table may run another ROM than the one its script names first, and the last game says which.</summary>
    public static string? RomOf(LocalTable table, IReadOnlyList<PlayRecord> plays) =>
        plays.LastOrDefault(play => play.Table == table.TablePath && play.Rom.Length > 0)?.Rom ?? table.RequiredRom;

    /// <summary>
    /// The machine's own high score list as it was saved last, the best score first. Null when nothing has been saved yet,
    /// and empty when the machine keeps no list that can be read. It touches the disk: call it from a worker.
    /// </summary>
    public static IReadOnlyList<ListedScore>? MachineList(string? program, LocalTable table, IReadOnlyList<PlayRecord> plays)
    {
        if (RomOf(table, plays) is not { } rom || MemoryMap.Load(program, rom) is not { } map || map.Play.HighScores.Count == 0)
        {
            // The table can have a list of its own.
            return table.ScoreName is null ? [] : OwnScores.Read(table);
        }

        return PlaySession.ReadFiles(table).TryGetValue(rom, out var file) ? MachineReading.From(file, map)?.List ?? [] : null;
    }
}
