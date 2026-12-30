using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class VpxFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Table(string name, string? script, int sectorSize = 4096, int padding = 6000)
    {
        var path = Path.Combine(_root, name);
        TableFile.Write(path, script, sectorSize, padding);
        return path;
    }

    [Theory]
    [InlineData(4096, 6000)]
    [InlineData(512, 6000)]
    [InlineData(4096, 300000)]
    [InlineData(512, 300000)]
    [InlineData(4096, 100)]
    [InlineData(512, 100)]
    public void TheRomIsReadOutOfTheTableFilesScript(int sectorSize, int padding)
    {
        var table = Table("table.vpx", TableFile.ScriptFor("Comet_L4"), sectorSize, padding);

        Assert.Equal("comet_l4", VpxFile.RequiredRom(table));
        Assert.Contains("Const cGameName = \"Comet_L4\"", VpxFile.ReadScript(table));
    }

    [Theory]
    [InlineData("Set mCtl = CreateObject(\"VPMU.Controller\")\r\nmCtl.GameName = \"abc_123\"", "abc_123")]
    [InlineData("Set mCtl = CreateObject(\"VPMU.Controller\")\r\nSet mDmd = CreateObject(\"FlexDMD.FlexDMD\")\r\nmDmd.GameName = \"score\"\r\n'mCtl.GameName = \"old_100\"\r\nmCtl.GameName = \"abc_123\"", "abc_123")]
    [InlineData("Set mCtl = CreateObject(\"VPMU.Controller\")\r\nSet mDmd = CreateObject(\"FlexDMD.FlexDMD\")\r\nmDmd.GameName = \"score\"", null)]
    [InlineData("'Set mDmd = CreateObject(\"VPMU.Controller\")\r\nSet mCtl = CreateObject(\"VPMU.Controller\")\r\nmDmd.GameName = \"score\"", null)]
    public void AControllerMayHaveAnyName(string script, string? rom) => Assert.Equal(rom, VpxFile.RomIn(script));

    [Theory]
    [InlineData("LoadVPM \"1\", \"de.vbs\", 3\nConst cGameName = \"abc_123\"", "abc_123")]
    [InlineData("LoadVPM \"1\", \"de.vbs\", 3\ncGameName=\"ABC\" ' the default", "abc")]
    [InlineData("LoadVPM \"1\", \"de.vbs\", 3\n'Const cGameName = \"old_1\"\n  ' Const cGameName = \"old_2\"\nConst cGameName = \"new_3\"", "new_3")]
    [InlineData("Set Controller = CreateObject(\"VPinMAME.Controller\")\nWith Controller\n.GameName = \"direct_1\"\nEnd With", "direct_1")]
    [InlineData("LoadVPM \"1\", \"sam.vbs\", 3\nConst B2ScGameName = \"backglass_name\"\nConst cGameName = \"real_rom\"", "real_rom")]
    [InlineData("LoadVPMALT \"1\", \"de.vbs\", 3\nDim x : Const cGameName = \"same_line\" : x = 1", "same_line")]
    [InlineData("Const cGameName = \"newer_1\"\nSet Controller = CreateObject(\"Other.Controller\") : Controller.GameName = cGameName", "newer_1")]
    [InlineData("Set Controller = CreateObject(\"VPinMAME.Controller\")\nFlexDMD.GameName = \"display_name\"\nController.GameName = \"the_rom\"", "the_rom")]
    [InlineData("Set Controller = CreateObject(\"VPinMAME.Controller\")\nFlexDMD.GameName = \"display_only\"", null)]
    [InlineData("Set B2S = CreateObject(\"B2S.Server\")\nConst cGameName = \"backglass_only\"", null)]
    [InlineData("Const cGameName = \"my_original\"\nFlexDMD.GameName = cGameName", null)]
    [InlineData("' LoadVPM \"1\", \"de.vbs\", 3\nConst cGameName = \"commented_loader\"", null)]
    [InlineData("LoadVPM \"1\", \"de.vbs\", 3\ncGameName = Array(RomSet1, RomSet2)(Choice)\nConst RomSet1 = \"one\"", null)]
    [InlineData("Sub Table_Init\nEnd Sub", null)]
    public void TheRomNameComesFromTheLineTheScriptReallyUses(string script, string? rom)
    {
        Assert.Equal(rom, VpxFile.RomIn(script));
    }

    [Fact]
    public void ATableWithoutAScriptOrAFileThatIsNoTableAsksForNothing()
    {
        Assert.Null(VpxFile.RequiredRom(Table("no script.vpx", null)));
        Assert.Null(VpxFile.RequiredRom(Path.Combine(_root, "missing.vpx")));

        File.WriteAllText(Path.Combine(_root, "text.vpx"), "this is not a table file at all, however long it goes on for");
        Assert.Null(VpxFile.RequiredRom(Path.Combine(_root, "text.vpx")));

        File.WriteAllBytes(Path.Combine(_root, "empty.vpx"), []);
        Assert.Null(VpxFile.RequiredRom(Path.Combine(_root, "empty.vpx")));
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(512)]
    public void ADamagedTableFileIsGivenUpOnQuickly(int sectorSize)
    {
        var good = TableFile.Bytes(TableFile.ScriptFor("comet_l4"), sectorSize, 300000);

        // Cut short at every kind of place, and with its insides overwritten so that the links run in circles.
        foreach (var length in new[] { 8, 76, 511, sectorSize, sectorSize * 3, good.Length / 2, good.Length - sectorSize, good.Length - 1 })
        {
            File.WriteAllBytes(Path.Combine(_root, $"cut-{length}.vpx"), good[..length]);
            _ = VpxFile.RequiredRom(Path.Combine(_root, $"cut-{length}.vpx"));
        }

        foreach (var filler in new byte[] { 0x00, 0x01, 0x7F, 0xFF })
        {
            var bad = (byte[])good.Clone();
            Array.Fill(bad, filler, bad.Length - (sectorSize * 2), sectorSize * 2);
            File.WriteAllBytes(Path.Combine(_root, $"loop-{filler}.vpx"), bad);
            Assert.Null(VpxFile.RequiredRom(Path.Combine(_root, $"loop-{filler}.vpx")));
        }

        var header = (byte[])good.Clone();
        Array.Fill(header, (byte)0xEE, 30, 60);
        File.WriteAllBytes(Path.Combine(_root, "header.vpx"), header);
        Assert.Null(VpxFile.RequiredRom(Path.Combine(_root, "header.vpx")));
    }

    [Fact]
    public void TheAnswerFollowsTheFileWhenItChanges()
    {
        var table = Table("table.vpx", TableFile.ScriptFor("first_rom"));
        Assert.Equal("first_rom", VpxFile.RequiredRom(table));

        TableFile.Write(table, TableFile.ScriptFor("the_second_rom"));
        File.SetLastWriteTimeUtc(table, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal("the_second_rom", VpxFile.RequiredRom(table));
    }

    [Fact]
    public async Task ScanningSaysWhichRomEachTableAsksForAndWhetherItIsThere()
    {
        Table(Path.Combine("Tables", "has it", "One.vpx"), TableFile.ScriptFor("comet_l4"));
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "Tables", "has it", "pinmame", "roms")).FullName, "comet_l4.zip"), []);
        Table(Path.Combine("Tables", "wrong one", "Two.vpx"), TableFile.ScriptFor("comet2_a1"));
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "Tables", "wrong one", "pinmame", "roms")).FullName, "comet2_a0.zip"), []);
        Table(Path.Combine("Tables", "original", "Three.vpx"), "Const cGameName = \"my_original\"");

        var tables = TableScanner.Scan(Path.Combine(_root, "Tables"));

        Assert.Equal(["comet_l4", null, "comet2_a1"], tables.Select(table => table.RequiredRom));
        Assert.Equal(["VPinMAME", null, "VPinMAME"], tables.Select(table => table.Emulator));
        Assert.All(tables, table => Assert.True(table.ScriptRead));
        Assert.False(VpxFile.HasScript(Table("empty script.vpx", null)));
        Assert.Equal([true, false, false], tables.Select(table => table.HasRequiredRom));

        // The ROM a table asks for says which game it is, even before that ROM is in its folder.
        var matcher = new TableMatcher(await Sample.CatalogAsync());
        var catalog = await Sample.CatalogAsync();
        Assert.True(matcher.Compare(tables[2], catalog.Find("g-comet2")!).RomAgrees);
        Assert.False(matcher.Compare(tables[2], catalog.Find("g-comet")!).RomAgrees);
    }

    [Fact]
    public void TheTablesAreRememberedAndOnlyAChangedOneIsReadAgain()
    {
        var folder = Path.Combine(_root, "Tables");
        var (same, changed) = (Path.Combine(folder, "a", "Same.vpx"), Path.Combine(folder, "b", "Changed.vpx"));
        TableFile.Write(same, TableFile.ScriptFor("abc_123"));
        TableFile.Write(changed, TableFile.ScriptFor("abc_123"));
        File.WriteAllText(Path.ChangeExtension(same, ".info"), """{ "VPX": { "RunCount": 3, "RunTime": 90 }, "User": { "Favorite": 1 } }""");
        var memory = Path.Combine(_root, "tables.json");
        var tables = TableScanner.Scan(folder);
        LibraryMemory.Save(memory, folder, tables);

        var back = LibraryMemory.Load(memory, folder)!;
        Assert.Equal(tables.Select(table => table with { RomNames = [] }), back.Select(table => table with { RomNames = [] }));
        Assert.Equal((3, true, "abc_123"), (back[0].Stats.Plays, back[0].IsFavorite, back[0].RequiredRom));
        Assert.Null(LibraryMemory.Load(memory, Path.Combine(_root, "Other")));

        // A table that was never read here, with nothing readable inside: what is said of it can only come from the memory.
        var twin = Path.Combine(folder, "a", "Twin.vpx");
        File.WriteAllBytes(twin, new byte[new FileInfo(same).Length]);
        File.SetLastWriteTimeUtc(twin, File.GetLastWriteTimeUtc(same));
        File.Delete(same);
        File.WriteAllText(memory, File.ReadAllText(memory).Replace("Same.vpx", "Twin.vpx", StringComparison.Ordinal));
        LibraryMemory.Load(memory, folder);
        TableFile.Write(changed, TableFile.ScriptFor("another_1"));
        Assert.Equal(["abc_123", "another_1"], TableScanner.Scan(folder).Select(table => table.RequiredRom));

        // A drive that is unplugged does not wipe out what is known, and a damaged file is no answer.
        LibraryMemory.Save(memory, Path.Combine(_root, "Gone"), []);
        Assert.Equal(2, LibraryMemory.Load(memory, folder)!.Count);
        File.WriteAllText(memory, "{ \"Folder\": ");
        Assert.Null(LibraryMemory.Load(memory, folder));
    }
}
