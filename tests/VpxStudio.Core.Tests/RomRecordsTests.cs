using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class RomRecordsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-records-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private LocalTable Table => new(Path.Combine(_root, "table", "Sample.vpx"), [StandInRecords.Rom], false, false) { RequiredRom = StandInRecords.Rom };

    private MemoryMap Map(int rowSize = 16, int settings = 50)
    {
        StandInRecords.Write(Program, Path.Combine(_root, "table"), rowSize, settings);
        return MemoryMap.For(Program, Table, StandInRecords.Rom)!;
    }

    private MachineReading Reading(MemoryMap map, bool over, long score, params (string, int)[] counts) =>
        MachineReading.From(StandInRecords.Memory(counts), map)! with { GameOver = over, Scores = [score], Players = 1 };

    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    public void WhatAGameCountsIsReadByNameAndNumber(int rowSize)
    {
        var map = Map(rowSize);
        Assert.Equal(["WOZZLE LANES", "WOZZLE HATCHES", "WOZZLE RAMPS", "WOZZLE JACKPOTS", "GRAND WOZZLE"], map.Play.Counters.Select(one => one.Label));
        Assert.All(map.Play.Counters, one => Assert.Equal(StandInRecords.Saved + (uint)StandInRecords.PlaceOf(one.Label), one.Addresses[^1]));

        var reading = Reading(map, true, 100, ("WOZZLE RAMPS", 70_000), ("GRAND WOZZLE", 1));
        Assert.Equal(70_000, reading.Counters["Audits/WOZZLE RAMPS"]);
        Assert.Equal(1, reading.Counters["Audits/GRAND WOZZLE"]);
        Assert.Equal(5, reading.PerGame.Count);
    }

    [Fact]
    public void WithoutTheSettingsBeforeThemTheRecordsHaveNoKnownPlace() => Assert.Empty(Map(settings: 5).Play.Counters);

    [Fact]
    public void AResultHasWhatTheLastGameCountedWhateverWasThereBefore()
    {
        var map = Map();
        var result = PlayResult.Between(Reading(map, true, 100, ("WOZZLE LANES", 9), ("WOZZLE RAMPS", 2)), Reading(map, true, 300, ("WOZZLE LANES", 4), ("WOZZLE RAMPS", 2)))!;
        Assert.Equal(4, result.Counted["Audits/WOZZLE LANES"]);
        Assert.Equal(2, result.Counted["Audits/WOZZLE RAMPS"]);
        Assert.Equal(2, result.Counted.Count);
    }

    [Fact]
    public void WhatIsLeftFromTheGameBeforeDoesNotCountForThisOne()
    {
        var map = Map();
        Achievement goal = new("lanes", "Lanes", "Do it.", AchievementTier.Regular, Measure.Goal, 3, "3") { Goal = new Goal(["WOZZLE LANES"], [], [], null) };
        var watch = new GoalWatch([goal]);
        var live = new PlayResult([10], 1, false, 3, new Dictionary<string, long>());
        IReadOnlyList<Achievement> See(bool over, long score, int lanes) => watch.See(Reading(map, over, score, ("WOZZLE LANES", lanes)), live);

        Assert.Empty(See(true, 900, 8));

        // The new game has begun, and the machine clears its counts a moment later.
        Assert.Empty(See(false, 0, 8));
        Assert.Empty(See(false, 0, 0));
        Assert.Empty(See(false, 10, 2));
        Assert.Equal([goal], See(false, 20, 3));

        // The same again, with fewer left over than are needed.
        Assert.Equal([goal], See(true, 20, 3));
        Assert.Empty(See(false, 0, 0));
        Assert.Empty(See(false, 5, 2));
        Assert.Equal([goal], See(false, 5, 4));
    }

    [Fact]
    public void ManyCountsAreAskedForInFewerRangesAndTooManyNotAtAll()
    {
        static MappedPlay Play(int counts) => MappedPlay.None with
        {
            Counters = Enumerable.Range(0, counts).Select(index => new MappedValue("Audits", $"N{index}", ValueCoding.Whole, [.. Enumerable.Range(0x1000 + (16 * index), 4).Select(at => (uint)at)])).ToList(),
        };
        Assert.Equal(100, LiveFeed.RangesOf(Play(100), [])!.Count);
        Assert.InRange(LiveFeed.RangesOf(Play(250), [new MappedValue("", "", ValueCoding.Whole, [1]), .. Enumerable.Range(1, 10).Select(index => new MappedValue("", "", ValueCoding.Whole, [(uint)(50 * index)]))])!.Count, 2, 30);
        Assert.Null(LiveFeed.RangesOf(Play(400), []));
    }
}
