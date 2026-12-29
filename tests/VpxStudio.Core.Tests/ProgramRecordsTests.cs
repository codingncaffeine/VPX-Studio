using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class ProgramRecordsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-program-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInProgram.Rom], false, false) { RequiredRom = StandInProgram.Rom };

    private MemoryMap Map()
    {
        StandInProgram.Write(Path.Combine(_root, "table"));
        return MemoryMap.For(Program, Table, StandInProgram.Rom)!;
    }

    private static Dictionary<string, (int, int)> Counts(int plays, int alone, int pairs, int ramps, int feasts = 0) => new()
    {
        ["total_regular_plays"] = (plays, 0), ["total_one_player_games"] = (alone, 0), ["total_two_player_games"] = (pairs, 0), ["wozzle_ramp"] = (40, ramps), ["wozzle_feast_started"] = (9, feasts),
    };

    private static readonly Achievement Ramps = new("ramps", "Ramps", "Do it.", AchievementTier.Regular, Measure.Goal, 3, "3") { Goal = new Goal(["WOZZLE RAMP"], [], [], null) };

    private static IReadOnlyList<Achievement> Told(MemoryMap map, Dictionary<string, (int, int)> before, Dictionary<string, (int, int)> after) =>
        GoalWatch.Told([Ramps], PlayResult.Between(MachineReading.From(StandInProgram.Saved((1, before)), map), MachineReading.From(StandInProgram.Saved((1, before), (2, after)), map)!), []);

    [Fact]
    public void TheProgramNamesItsCountsInTheOrderOfTheirRecords()
    {
        var map = Map();
        Assert.True(map.IsFileOnly);
        Assert.Equal(["TOTAL REGULAR PLAYS", "TOTAL PLAYS ENDED", "TOTAL ONE PLAYER GAMES", "TOTAL TWO PLAYER GAMES", "WOZZLE RAMP", "WOZZLE FEAST STARTED"], map.Play.Counters.Select(one => one.Label));

        // A total is the first number of a record, and what the last game counted is the second.
        var reading = MachineReading.From(StandInProgram.Saved((1, Counts(7, 6, 1, 3, 2))), map)!;
        Assert.Equal([7, 0, 6, 1, 3, 2], map.Play.Counters.Select(one => reading.Counters[MachineReading.KeyOf(one)]));
        Assert.Equal(["Audits/WOZZLE FEAST STARTED", "Audits/WOZZLE RAMP"], reading.PerGame.Order());
    }

    [Fact]
    public void TheNewestRecordsThatAreWholeCount()
    {
        var map = Map();
        long Ramp(byte[] file) => MachineReading.From(file, map)!.Counters["Audits/WOZZLE RAMP"];
        var file = StandInProgram.Saved((11, Counts(3, 3, 0, 5)), (9, Counts(1, 1, 0, 1)), (10, Counts(2, 2, 0, 4)));
        Assert.Equal(5, Ramp(file));

        // One that was cut short while it was written is passed over.
        file[file.AsSpan().IndexOf("NMEM"u8) + 20 + 16] ^= 1;
        Assert.Equal(4, Ramp(file));
        Assert.Null(MachineReading.From(new byte[file.Length], map));
    }

    [Fact]
    public void AGoalIsToldByTheLastGameHoweverManyWerePlayed()
    {
        var map = Map();
        Assert.Equal([Ramps], Told(map, Counts(5, 5, 0, 9), Counts(6, 6, 0, 3)));
        Assert.Equal([Ramps], Told(map, Counts(5, 5, 0, 9), Counts(8, 8, 0, 3)));
        Assert.Empty(Told(map, Counts(5, 5, 0, 9), Counts(6, 6, 0, 2)));

        // Without a new game it is still the one from before.
        Assert.Empty(Told(map, Counts(5, 5, 0, 9), Counts(5, 5, 0, 9)));
    }

    [Fact]
    public void AGameForTwoTellsNothing() => Assert.Empty(Told(Map(), Counts(5, 5, 0, 0), Counts(6, 5, 1, 9)));

    private static byte[] Saved(int plays, long scores, int count, int number = 1) => StandInProgram.WithTotal(StandInProgram.Saved((1, Counts(plays, plays, 0, 0))), number, scores, count);

    private static PlayResult? Between(byte[]? before, byte[] after, MemoryMap map) =>
        PlayResult.Between(before is null ? null : MachineReading.From(before, map), MachineReading.From(after, map)!);

    [Fact]
    public void TheScoreIsWhatAFinishedGameAddedToTheTotal()
    {
        var map = Map();
        var result = Between(Saved(4, 9_000_000_000, 3), Saved(5, 9_038_292_290, 4), map)!;
        Assert.Equal((38_292_290L, true, 1), (result.OwnScore, result.Finished, result.Games));

        // A game that was left adds nothing, and neither the scores of two players nor those of two games can be told apart.
        Assert.Equal((null, false), Between(Saved(4, 900, 3), Saved(5, 900, 3), map) is { } left ? (left.OwnScore, left.Finished) : default);
        Assert.Equal((null, true), Between(Saved(4, 900, 3), Saved(5, 990, 5), map) is { } two ? (two.OwnScore, two.Finished) : default);
        Assert.Equal((null, null, 2), Between(Saved(4, 900, 3), Saved(6, 990, 5), map) is { } several ? (several.OwnScore, several.Finished, several.Games) : default);
        Assert.Null(Between(Saved(4, 900, 3), Saved(4, 900, 3), map));

        // The first game of a machine that had no file yet.
        Assert.Equal(700, Between(null, Saved(1, 700, 1), map)!.OwnScore);
        Assert.Null(Between(null, Saved(7, 700, 1), map));

        // Without the total there is still a game.
        Assert.Equal((null, null), Between(StandInProgram.Saved((1, Counts(4, 4, 0, 0))), StandInProgram.Saved((1, Counts(5, 5, 0, 0))), map) is { } plain ? (plain.OwnScore, plain.Finished) : default);
    }

    [Fact]
    public void AProgramThatNamesNoCountsStillTellsItsScore()
    {
        StandInProgram.Write(Path.Combine(_root, "table"), namesCounts: false);
        var map = MemoryMap.For(Program, Table, StandInProgram.Rom)!;
        Assert.True(map.IsFileOnly);
        Assert.Empty(map.Play.Counters);
        byte[] Only(long scores, int count) => StandInProgram.WithTotal([.. "S1ST"u8], 1, scores, count);
        var result = Between(Only(500, 2), Only(1_200, 3), map)!;
        Assert.Equal((700L, true, null), (result.OwnScore, result.Finished, result.Games));
        Assert.Equal((null, true), Between(Only(500, 2), Only(1_200, 4), map) is { } two ? (two.OwnScore, two.Finished) : default);
        Assert.Equal(300, Between(null, Only(300, 1), map)!.OwnScore);
        Assert.Null(Between(Only(500, 2), Only(500, 2), map));
        Assert.Null(MachineReading.From(new byte[100], map));
    }

    [Fact]
    public void TheNewestTotalThatIsWholeCounts()
    {
        var file = StandInProgram.WithTotal(StandInProgram.WithTotal(Saved(1, 500, 5, 9), 11, 700, 7), 10, 600, 6);
        Assert.Equal(new ScoreTotal(700, 7), ProgramRecords.Total(file));
        var newest = file.AsSpan().IndexOf("/PINS/0000000b"u8) + 14 + 4 + 16;
        file[newest] ^= 1;
        Assert.Equal(new ScoreTotal(600, 6), ProgramRecords.Total(file));
        Assert.Null(ProgramRecords.Total([]));
        Assert.Null(ProgramRecords.Total(file[..(file.AsSpan().IndexOf("NDAT"u8) + 20)]));
    }

    [Fact]
    public void NothingIsAskedForWhileItRuns()
    {
        Map();
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        Assert.Equal("", Assert.Single(File.ReadAllLines(feed.RequestFile).Skip(1)));
    }

    /// <summary>Answers a request as the plugin does, from a program that runs.</summary>
    private static void Answer(LiveFeed feed, int players, bool over, params long[] scores)
    {
        var memory = new byte[0x100];
        memory[StandInProgram.PlayersAt & 0xFF] = (byte)players;
        memory[StandInProgram.StateAt & 0xFF] = (byte)(over ? 0x98 : 0x81);
        for (var player = 0; player < scores.Length; player++)
        {
            BitConverter.GetBytes(scores[player]).CopyTo(memory, (StandInProgram.ScoresAt & 0xFF) + (8 * player));
        }

        var request = File.ReadAllLines(feed.RequestFile);
        var bytes = request.Skip(2).Where(line => char.IsAsciiHexDigit(line[0]) && !line.StartsWith("file", StringComparison.Ordinal)).Select(line => line.Split(' '))
            .SelectMany(range => memory.Skip(Convert.ToInt32(range[0], 16) - 0x30000).Take(Convert.ToInt32(range[1], 16)));
        File.WriteAllText(request[0], $"{StandInProgram.Rom} {StandInProgram.Rom} {Convert.ToHexStringLower([.. bytes])}.\n");
    }

    private static MachineReading? Settled(LiveFeed feed)
    {
        feed.Read();
        return feed.Read();
    }

    [Fact]
    public void AProgramThatNamesItsScoresIsLookedForAndReadWhileItRuns()
    {
        StandInProgram.Write(Path.Combine(_root, "table"), namesScores: true);
        var map = MemoryMap.For(Program, Table, StandInProgram.Rom)!;
        Assert.False(map.IsFileOnly);
        Assert.Equal(6, map.Play.Counters.Count);
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        var request = File.ReadAllLines(feed.RequestFile);
        Assert.Equal(["program 9000 " + Convert.ToHexStringLower([.. Enumerable.Range(1, 64).Select(one => (byte)one)]), "file 30100 " + Convert.ToHexStringLower([.. Enumerable.Range(101, 64).Select(one => (byte)one)])],
            request.Where(line => line.StartsWith("program 9", StringComparison.Ordinal) || line.StartsWith("file", StringComparison.Ordinal)));
        Assert.StartsWith("7f454c46", request.Single(line => line.StartsWith("program 8000 ", StringComparison.Ordinal))["program 8000 ".Length..], StringComparison.Ordinal);

        Answer(feed, 2, true, 9_000_000_123, 5);
        var reading = Settled(feed)!;
        Assert.Equal([9_000_000_123, 5, 0, 0], reading.Scores!);
        Assert.Equal((2, true), (reading.Players, reading.GameOver));
    }

    [Fact]
    public void AMachineTheEmulatorGivesOutIsAskedForWithoutMarks()
    {
        StandInProgram.Write(Path.Combine(_root, "table"), namesCounts: false, rom: "swars_131h");
        using var feed = LiveFeed.Open(Program, Table with { RequiredRom = "swars_131h" }, Path.Combine(_root, "live"))!;
        var request = File.ReadAllLines(feed.RequestFile).Skip(2).ToList();
        Assert.Contains("6bf1b0 20", request);
        Assert.DoesNotContain(request, line => line.Contains("program", StringComparison.Ordinal) || line.Contains("file", StringComparison.Ordinal));
    }

    [Fact]
    public void AProgramThatIsStillStartingIsNotInAGame()
    {
        StandInProgram.Write(Path.Combine(_root, "table"), namesScores: true);
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        var session = PlaySession.Begin(Program, Table, DateTimeOffset.UnixEpoch);
        var (log, unlocks) = (new PlayLog(Path.Combine(_root, "plays.jsonl")), new UnlockLog(Path.Combine(_root, "unlocks.jsonl")));
        MachineReading? Look(int players, bool over, params long[] scores)
        {
            Answer(feed, players, over, scores);
            var reading = Settled(feed);
            session.Look(reading, log, unlocks, null, DateTimeOffset.UnixEpoch.AddSeconds(30));
            return reading;
        }

        // Its memory is empty at first, and then has the last game's score.
        Assert.Null(Look(0, false, 0));
        Assert.Null(Look(1, false, 190_340));
        Assert.NotNull(Look(1, true, 190_340));

        // A game that begins has no players for a moment.
        Assert.NotNull(Look(0, false, 0));
        Assert.NotNull(Look(2, false, 0, 0));
        Look(2, false, 7_330, 0);
        Look(2, true, 21_990, 9_100);

        // The program starts again by itself.
        for (var look = 0; look < 6; look++)
        {
            Look(0, false, 0);
        }

        Assert.Null(Look(2, false, 21_990, 9_100));
        Assert.Equal([21_990, 9_100], session.End(log, unlocks, null, DateTimeOffset.UnixEpoch.AddSeconds(90))!.Result!.Scores);
    }

    [Fact]
    public void AnArchiveWithoutTheProgramOrWithABrokenOneSaysNothing()
    {
        Map();
        var archive = Path.Combine(_root, "table", "pinmame", "roms", StandInProgram.Rom + ".zip");
        using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Update))
        {
            zip.GetEntry("game")!.Delete();
            using var entry = zip.CreateEntry("game").Open();
            entry.Write([0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 1, .. Enumerable.Repeat((byte)0x77, 200)]);
        }

        Assert.Null(MemoryMap.For(Program, Table, StandInProgram.Rom));
        File.WriteAllText(archive, "not an archive");
        Assert.Null(MemoryMap.For(Program, Table, StandInProgram.Rom));
    }
}
