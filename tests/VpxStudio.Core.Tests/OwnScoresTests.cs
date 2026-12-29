using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class OwnScoresTests : IDisposable
{
    private const string Script = """
        Const cGameName = "sample_b2s" ' the lights
        Dim Storage : Storage = myName
        Const myName = "sample_scores"
        ' SaveValue Wrong, "HighScore1", 1
        Sub Savehs
            SaveValue Storage, "HighScore1", HighScore(0)
        End Sub
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-own-").FullName;
    private readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private LocalTable Table => new(Path.Combine(_root, "Sample.vpx"), [], false, false) { ScoreName = "b66_orig" };

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Save(params long[] scores)
    {
        Directory.CreateDirectory(Path.Combine(_root, "user"));
        File.WriteAllLines(Path.Combine(_root, "user", "VPReg.ini"),
            ["[other]", "HighScore1=999999999999", "[B66_ORIG]", .. scores.SelectMany((score, i) => new[] { $"HighScore{i + 1}={score}", $"HighScore{i + 1}Name=AB{i}" }), "HighScoreDate=5", "TotalGamesPlayed=3"]);
    }

    private FinishedPlay? Play(Action during, UnlockLog? unlocks = null, TimeSpan? lasted = null)
    {
        var session = PlaySession.Begin(Path.Combine(_root, "program"), Table, _now);
        during();
        return session.End(new PlayLog(Path.Combine(_root, "plays.jsonl")), unlocks ?? new UnlockLog(Path.Combine(_root, "unlocks.jsonl")), null, _now + (lasted ?? TimeSpan.FromMinutes(9)));
    }

    [Fact]
    public void TheNameIsFoundHoweverItIsGiven()
    {
        Assert.Equal("sample_scores", OwnScores.NameIn(Script));
        Assert.Equal("sample", OwnScores.NameIn("  savevalue \"sample\", \"HiScore\", HiSc"));
        Assert.Equal("sample", OwnScores.NameIn("Const T=\"sample\"\r\nSaveValue T, \"HighScore\"&i, HighScore(i-1)\r\n"));
        Assert.Null(OwnScores.NameIn("SaveValue cGameName, \"Volume\", 5"));
        Assert.Null(OwnScores.NameIn("SaveValue Missing, \"HighScore1\", 5"));
        Assert.Null(OwnScores.NameIn("a = b\r\nb = a\r\nSaveValue a, \"HighScore1\", 5"));
        var path = Path.Combine(_root, "Other.vpx");
        TableFile.Write(path, Script);
        Assert.Equal("sample_scores", TableScanner.Scan(_root).Single().ScoreName);
    }

    [Fact]
    public void AScoreThatCameOntoTheListInAPlayCountsAndUnlocks()
    {
        Assert.Null(OwnScores.Read(Table));
        Save(500000000, 400000000, 250000000);
        Assert.Equal([500000000, 400000000, 250000000], OwnScores.Read(Table)!.Select(one => one.Score));
        Assert.Equal("AB0", OwnScores.Read(Table)![0].Initials);

        var play = Play(() => Save(600000000, 500000000, 400000000))!;
        Assert.Equal((600000000, true, true), (play.Result!.OwnScore, play.IsBest, play.Result.CanBeHighScore));
        Assert.Equal(["own-b66:score-1", "own-b66:score-2", "table-games-1", "table-listed", "table-topped"], play.Unlocked.Select(one => one.Id).Order(StringComparer.Ordinal));

        // Nothing of it has a machine behind it, so nothing of it can be sent.
        Assert.Equal("", play.Rom);
        Assert.Null(Online.ScoreOutbox.From(play, "file", null, TimeSpan.FromMinutes(9), null, new FairPlay(new string('a', 64), null, []), null, ["table-listed"]));

        // Two games in one sitting are two scores.
        var both = Play(() => Save(700000000, 650000000, 600000000))!;
        Assert.Equal((700000000L, 650000000L), (both.Result!.OwnScore, both.Earlier.Single()));
    }

    [Fact]
    public void AScoreThatTakesAPlaceInTheMiddleOfTheListCounts()
    {
        // Some tables keep a place for each way to play, and the score replaces the one that stood there.
        static IReadOnlyList<ListedScore> List(params long[] scores) => scores.Select(score => new ListedScore(score, null)).ToList();
        Assert.Equal([90080100], OwnScores.New(List(750000000, 200000000, 11000000, 10000000, 1000000), List(750000000, 200000000, 90080100, 10000000, 1000000)));
        Assert.Equal([300000000], OwnScores.New(List(750000000, 200000000, 11000000, 1000000), List(750000000, 300000000, 300000000, 1000000)));
        Assert.Empty(OwnScores.New(List(750000000, 200000000, 90080100), List(750000000, 200000000, 11000000)));
        Assert.Empty(OwnScores.New(List(900, 100), List(800, 700)));
    }

    [Fact]
    public void AListThatWasClearedOrChangedByHandCountsForNothing()
    {
        Save(600000000, 500000000, 400000000);
        var unlocks = new UnlockLog(Path.Combine(_root, "unlocks.jsonl"));
        Assert.Null(Play(() => Save(500000000, 400000000, 250000000), unlocks)!.Result);
        Assert.Null(Play(() => Save(900000000, 800000000), unlocks)!.Result);
        Assert.Null(Play(() => { }, unlocks)!.Result);
        Assert.Equal(["table-games-1"], unlocks.Read().Select(one => one.Achievement));

        // Before the first list was saved nobody can tell which scores came with the table.
        Assert.Empty(OwnScores.New(null, OwnScores.Read(Table)));
    }

    [Fact]
    public void ATableWithAListOfItsOwnHasItsGoalsBesideTheUsualOnes()
    {
        var ids = TableProgress.Read(null, [Table], null, [], [], TableProgress.HasList(null, Table, [])).Select(one => one.Achievement.Id).ToList();
        Assert.Equal(["table-games-1", "table-listed", "table-topped", "own-b66:score-1", "own-b66:score-2", "own-b66:score-3"], ids);
        var plain = Table with { ScoreName = null };
        Assert.Equal(["table-games-1"], TableProgress.Read(null, [plain], null, [], [], TableProgress.HasList(null, plain, [])).Select(one => one.Achievement.Id));
    }

    [Fact]
    public void AMachineThatPutsItsScoreAwayAtTheEndIsFollowedToTheEnd()
    {
        var map = KnownMachines.Of(null, "dungdrag")!;
        var goals = MachineGoals.Of("dungdrag");
        MachineReading At(params byte[] score) => MachineReading.From(value => SavedMemory.ReadLive(value, map, Enumerable.Range(0, 4).ToDictionary(i => (uint)(0x87 + i), i => score[i])), map.Play);

        // Switched on, waiting, a game, and the nines after it.
        var (live, watch) = (new LiveGame(null), new GoalWatch(goals));
        PlayResult? last = null;
        var reached = new List<string>();
        foreach (var now in new[] { At(0, 0, 0, 0), At(0, 0, 0, 1), At(0, 0, 0, 0), At(0, 0x50, 0, 0), At(0x01, 0x60, 0x12, 0x30), At(0x99, 0x99, 0x99, 0x99), At(0x99, 0x99, 0x99, 0x99) })
        {
            last = live.See(now) ?? last;
            reached.AddRange(watch.See(now, last).Select(one => one.Id));
        }

        Assert.Equal((1601230, true), (last!.OwnScore, last.Finished));
        Assert.Equal(["dungdrag:score-1", "dungdrag:score-2"], reached.Distinct());

        // Only switching it on is no game.
        Assert.Null(new LiveGame(At(0, 0, 0, 0)).See(At(0, 0, 0, 1)));
    }

    [Fact]
    public void TheHighScoreAMachineShowsBetweenGamesIsNotThePlayers()
    {
        MappedValue At(uint place, ValueCoding coding, int mask = 255) => new("", "", coding, [place]) { Mask = mask };
        var play = MappedPlay.None with { Scores = [new MappedValue("", "", ValueCoding.Decimal, [0, 1, 2]) { Scale = 10 }], GameOver = At(0x78, ValueCoding.Flag, 3), HidesScores = At(0x17, ValueCoding.Flag, 0x80) };
        var map = MemoryMap.Of([], play);
        MachineReading Now(int score, byte over, byte hides) => MachineReading.From(value => SavedMemory.ReadLive(value, map, new Dictionary<uint, byte>
        {
            [0] = (byte)(score >> 16), [1] = (byte)(score >> 8), [2] = (byte)score, [0x78] = over, [0x17] = hides,
        }), play);

        var live = new LiveGame(null);
        PlayResult? last = null;
        foreach (var now in new[] { Now(0xFFFFF0, 1, 0), Now(0xFFFFF0, 0, 0), Now(0xFFF760, 0x80, 1), Now(0xFFF860, 1, 0), Now(0xF50000, 1, 0xA1), Now(0xF50000, 1, 0x80), Now(0xFFF860, 1, 0) })
        {
            last = live.See(now) ?? last;
        }

        Assert.Equal((8600, true), (last!.OwnScore, last.Finished));
    }
}
