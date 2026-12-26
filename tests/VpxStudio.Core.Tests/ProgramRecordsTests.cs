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

    [Fact]
    public void NothingIsAskedForWhileItRuns()
    {
        Map();
        using var feed = LiveFeed.Open(Program, Table, Path.Combine(_root, "live"))!;
        Assert.Equal("", Assert.Single(File.ReadAllLines(feed.RequestFile).Skip(1)));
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
