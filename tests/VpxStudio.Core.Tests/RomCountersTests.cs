using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Play;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class RomCountersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-counters-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Folder => Path.Combine(_root, "Tables", "Sample");
    private string Archive => Path.Combine(Folder, "pinmame", "roms", StandInRom.Rom + ".zip");
    private LocalTable Table => new(Path.Combine(Folder, "Sample.vpx"), [StandInRom.Rom], false, false) { RequiredRom = StandInRom.Rom };

    private MemoryMap Map(StandInRom.Layout layout, int rowSize, IReadOnlyDictionary<string, byte>? kinds = null)
    {
        // The maps come with the other stand-in, and its archive is written over.
        StandInRom.Write(Program, Folder);
        StandInCounts.Write(Archive, layout, rowSize, kinds);
        return MemoryMap.For(Program, Table, StandInRom.Rom)!;
    }

    [Theory]
    [InlineData(StandInRom.Layout.Paged, 3)]
    [InlineData(StandInRom.Layout.Paged, 5)]
    [InlineData(StandInRom.Layout.Near, 6)]
    [InlineData(StandInRom.Layout.Wide, 5)]
    public void EveryCountIsReadWithItsOwnNameAndPlace(StandInRom.Layout layout, int rowSize)
    {
        var counters = Map(layout, rowSize).Play.Counters;
        var wanted = StandInCounts.Names.Where(one => one.Kind == 3 && one.Name != "AUDIT NOT DEFINED").Select(one => (one.Name, StandInCounts.AddressOf(one.Name)));
        Assert.Equal(wanted, counters.Select(one => (one.Label, (int)one.Addresses[0])));
        Assert.All(counters, one => Assert.Equal(4, one.Addresses.Count));
    }

    [Fact]
    public void APercentageCanHaveAKindOfItsOwn()
    {
        var kinds = new Dictionary<string, byte> { ["REPLAY PERCENT"] = 0x16, ["SPECIAL PERCENT"] = 0x16 };
        var usual = Map(StandInRom.Layout.Near, 6).Play.Counters.Select(one => (one.Label, one.Addresses[0])).ToList();
        Assert.NotEmpty(usual);
        Assert.Equal(usual, Map(StandInRom.Layout.Near, 6, kinds).Play.Counters.Select(one => (one.Label, one.Addresses[0])));
    }

    [Fact]
    public void UnusedPlacesThatShareOneNameAreNoCounts()
    {
        var whole = Map(StandInRom.Layout.Paged, 3).Play.Counters.Select(one => (one.Label, one.Addresses[0])).ToList();
        Assert.NotEmpty(whole);
        StandInCounts.Write(Archive, StandInRom.Layout.Paged, 3, unused: 60);
        Assert.Equal(whole, MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters.Select(one => (one.Label, one.Addresses[0])));
    }

    [Fact]
    public void ACountIsReadFromTheMachinesMemory()
    {
        var memory = new byte[0x2000 + 46];
        (memory[StandInCounts.AddressOf("WOZZLE HUNTS") + 2], memory[StandInCounts.AddressOf("WOZZLE HUNTS") + 3]) = (0x12, 0x34);
        var reading = MachineReading.From(memory, Map(StandInRom.Layout.Paged, 3))!;
        Assert.Equal(1234, reading.Counters["Audits/WOZZLE HUNTS"]);
        Assert.Equal(0, reading.Counters["Audits/WOZZLE FEASTS"]);
    }

    [Fact]
    public void WhenNamesAndPlacesDoNotAgreeNothingIsCounted()
    {
        // Two counts where averages should be: the rows belong to other names than it seems.
        Assert.Empty(Map(StandInRom.Layout.Paged, 5, new Dictionary<string, byte> { ["REPLAY PERCENT"] = 3, ["SPECIAL PERCENT"] = 3 }).Play.Counters);
    }

    [Fact]
    public void WithoutTheArchiveOrWithABrokenOneTheMapStaysAsItIs()
    {
        Map(StandInRom.Layout.Paged, 5);
        File.WriteAllText(Archive, "not an archive");
        Assert.Empty(MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters);
        File.Delete(Archive);
        Assert.Empty(MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters);
        Assert.Null(MemoryMap.For(Program, Table, "other_100"));
    }

    /// <summary>Makes the archive an update that has only the program, with the whole earlier version beside it.</summary>
    private string Split(string neighbor)
    {
        var whole = Path.Combine(Path.GetDirectoryName(Archive)!, neighbor + ".zip");
        File.Copy(Archive, whole);
        using var zip = System.IO.Compression.ZipFile.Open(Archive, System.IO.Compression.ZipArchiveMode.Update);
        zip.GetEntry("display.bin")!.Delete();
        return whole;
    }

    [Fact]
    public void AnUpdateTakesTheNamesFromTheVersionBesideIt()
    {
        var machine = StandInRom.Rom[..StandInRom.Rom.IndexOf('_')];
        var whole = Map(StandInRom.Layout.Paged, 5).Play.Counters.Select(one => (one.Label, one.Addresses[0])).ToList();
        Assert.NotEmpty(whole);
        var neighbor = Split(machine + "_001");
        Assert.Equal(whole, MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters.Select(one => (one.Label, one.Addresses[0])));

        // One that can't be read is passed over, and another machine's is not looked at.
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(neighbor)!, machine + "_000.zip"), "not an archive");
        Assert.Equal(whole.Count, MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters.Count);
        File.Move(neighbor, Path.Combine(Path.GetDirectoryName(neighbor)!, "other_001.zip"));
        Assert.Empty(MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters);
    }

    [Fact]
    public void AnUpdatesOwnProgramSaysWhereTheCountsAre()
    {
        // In the earlier version the places don't fit the names, which must not matter.
        Map(StandInRom.Layout.Paged, 5, new Dictionary<string, byte> { ["REPLAY PERCENT"] = 3, ["SPECIAL PERCENT"] = 3 });
        var earlier = Path.Combine(Path.GetDirectoryName(Archive)!, StandInRom.Rom[..StandInRom.Rom.IndexOf('_')] + "_001.zip");
        File.Move(Archive, earlier);
        StandInCounts.Write(Archive, StandInRom.Layout.Paged, 5);
        using (var zip = System.IO.Compression.ZipFile.Open(Archive, System.IO.Compression.ZipArchiveMode.Update))
        {
            zip.GetEntry("display.bin")!.Delete();
        }

        Assert.NotEmpty(MemoryMap.For(Program, Table, StandInRom.Rom)!.Play.Counters);
    }

    [Fact]
    public void AMachineWithLettersNamesItsCountsInTheRows()
    {
        StandInLetters.Write(Program, Folder);
        var table = Table with { RequiredRom = StandInLetters.Rom };
        var count = Assert.Single(MemoryMap.For(Program, table, StandInLetters.Rom)!.Play.Counters);
        Assert.Equal(("BOOKS ONE", 0x1F00u), (count.Label, count.Addresses[0]));
    }

    [Fact]
    public void OnlyGoalsTheRomCanCountAreOffered()
    {
        var map = Map(StandInRom.Layout.Paged, 5);
        static Achievement Goal(string id, string[] counters, int[] switches, long? score = null) =>
            new(id, id, "Do it.", AchievementTier.Regular, Measure.Goal, 1, "1") { Goal = new Goal(counters, switches, [], score) };
        IReadOnlyList<Achievement> goals = [Goal("known", ["Other", "wozzle lanes"], []), Goal("unknown", ["Other"], []), Goal("seen", ["Other"], [12]), Goal("score", [], [], 1000)];
        Assert.Equal(["known", "seen", "score"], MachineGoals.CountedBy(map, goals).Select(one => one.Id));

        // Nothing is left out for a machine that nothing is known about.
        Assert.Equal(4, MachineGoals.CountedBy(null, goals).Count);
    }
}
