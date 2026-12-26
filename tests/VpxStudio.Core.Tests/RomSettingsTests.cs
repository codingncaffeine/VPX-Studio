using System.Globalization;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class RomSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Folder => Path.Combine(_root, "Tables", "Sample");
    private string MemoryPath => Path.Combine(Folder, "pinmame", "nvram", StandInRom.Rom + ".nv");

    private (SettingsState State, MachineSettings? Machine) Load(StandInRom.Layout layout = StandInRom.Layout.Paged, byte[]? memory = null, Action<Dictionary<string, byte[]>>? change = null)
    {
        StandInRom.Write(Program, Folder, layout, change);
        TableFile.Write(Path.Combine(Folder, "Sample.vpx"), $"LoadVPM \"01560000\", \"sega.vbs\", 3.02\r\nConst cGameName = \"{StandInRom.Rom}\"\r\n");
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.WriteAllBytes(MemoryPath, memory ?? StandInRom.Memory());
        return MachineSettings.Load(Program, TableScanner.Scan(Path.Combine(_root, "Tables")).Single());
    }

    private static string Shown(MachineSettings machine, string label) =>
        machine.Settings.Single(setting => setting.MakersLabel == label) is var setting ? setting.Show(setting.Value) : "";

    [Fact]
    public void AMachineThatAllowsMoreTiltWarningsIsReadAsWell()
    {
        var (state, machine) = Load(change: files =>
        {
            var row = files["cpu.bin"].AsSpan().IndexOf<byte>([0x2C, 0x1E, 0x09, 0x00, 0x03]);
            files["cpu.bin"][row + 4] = 0x05;
        });
        Assert.Equal(SettingsState.Ready, state);
        Assert.Equal(5, machine!.Settings.Single(setting => setting.MakersLabel == "TILT WARNINGS").Maximum);
        Assert.Equal(20, machine.Settings.Count);
    }

    [Theory]
    [InlineData(StandInRom.Layout.Paged)]
    [InlineData(StandInRom.Layout.Near)]
    [InlineData(StandInRom.Layout.Wide)]
    public void TheMachinesOwnRomNamesItsSettingsInEveryLayout(StandInRom.Layout layout)
    {
        var (state, machine) = Load(layout);
        Assert.Equal(SettingsState.Ready, state);

        // What the machine does rather than keeps, and what has no known choices, is left out.
        var labels = machine!.Settings.Select(setting => setting.MakersLabel).ToList();
        Assert.DoesNotContain("AUDITS RESET", labels);
        Assert.DoesNotContain("RESTORE HISCORES", labels);
        Assert.DoesNotContain("LOCATION ID", labels);
        Assert.DoesNotContain("KNOCKER VOLUME", labels);
        Assert.Equal(20, labels.Count);

        Assert.Equal("10%", Shown(machine, "REPLAY/MANUAL"));
        Assert.Equal("Credit", Shown(machine, "REPLAY AWARD"));
        Assert.Equal("Moderate", Shown(machine, "GAME DIFFICULTY"));
        Assert.Equal("8%", Shown(machine, "MATCH PERCENT"));
        Assert.Equal("30", Shown(machine, "CREDIT LIMIT"));
        Assert.Equal("1", Shown(machine, "HIGH SCORE #4 AWARDS"));
        Assert.Equal(250_000_000.ToString("N0", CultureInfo.CurrentCulture), Shown(machine, "DEFAULT HIGH SCORE #1"));
        Assert.Equal(2000.ToString("N0", CultureInfo.CurrentCulture), Shown(machine, "HSTD RESET COUNT"));
        Assert.Equal("No", Shown(machine, "FREE PLAY"));
        Assert.Equal("On", Shown(machine, "CUSTOM MESSAGE"));
        Assert.Equal("On", Shown(machine, "ATTRACT MODE MUSIC"));
        Assert.Equal("Off", Shown(machine, "TIMED PLUNGER"));

        // The words come in the order this ROM has them, and a game's own settings follow the empty places.
        Assert.Equal(["Extra easy", "Easy", "Moderate", "Hard", "Extra hard"], machine.Settings.Single(setting => setting.MakersLabel == "WOZZLE CRITERION").Options.Select(option => option.Text));
        Assert.Equal("Hard", Shown(machine, "WOZZLE CRITERION"));
        Assert.Equal("Yes", Shown(machine, "WOZZLE EB MEMORY"));
        Assert.Equal("5", Shown(machine, "WOZZLE HITS"));
    }

    [Fact]
    public void SpecialValuesAreAmongTheChoices()
    {
        var machine = Load().Machine!;
        List<string> Choices(string label) => machine.Settings.Single(setting => setting.MakersLabel == label).Options.Select(option => option.Text).ToList();
        Assert.Equal("Fixed scores", Choices("REPLAY/MANUAL")[0]);
        Assert.Equal(["10%", "Off"], Choices("MATCH PERCENT")[^2..]);
        Assert.Equal(["Off", "15 seconds", "16 seconds"], Choices("TIMED PLUNGER")[..3]);
        Assert.Equal("Never", Choices("HSTD RESET COUNT")[0]);
        Assert.Equal(["2", "3", "4", "5"], Choices("BALLS PER GAME"));
    }

    [Fact]
    public void AChangeIsWrittenInDecimalAndTheSumFollows()
    {
        var machine = Load().Machine!;
        string Id(string label) => machine.Settings.Single(setting => setting.MakersLabel == label).Id;
        machine.Save(new Dictionary<string, long>
        {
            [Id("CREDIT LIMIT")] = 45,
            [Id("MATCH PERCENT")] = 11,
            [Id("HSTD RESET COUNT")] = 1500,
            [Id("DEFAULT HIGH SCORE #1")] = 1_234_500_000,
            [Id("WOZZLE HITS")] = 12,
        }, new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));

        var saved = File.ReadAllBytes(MemoryPath);
        Assert.Equal((0x45, 0x11, 0x15, 0x00), (saved[0x1E0B], saved[0x1E07], saved[0x1E17], saved[0x1E18]));
        Assert.Equal([0x12, 0x34, 0x50, 0x00, 0x00], saved[0x1E0D..0x1E12]);
        Assert.Equal(0x12, saved[0x1E82]);
        Assert.Equal(StandInRom.Sum(saved), StandInRom.StoredSum(saved));
    }

    [Fact]
    public void TheFactorySettingsComeFromTheRomOnlyWhenTheyAreRecognized()
    {
        // The player changed a few things: the rest still shows which block of the ROM the factory's are.
        var machine = Load(memory: StandInRom.Memory((0x08, 0x05), (0x19, 0x01))).Machine!;
        var balls = machine.Settings.Single(setting => setting.MakersLabel == "BALLS PER GAME");
        Assert.Equal((5, 3), (balls.Value, balls.Factory));
        Assert.Null(machine.Settings.Single(setting => setting.MakersLabel == "WOZZLE HITS").Factory);

        machine = Load(change: files => files["cpu.bin"].AsSpan(0x5123, 0x40).Fill(0xEE)).Machine!;
        Assert.All(machine.Settings, setting => Assert.Null(setting.Factory));
    }

    [Fact]
    public void ARomThatIsNotLaidOutAsExpectedOffersNothing()
    {
        // Another limit where the credit limit should be: the names and the rows do not belong together.
        Assert.Equal(SettingsState.NotMapped, Load(change: files => files["cpu.bin"][0x6200 + (12 * 5) + 4] = 0x40).State);
        Assert.Equal(SettingsState.NotMapped, Load(change: files => files.Remove("display.bin")).State);
        Assert.Equal(SettingsState.NotMapped, Load(change: files => files.Remove("cpu.bin")).State);
        Assert.Equal(SettingsState.NotMapped, Load(change: files => files["display.bin"].AsSpan().Fill(0x41)).State);

        File.WriteAllText(Path.Combine(Folder, "pinmame", "roms", StandInRom.Rom + ".zip"), "not an archive");
        Assert.Equal(SettingsState.NotReadable, MachineSettings.Load(Program, TableScanner.Scan(_root).Single()).State);
        File.Delete(Path.Combine(Folder, "pinmame", "roms", StandInRom.Rom + ".zip"));
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, TableScanner.Scan(_root).Single()).State);
    }

    [Fact]
    public void NothingIsOfferedWhenTheMachineWouldThrowItsSettingsAway()
    {
        var memory = StandInRom.Memory();
        memory[0x1FD0] ^= 1;
        Assert.Equal(SettingsState.NotMapped, Load(memory: memory).State);
    }

    [Fact]
    public void ScoresKeptInTwoPlacesAreLeftOut()
    {
        // The second score one byte closer: its highest digits are then kept somewhere else.
        var machine = Load(change: files => files["cpu.bin"][0x6200 + (15 * 5) + 2] = 0x11).Machine!;
        Assert.DoesNotContain(machine.Settings, setting => setting.MakersLabel.StartsWith("DEFAULT HIGH SCORE", StringComparison.Ordinal));
    }
}
