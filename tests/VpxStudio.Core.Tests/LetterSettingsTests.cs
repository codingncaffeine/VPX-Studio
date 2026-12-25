using System.Globalization;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class LetterSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Folder => Path.Combine(_root, "Tables", "Sample");
    private string MemoryPath => Path.Combine(Folder, "pinmame", "nvram", StandInLetters.Rom + ".nv");

    private (SettingsState State, MachineSettings? Machine) Load(byte[]? memory = null, Action<byte[]>? change = null)
    {
        StandInLetters.Write(Program, Folder, change);
        TableFile.Write(Path.Combine(Folder, "Sample.vpx"), $"LoadVPM \"01560000\", \"de.vbs\", 3.02\r\nConst cGameName = \"{StandInLetters.Rom}\"\r\n");
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.WriteAllBytes(MemoryPath, memory ?? StandInLetters.Memory());
        return MachineSettings.Load(Program, TableScanner.Scan(Path.Combine(_root, "Tables")).Single());
    }

    private static string Shown(MachineSettings machine, string label) =>
        machine.Settings.Single(setting => setting.MakersLabel == label) is var setting ? setting.Show(setting.Value) : "";

    [Fact]
    public void RowsThatNameTheirSettingsAreRead()
    {
        var (state, machine) = Load(StandInLetters.Memory((0x0D, 0x05)));
        Assert.Equal(SettingsState.Ready, state);
        var labels = machine!.Settings.Select(setting => setting.MakersLabel).ToList();

        // What clears the books, what isn't a setting, and what has choices without words is left out.
        Assert.DoesNotContain(labels, label => label.EndsWith("RESET", StringComparison.Ordinal) || label.StartsWith("EXPAND", StringComparison.Ordinal) || label is "WOZZLE HATCH" or "WOZZLE PIT" or "BOOKS ONE");
        Assert.Equal(19, labels.Count);

        Assert.Equal("10%", Shown(machine, "REPLAY/MANUAL"));
        Assert.Equal(4_000_000.ToString("N0", CultureInfo.CurrentCulture), Shown(machine, "START REPLAY"));
        Assert.Equal("Credit", Shown(machine, "GAME AWARDS"));
        Assert.Equal("3", Shown(machine, "LIMIT EX BALLS"));
        Assert.Equal("8%", Shown(machine, "MATCH PERCENT"));
        Assert.Equal("1", Shown(machine, "TILT WARNINGS"));
        Assert.Equal("Yes", Shown(machine, "HISCORES ALLOWED"));
        Assert.Equal(1500.ToString("N0", CultureInfo.CurrentCulture), Shown(machine, "CLEAN GAME EVERY"));
        Assert.Equal("On", Shown(machine, "CUSTOM MESSAGE"));
        Assert.Equal("12", Shown(machine, "WOZZLE DANCE"));
        var balls = machine.Settings.Single(setting => setting.MakersLabel == "BALLS PER GAME");
        Assert.Equal((5, 3), (balls.Value, balls.Factory));
        Assert.Equal(5, machine.Settings.Single(setting => setting.MakersLabel == "GAME RULES").Options.Count);
    }

    [Fact]
    public void AChangeIsWrittenInDecimalAndTheSumFollows()
    {
        var machine = Load().Machine!;
        string Id(string label) => machine.Settings.Single(setting => setting.MakersLabel == label).Id;
        machine.Save(new Dictionary<string, long>
        {
            [Id("CREDITS LIMIT")] = 45,
            [Id("MATCH PERCENT")] = 11,
            [Id("BACKUP WORLD RECORD")] = 9_100_000,
            [Id("WOZZLE DANCE")] = 25,
        }, new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));

        var saved = File.ReadAllBytes(MemoryPath);
        Assert.Equal((0x45, 0x11, 0x25), (saved[0x1E0F], saved[0x1E03], saved[0x1E64]));
        Assert.Equal([0x09, 0x10, 0x00, 0x00], saved[0x1E1D..0x1E21]);
        Assert.Equal(StandInLetters.Sum(saved), StandInLetters.StoredSum(saved));
    }

    [Fact]
    public void ARomThatIsNotLaidOutAsExpectedOffersNothing()
    {
        Assert.Equal(SettingsState.NotMapped, Load(change: rom => rom[StandInLetters.RowOf("CREDITS") + 5] = 0x40).State);
        Assert.Equal(SettingsState.NotMapped, Load(change: rom => rom.AsSpan(0x6000, 0x20).Fill(0xFF)).State);
        Assert.Equal(SettingsState.NotMapped, Load(change: rom => rom[StandInLetters.RowOf("FREE") + 6] = 0x00).State);

        var memory = StandInLetters.Memory();
        memory[0x1FD0] ^= 1;
        Assert.Equal(SettingsState.NotMapped, Load(memory).State);
    }

    [Fact]
    public void AMachineThatChecksNothingIsOfferedWhileItsMemoryFitsTheMap()
    {
        const string rom = "wzzl_050";
        var maps = Path.Combine(Path.GetDirectoryName(Program)!, "plugins", "pinmame", "memmaps");
        Directory.CreateDirectory(Path.Combine(maps, "platforms"));
        File.WriteAllText(Path.Combine(maps, "index.json"), $$"""{ "{{rom}}": "old.map.json" }""");
        File.WriteAllText(Path.Combine(maps, "platforms", "dataeast.json"), """{ "endian": "big", "memory_layout": [ { "address": 0, "size": 256, "type": "nvram" } ] }""");
        List<string> entries =
        [
            """{ "label": "Balls Game", "start": 0, "encoding": "int", "min": 2, "max": 9, "default": 3 }""",
            """{ "label": "Start Replay", "start": 1, "encoding": "int", "min": 0, "max": 9900000, "default": 2400000, "scale": 100000 }""",
            """{ "label": "Easy Rules", "start": 2, "encoding": "enum", "values": [ "OFF", "ON" ] }""",
            """{ "label": "Audit Reset", "start": 3, "encoding": "enum", "values": [ "OFF", "ON" ] }""",
            """{ "label": "Award Replay", "start": 4, "encoding": "enum", "values": [ "Credits", "Ticket" ] }""",
            """{ "label": "Award Replay", "start": 5, "encoding": "enum", "values": [ "Credits", "Score" ] }""",
        ];
        entries.AddRange(Enumerable.Range(6, 40).Select(at => $$"""{ "label": "Wozzle Part {{(char)('A' + (at % 26))}}{{at}}", "start": {{at}}, "encoding": "int", "min": 0, "max": 5 }"""));
        File.WriteAllText(Path.Combine(maps, "old.map.json"), $$"""{ "_metadata": { "platform": "dataeast" }, "adjustments": { "Feature Adjustments": { {{string.Join(",", entries.Select((entry, index) => $"\"{index}\": {entry}"))}} } } }""");
        TableFile.Write(Path.Combine(Folder, "Sample.vpx"), $"LoadVPM \"01560000\", \"de.vbs\", 3.02\r\nConst cGameName = \"{rom}\"\r\n");
        var path = Path.Combine(Folder, "pinmame", "nvram", rom + ".nv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var memory = new byte[256 + 46];
        (memory[0], memory[1]) = (3, 24);
        File.WriteAllBytes(path, memory);

        var (state, machine) = MachineSettings.Load(Program, TableScanner.Scan(Path.Combine(_root, "Tables")).Single());
        Assert.Equal(SettingsState.Ready, state);
        Assert.Equal(42, machine!.Settings.Count);
        var start = machine.Settings.Single(setting => setting.MakersLabel == "Start Replay");
        Assert.Equal((24, 0, 99, 24), (start.Value, start.Minimum, start.Maximum, start.Factory));
        Assert.Equal(2_400_000.ToString("N0", CultureInfo.CurrentCulture), start.Show(start.Value));
        machine.Save(new Dictionary<string, long> { [machine.Settings.Single(setting => setting.Name == "Balls per game").Id] = 5 }, DateTimeOffset.UnixEpoch);
        memory[0] = 5;
        Assert.Equal(memory, File.ReadAllBytes(path));

        // One value the map has no room for: whatever is in this memory, it is not what the map describes.
        memory[9] = 77;
        File.WriteAllBytes(path, memory);
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, TableScanner.Scan(Path.Combine(_root, "Tables")).Single()).State);
    }
}
