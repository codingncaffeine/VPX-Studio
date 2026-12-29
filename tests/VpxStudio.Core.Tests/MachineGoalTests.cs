using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class MachineGoalTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 20, 0, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-goals-").FullName;

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string MemoryFile => Path.Combine(_root, "table", "pinmame", "nvram", StandInMachine.Rom + ".nv");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInMachine.Rom], false, false) { RequiredRom = StandInMachine.Rom };
    private PlayLog Log => new(Path.Combine(_root, "plays.jsonl"));
    private UnlockLog Unlocks => new(Path.Combine(_root, "achievements.jsonl"));

    public MachineGoalTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryFile)!);
        StandInMachine.WriteMaps(Program);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static Achievement Goal(string id, long target, string? counter = null, int? closing = null, ulong? picture = null, long? score = null) =>
        new("smpl:" + id, "Goal " + id, "Do it.", AchievementTier.Regular, Measure.Goal, score ?? target, "1")
        {
            Goal = new Goal(counter is null ? [] : [counter], closing is { } number ? [number] : [], picture is { } sum ? [sum] : [], score),
        };

    private static readonly IReadOnlyList<Achievement> Goals =
        [Goal("lanes", 3, "Wozzle Lanes"), Goal("spins", 5, closing: 12), Goal("race", 1, picture: 0xAB), Goal("score", 1, score: 5000)];

    private PlaySession Begin() => PlaySession.Begin(Program, Table, Now, _ => Goals);

    private MachineReading Reading(int tens, byte games, byte lanes = 0, bool over = false, int spins = 0, int races = 0, byte second = 0) =>
        MachineReading.From(StandInMachine.MemoryAfter(tens, games, lanes, over, second), MemoryMap.Load(Program, StandInMachine.Rom)!)! with
        {
            Switches = new Dictionary<int, int> { [12] = spins, [13] = 99 },
            Pictures = new Dictionary<ulong, int> { [0xAB] = races },
        };

    private List<string> Look(PlaySession session, MachineReading now) =>
        session.Look(now, Log, Unlocks, null, Now.AddSeconds(30)).Where(one => one.Goal is not null).Select(one => one.Id).ToList();

    [Fact]
    public void EachKindOfGoalUnlocksTheMomentItIsReachedAndOnlyOnce()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4, lanes: 7));
        var session = Begin();
        Assert.Empty(Look(session, Reading(100, 4, 7, over: true)));
        Assert.Empty(Look(session, Reading(0, 5, 7)));
        Assert.Empty(Look(session, Reading(10, 5, 9, spins: 4)));
        Assert.Equal(["smpl:lanes"], Look(session, Reading(20, 5, 10, spins: 4)));
        Assert.Equal(["smpl:spins"], Look(session, Reading(30, 5, 10, spins: 5)));
        Assert.Equal(["smpl:race"], Look(session, Reading(40, 5, 10, spins: 9, races: 1)));

        // A score counts once the game is over.
        Assert.Empty(Look(session, Reading(500, 5, 10, spins: 9, races: 1)));
        Assert.Equal(["smpl:score"], Look(session, Reading(500, 5, 10, over: true, spins: 9, races: 1)));
        Assert.Empty(Look(session, Reading(500, 5, 10, over: true, spins: 9, races: 1)));
    }

    [Fact]
    public void WhatWasDoneInTwoGamesDoesNotAddUp()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = Begin();
        Look(session, Reading(100, 4, over: true));
        Assert.Empty(Look(session, Reading(0, 5)));
        Assert.Empty(Look(session, Reading(300, 5, 2, spins: 4)));
        Assert.Empty(Look(session, Reading(300, 5, 2, over: true, spins: 4)));

        // The next game, and then one that is started over in the middle.
        Assert.Empty(Look(session, Reading(0, 6, 2, spins: 4)));
        Assert.Empty(Look(session, Reading(300, 6, 4, spins: 8)));
        Assert.Empty(Look(session, Reading(0, 7, 4, spins: 8)));
        Assert.Empty(Look(session, Reading(200, 7, 6, spins: 12)));
        Assert.Equal(["smpl:lanes", "smpl:spins"], Look(session, Reading(210, 7, 7, spins: 13)));
    }

    [Fact]
    public void ACounterThatIsAddedToAfterTheGameStillCountsForIt()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = Begin();
        Look(session, Reading(100, 4, over: true));
        Look(session, Reading(0, 5));
        Assert.Empty(Look(session, Reading(100, 5, over: true)));
        Assert.Equal(["smpl:lanes"], Look(session, Reading(100, 5, 3, over: true)));

        // What the machine shows and tests while nobody plays does not.
        Assert.Empty(Look(session, Reading(100, 5, 3, over: true, spins: 50, races: 3)));
    }

    [Fact]
    public void WhatIsSeenInTwoWaysCountsOnce()
    {
        var both = Goal("both", 3) with { Goal = new Goal(["WOZZLE LANES"], [], [0xAB], null) };
        var watch = new GoalWatch([both]);
        var live = new PlayResult([10], 1, false, 3, new Dictionary<string, long>());
        Assert.Empty(watch.See(Reading(0, 5), live));
        Assert.Empty(watch.See(Reading(10, 5, races: 2), live));
        Assert.Empty(watch.See(Reading(20, 5, 2, races: 2), live));
        Assert.Equal([both], watch.See(Reading(30, 5, 2, races: 3), live));
    }

    [Fact]
    public void AGameForTwoReachesNoGoal()
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = Begin();
        Look(session, Reading(100, 4, over: true));
        Look(session, Reading(0, 5));
        Assert.Empty(Look(session, Reading(600, 5, 9, spins: 9, races: 1, second: 20)));
        Assert.Empty(Look(session, Reading(600, 5, 9, over: true, spins: 9, races: 1, second: 20)));
    }

    [Fact]
    public void ChangedRulesReachNoGoal()
    {
        var memory = StandInMachine.MemoryAfter(100, 4);
        (memory[2], memory[3]) = (5, 0xFA);
        File.WriteAllBytes(MemoryFile, memory);
        var session = Begin();
        Assert.NotEmpty(session.RuleChanges);
        Look(session, Reading(100, 4, over: true));
        Look(session, Reading(0, 5));
        Assert.Empty(Look(session, Reading(600, 5, 9, over: true, spins: 9, races: 1)));
    }

    [Theory]
    [InlineData(5, 3, true, new[] { "smpl:lanes", "smpl:score" })]
    [InlineData(5, 2, true, new[] { "smpl:score" })]
    [InlineData(5, 3, false, new[] { "smpl:lanes" })]
    // With two games there is no telling which one it was.
    [InlineData(6, 3, true, new[] { "smpl:score" })]
    public void WithoutThePluginTheSavedFileTells(byte games, byte lanes, bool over, string[] ids)
    {
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = Begin();
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(600, games, lanes, over));

        var finished = session.End(Log, Unlocks, null, Now.AddMinutes(5))!;
        Assert.Equal(ids, finished.Unlocked.Where(one => one.Goal is not null).Select(one => one.Id));
    }

    [Fact]
    public void TheShotThatShowsAGameIsOnCounts()
    {
        // This machine does not count its games, so the first points are the first sign of one.
        var both = Goal("both", 1) with { Goal = new Goal([], [], [], null) { Each = [3, 4] } };
        var watch = new GoalWatch([both]);
        static MachineReading Of(long score, int three, int four) =>
            new([score, 0], 1, null, 3, new Dictionary<string, long>()) { Switches = new Dictionary<int, int> { [3] = three, [4] = four } };
        var on = PlayResult.Between(Of(0, 0, 0), Of(500, 0, 0));
        Assert.NotNull(on);

        // What closed while the machine showed something else is not part of the game.
        Assert.Empty(watch.See(Of(700, 5, 0), null));
        Assert.Empty(watch.See(Of(0, 5, 5), null));
        Assert.Empty(watch.See(Of(0, 6, 5), null));
        Assert.Empty(watch.See(Of(500, 6, 5), on));
        Assert.Equal([both], watch.See(Of(900, 6, 6), on));
    }

    [Fact]
    public void AGoalForEveryTargetNeedsAllOfThemInOneGame()
    {
        var all = Goal("all", 1) with { Goal = new Goal([], [], [], null) { Each = [3, 4, 5] } };
        var twice = Goal("twice", 2) with { Goal = new Goal([], [], [], null) { Each = [3, 4] } };
        File.WriteAllBytes(MemoryFile, StandInMachine.MemoryAfter(100, 4));
        var session = PlaySession.Begin(Program, Table, Now, _ => [all, twice]);
        MachineReading Hits(int tens, byte games, int three, int four, int five, bool over = false) =>
            Reading(tens, games, over: over) with { Switches = new Dictionary<int, int> { [3] = three, [4] = four, [5] = five } };

        Look(session, Hits(100, 4, 1, 1, 1, over: true));
        Assert.Empty(Look(session, Hits(0, 5, 1, 1, 1)));

        // One of them many times over is still only one, and what closed before the game does not count.
        Assert.Empty(Look(session, Hits(10, 5, 9, 1, 2)));
        Assert.Empty(Look(session, Hits(10, 5, 9, 1, 2, over: true)));
        Assert.Empty(Look(session, Hits(0, 6, 9, 1, 2)));
        Assert.Empty(Look(session, Hits(10, 6, 9, 2, 3)));
        Assert.Equal(["smpl:all"], Look(session, Hits(20, 6, 10, 2, 3)));
        Assert.Equal(["smpl:twice"], Look(session, Hits(30, 6, 11, 3, 3)));
    }

    [Fact]
    public void AScoreGoalIsSomethingToChase()
    {
        var chase = new ScoreChase([], 1000, Goals);
        Assert.True(chase.See(1500)!.Target.IsOwnBest);
        Assert.Equal("Goal score", chase.See(4999)!.Target.Goal);
        Assert.False(chase.See(4999)!.IsBeaten);
        Assert.True(chase.See(5000)!.IsBeaten);

        // One that was reached before is not.
        Assert.DoesNotContain(new[] { 4000L, 4999, 5000, 5999 }, score => new ScoreChase([], 6000, Goals).See(score)?.Target.Goal is not null);
    }

    [Fact]
    public void EveryGoalCanBeToldFromTheOthersAndHasItsWords()
    {
        var goals = MachineGoals.All.SelectMany(set => set.Goals).ToList();
        Assert.NotEmpty(goals);
        Assert.Equal(goals.Count, goals.Select(one => one.Id).Distinct().Count());
        Assert.Equal(goals.Count, goals.Select(one => one.Name).Concat(Achievements.All.Select(one => one.Name)).Distinct().Count() - Achievements.All.Count);
        Assert.All(goals, one =>
        {
            Assert.EndsWith(".", one.Text, StringComparison.Ordinal);
            Assert.True(one.Target > 0 && one.Name.Length <= 26 && one.Symbol.Length > 0, one.Id);
            Assert.NotEqual(one.Goal!.Score is not null, one.Goal.Counters.Count + one.Goal.Switches.Count + one.Goal.Each.Count + one.Goal.Pictures.Count > 0);
            Assert.True(one.Goal.Each.Count != 1 && one.Goal.Each.Distinct().Count() == one.Goal.Each.Count, one.Id);
        });
        Assert.Empty(MachineGoals.Of(null));
        Assert.Empty(MachineGoals.Of("smpl_100"));
    }

    /// <summary>
    /// A counter that a machine does not have would be a goal nobody can reach. Runs only when VPXSTUDIO_PROGRAM names a
    /// Visual Pinball. VPXSTUDIO_ROMS can name one more folder laid out like a table's, with ROMs of machines that are not installed.
    /// </summary>
    [Fact]
    public void EveryMachineCountsWhatItsGoalsName()
    {
        var program = Environment.GetEnvironmentVariable("VPXSTUDIO_PROGRAM");
        var index = program is null ? null : Path.Combine(MemoryMap.FolderFor(program), "index.json");
        Assert.SkipWhen(index is null || !File.Exists(index), "VPXSTUDIO_PROGRAM names no Visual Pinball with maps.");

        using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(index!));
        var folder = Path.Combine(Path.GetDirectoryName(program)!, "Tables");
        var more = Environment.GetEnvironmentVariable("VPXSTUDIO_ROMS") is { Length: > 0 } extra ? new[] { extra } : [];
        var tables = (Directory.Exists(folder) ? Directory.EnumerateDirectories(folder) : []).Concat(more).Select(one => Path.Combine(one, "pinmame", "roms")).Where(Directory.Exists)
            .SelectMany(roms => Directory.EnumerateFiles(roms, "*.zip")).DistinctBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, file => new LocalTable(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "Sample.vpx"), [], false, false), StringComparer.OrdinalIgnoreCase);
        var checkedSets = new HashSet<string>();
        var unknown = new Dictionary<string, HashSet<string>>();
        // Some machines have no map, and their ROM says it all.
        var mapped = file.RootElement.EnumerateObject().Select(entry => entry.Name).Where(name => name[0] != '_').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = tables.Where(table => !mapped.Contains(table.Key) && MemoryMap.For(program, table.Value, table.Key) is not null).Select(table => table.Key).ToList();
        foreach (var rom in mapped.Concat(others))
        {
            var goals = MachineGoals.Of(rom);
            if (goals.Count == 0)
            {
                continue;
            }

            // What a map leaves out is in the ROM, which is only there for the tables that are installed.
            var table = tables.GetValueOrDefault(rom);
            var map = table is null ? MemoryMap.Load(program!, rom) : MemoryMap.For(program!, table, rom);
            Assert.True(map is not null, rom);
            if (table is null && map!.Play.Counters.Count == 0 && goals.Any(goal => goal.Goal!.Counters.Count > 0))
            {
                continue;
            }

            var reading = MachineReading.From(_ => 1, map!.Play with { HidesScores = null });
            var labels = reading.Counters.Keys.Select(key => key[(key.IndexOf('/', StringComparison.Ordinal) + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // A version may lack a counter that others have, and then its goal is not offered. A name that none of them has is a mistake.
            var missing = goals.SelectMany(goal => goal.Goal!.Counters).Where(label => !labels.Contains(label)).ToHashSet();
            if (!unknown.TryAdd(goals[0].Id, missing))
            {
                unknown[goals[0].Id].IntersectWith(missing);
            }

            Assert.True(MachineGoals.CountedBy(map, goals).Count >= goals.Count / 2.0, $"{rom} counts too few of its goals: {string.Join(", ", missing)}");
            Assert.True(goals.All(goal => goal.Goal!.Score is null) || reading.Scores is not null, rom);

            // A machine starts over at zero when a score has more digits than it keeps.
            if (map.Play.Scores is [{ Coding: ValueCoding.Decimal } kept, ..])
            {
                var most = ((long)Math.Pow(10, kept.Addresses.Count * (kept.Half == Nibble.Both && kept.Mask == 255 ? 2 : 1)) - 1) * kept.Scale;
                Assert.All(goals.Where(goal => goal.Goal!.Score is not null), goal => Assert.True(goal.Goal!.Score <= most, $"{rom}: {goal.Id} is more than {most}"));
            }

            checkedSets.Add(goals[0].Id);
        }

        Assert.All(unknown, set => Assert.True(set.Value.Count == 0, $"{set.Key}: no version counts {string.Join(", ", set.Value)}"));
        // What a table keeps itself is under its own name, which no machine has.
        Assert.Equal(MachineGoals.All.Count(set => !set.Roms[0].StartsWith("own:", StringComparison.Ordinal)), checkedSets.Count);
    }
}
