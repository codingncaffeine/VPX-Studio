using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class FirmwareTipsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("LoadVPM \"01560000\", \"WPC.VBS\", 3.26", "wpc.vbs")]
    [InlineData("  LoadVPM\"01120100\",\"sega.vbs\",3.02", "sega.vbs")]
    [InlineData("    LoadVPMALT \"\", \"spike2.vbs\", 3.61", "spike2.vbs")]
    [InlineData("Sub LoadVPM(VPMver, VBSfile, VBSver)\nEnd Sub\nLoadVPM \"1\", \"gts3.vbs\", 3", "gts3.vbs")]
    [InlineData("' LoadVPM \"1\", \"de.vbs\", 3\nLoadVPM \"1\", \"sam.vbs\", 3", "sam.vbs")]
    [InlineData("' LoadVPM \"1\", \"de.vbs\", 3", null)]
    [InlineData("Set Controller = CreateObject(\"VPinMAME.Controller\")", null)]
    [InlineData("LoadVPM version, hardwareFile, 3", null)]
    public void TheHardwareScriptIsTheOneTheTableReallyLoads(string script, string? file)
    {
        Assert.Equal(file, VpxFile.HardwareScriptIn(script));
    }

    [Theory]
    [InlineData("gts3.vbs", MachineHardware.GottliebSystem3)]
    [InlineData("GTS3.VBS", MachineHardware.GottliebSystem3)]
    [InlineData("sys80.vbs", MachineHardware.GottliebSystem80)]
    [InlineData("sam.vbs", MachineHardware.Sam)]
    [InlineData("spike1.vbs", MachineHardware.Spike)]
    [InlineData("spike2.vbs", MachineHardware.Spike)]
    [InlineData("sega.vbs", MachineHardware.Whitestar)]
    [InlineData("de.vbs", MachineHardware.DataEast)]
    [InlineData("wpc.vbs", MachineHardware.Wpc)]
    [InlineData("s11.vbs", MachineHardware.WilliamsSystem11)]
    [InlineData("6803.vbs", MachineHardware.Bally6803)]
    [InlineData("bally.vbs", MachineHardware.BallyEarly)]
    [InlineData("capcom.vbs", MachineHardware.Capcom)]
    [InlineData("something-else.vbs", null)]
    [InlineData(null, null)]
    public void AHardwareScriptNamesTheElectronics(string? file, MachineHardware? hardware)
    {
        Assert.Equal(hardware, FirmwareTips.FromScript(file));
    }

    [Theory]
    [InlineData("Gottlieb", 1978, "SS", MachineHardware.GottliebSystem1)]
    [InlineData("Gottlieb", 1984, "SS", MachineHardware.GottliebSystem80)]
    [InlineData("Premier", 1987, "SS", MachineHardware.GottliebSystem80)]
    [InlineData("Gottlieb", 1993, "SS", MachineHardware.GottliebSystem3)]
    [InlineData("Williams", 1981, "SS", MachineHardware.WilliamsEarly)]
    [InlineData("Williams", 1987, "SS", MachineHardware.WilliamsSystem11)]
    [InlineData("Williams", 1993, "SS", MachineHardware.Wpc)]
    [InlineData("Bally", 1980, "SS", MachineHardware.BallyEarly)]
    [InlineData("Bally", 1987, "SS", MachineHardware.Bally6803)]
    [InlineData("Bally", 1995, "SS", MachineHardware.Wpc)]
    [InlineData("Midway", 1992, "SS", MachineHardware.Wpc)]
    [InlineData("Data East", 1991, "SS", MachineHardware.DataEast)]
    [InlineData("Sega", 1997, "SS", MachineHardware.Whitestar)]
    [InlineData("Stern", 1980, "SS", MachineHardware.BallyEarly)]
    [InlineData("Stern", 2003, "SS", MachineHardware.Whitestar)]
    [InlineData("Stern", 2011, "SS", MachineHardware.Sam)]
    [InlineData("Stern", 2019, "SS", MachineHardware.SternModern)]
    [InlineData("Capcom", 1996, "SS", MachineHardware.Capcom)]
    // A year in which the maker built on two designs gives no answer, and neither does a machine with no electronics.
    [InlineData("Gottlieb", 1980, "SS", null)]
    [InlineData("Gottlieb", 1989, "SS", null)]
    [InlineData("Williams", 1990, "SS", null)]
    [InlineData("Sega", 1995, "SS", null)]
    [InlineData("Gottlieb", 1978, "EM", null)]
    [InlineData("Williams", 1965, null, null)]
    [InlineData("Northwind", 1993, "SS", null)]
    [InlineData("Original", 2021, "SS", null)]
    [InlineData("", 1993, "SS", null)]
    public void AMakerAndAYearNameTheElectronicsWhenThereIsOnlyOneAnswer(string maker, int year, string? type, MachineHardware? hardware)
    {
        Assert.Equal(hardware, FirmwareTips.FromMaker(maker, year, type));
    }

    private static LocalTable Table(string? hardwareScript, string? emulator = "VPinMAME", bool scriptRead = true) =>
        new("/tables/a/a.vpx", [], false, false) { HardwareScript = hardwareScript, Emulator = emulator, ScriptRead = scriptRead };

    private RomCatalog Roms()
    {
        var program = Path.Combine(_root, "install", "VPinballX_BGFX");
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(program))!);
        File.WriteAllText(RomCatalog.PathFor(program), """
            { "drivers": [
              { "id": "donor_l4", "description": "Donor Machine (L-4)", "manufacturer": "Williams", "year": "1993", "root_driver": "donor_l4" },
              { "id": "donor_f1", "description": "Donor Machine (Free Play)", "manufacturer": "Somebody", "year": "2024", "clone_of": "donor_l4", "root_driver": "donor_l4" }
            ] }
            """);
        return RomCatalog.Load(program);
    }

    [Fact]
    public void ATableOfThePlayersOwnAnswersBeforeTheMakerAndYearDo()
    {
        var game = new CatalogGame { Id = "g", Name = "Sample Machine", Manufacturer = "Gottlieb", Year = 1993, Type = "SS" };

        Assert.Equal(MachineHardware.GottliebSystem3, FirmwareTips.HardwareOf(game, [], RomCatalog.Empty, []));
        Assert.Equal(MachineHardware.Sam, FirmwareTips.HardwareOf(game, [Table("sam.vbs")], RomCatalog.Empty, []));

        // A script the app knows nothing about gives no tips: the maker's usual ones would be for another machine.
        Assert.Null(FirmwareTips.HardwareOf(game, [Table("something-else.vbs")], RomCatalog.Empty, []));

        // Unless its ROM says which machine it is. A hardware script the app does know still comes first.
        Assert.Equal(MachineHardware.GottliebSystem3Buttons, FirmwareTips.HardwareOf(game, [Table("something-else.vbs")], RomCatalog.Empty, [], MachineHardware.GottliebSystem3Buttons));
        Assert.Equal(MachineHardware.Sam, FirmwareTips.HardwareOf(game, [Table("sam.vbs")], RomCatalog.Empty, [], MachineHardware.GottliebSystem3Buttons));
        Assert.Null(FirmwareTips.HardwareOf(game, [Table(null, emulator: null)], RomCatalog.Empty, [], MachineHardware.GottliebSystem3Buttons));

        // A table that emulates no machine has no firmware.
        Assert.Null(FirmwareTips.HardwareOf(game, [Table(null, emulator: null)], RomCatalog.Empty, []));

        // A table that runs the machine's software some other way, or whose script cannot be read, leaves the maker and year to answer.
        Assert.Equal(MachineHardware.GottliebSystem3, FirmwareTips.HardwareOf(game, [Table(null, emulator: "Other")], RomCatalog.Empty, []));
        Assert.Equal(MachineHardware.GottliebSystem3, FirmwareTips.HardwareOf(game, [Table(null, emulator: null, scriptRead: false)], RomCatalog.Empty, []));
    }

    [Theory]
    [InlineData("0x0D0A", MachineHardware.GottliebSystem3)]
    [InlineData("0x06BF", MachineHardware.GottliebSystem3Buttons)]
    public void ARomNamesTheMachineWhenTheEmulatorHasAMapOfItsMemory(string balls, MachineHardware hardware)
    {
        var program = Path.Combine(_root, "maps", "VPinballX_BGFX");
        StandInMenu.WriteMaps(program, balls);
        Assert.Equal(hardware, FirmwareTips.FromRom(program, Table("something-else.vbs") with { RequiredRom = StandInMenu.Rom }));
        Assert.Null(FirmwareTips.FromRom(program, Table("something-else.vbs") with { RequiredRom = "unknown" }));
        Assert.Null(FirmwareTips.FromRom(program, Table("something-else.vbs", emulator: null) with { RequiredRom = StandInMenu.Rom }));
        Assert.Null(FirmwareTips.FromRom(null, Table("something-else.vbs") with { RequiredRom = StandInMenu.Rom }));
    }

    [Fact]
    public void ANewTableBuiltAroundAnOlderMachinesRomGetsThatMachinesTips()
    {
        var game = new CatalogGame { Id = "g", Name = "A New Theme", Manufacturer = "Original", Year = 2022, Type = "SS" };

        // The variant is dated long after the machine: the ROM it is a variant of says what the machine is.
        Assert.Equal(MachineHardware.Wpc, FirmwareTips.HardwareOf(game, [], Roms(), ["donor_f1"]));
        Assert.Equal(MachineHardware.Wpc, FirmwareTips.HardwareOf(game, [], Roms(), ["unknown", "donor_l4"]));
        Assert.Null(FirmwareTips.HardwareOf(game, [], Roms(), ["unknown"]));
        Assert.Null(FirmwareTips.HardwareOf(game, [], Roms(), []));
    }

    [Fact]
    public void EveryKindOfElectronicsHasANameAndTipsWithTheOnesToActOnFirst()
    {
        foreach (var hardware in Enum.GetValues<MachineHardware>())
        {
            var tips = FirmwareTips.For(hardware);
            Assert.False(string.IsNullOrWhiteSpace(FirmwareTips.NameOf(hardware)));
            Assert.NotEmpty(tips);
            Assert.All(tips, tip =>
            {
                Assert.False(string.IsNullOrWhiteSpace(tip.Title));
                Assert.EndsWith(".", tip.Text);
                Assert.All(tip.Steps, step => Assert.EndsWith(".", step));
            });
            Assert.Equal(tips.OrderByDescending(tip => tip.BeforePlaying).Select(tip => tip.Title), tips.Select(tip => tip.Title));
        }

        // The machine that takes no coins until its memory is set up says how, step by step, before anything else.
        var first = FirmwareTips.For(MachineHardware.GottliebSystem3)[0];
        Assert.True(first.BeforePlaying);
        Assert.Equal("Before your first game", first.Title);
        Assert.Equal(5, first.Steps.Count);
        Assert.Contains("Game Adjustments", first.Steps[2]);

        // The older machines of that maker have no such menu: their prices are switches, and the tip says where those are.
        var older = FirmwareTips.For(MachineHardware.GottliebSystem80)[0];
        Assert.True(older.BeforePlaying);
        Assert.Equal("If a coin gives no credit", older.Title);
        Assert.Contains("in-game menu (F12)", older.Text);
        Assert.Empty(older.Steps);
    }
}
