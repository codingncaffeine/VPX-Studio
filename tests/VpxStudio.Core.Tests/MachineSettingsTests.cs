using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class MachineSettingsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 30, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string TablePath => Path.Combine(_root, "Tables", "Sample", "Sample v1.vpx");
    private string MemoryPath => Path.Combine(_root, "Tables", "Sample", "pinmame", "nvram", StandInMachine.Rom + ".nv");
    private string OptionsPath => Path.ChangeExtension(TablePath, ".ini");

    private LocalTable Table(byte[]? memory, bool withForm = false, bool withMaps = true, string? script = null)
    {
        if (withMaps)
        {
            StandInMachine.WriteMaps(Program);
        }

        TableFile.Write(TablePath, script ?? StandInMachine.Script(withForm));
        if (memory is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
            File.WriteAllBytes(MemoryPath, memory);
        }

        return TableScanner.Scan(Path.Combine(_root, "Tables")).Single();
    }

    private MachineSettings Ready(LocalTable table)
    {
        var (state, machine) = MachineSettings.Load(Program, table);
        Assert.Equal(SettingsState.Ready, state);
        return machine!;
    }

    private static MachineSetting Named(MachineSettings machine, string name) => machine.Settings.Single(setting => setting.Name == name);

    [Fact]
    public void SettingsAreShownInPlainWordsWithWhatTheyCanBeSetTo()
    {
        var machine = Ready(Table(StandInMachine.Memory()));

        // What nothing guards, what is not saved, and what nobody has worked out are left out.
        Assert.Equal(
            ["Volume", "Balls per game", "Free play", "Most extra balls won on one ball", "Best score after a reset", "Turn the lights down when idle", "Wozzle Kick Style", "First replay score"],
            machine.Settings.Select(setting => setting.Name));

        var volume = Named(machine, "Volume");
        Assert.True(volume.IsSlider);
        Assert.Equal((40, 0, 63, 40), (volume.Value, volume.Minimum, volume.Maximum, volume.Factory));
        Assert.Equal("Off", Named(machine, "Most extra balls won on one ball").Show(0));
        Assert.Equal("15 minutes", Named(machine, "Turn the lights down when idle").Show(15));
        Assert.Equal("1 minute", Named(machine, "Turn the lights down when idle").Show(1));
        Assert.Equal(["No", "Yes"], Named(machine, "Free play").Options.Select(option => option.Text));
        Assert.Equal(75_000_000, Named(machine, "Best score after a reset").Value);
        Assert.Equal(15_000_000.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), Named(machine, "First replay score").Show(150));

        // A game's own setting that nobody has explained keeps the maker's words and claims nothing.
        var own = Named(machine, "Wozzle Kick Style");
        Assert.Null(own.Explanation);
        Assert.Equal(SettingTopic.Rules, own.Topic);
        Assert.Equal(["Extra easy", "Hard"], own.Options.Select(option => option.Text));
        Assert.All(machine.Settings.Where(setting => setting != own), setting => Assert.EndsWith(".", setting.Explanation));
    }

    [Fact]
    public void SavingBringsTheSumsAndCopiesAlongAndTouchesNothingElse()
    {
        var before = StandInMachine.Memory();
        var machine = Ready(Table(before));
        var copy = machine.Save(new Dictionary<string, long>
        {
            [Named(machine, "Volume").Id] = 55,
            [Named(machine, "Free play").Id] = 1,
            [Named(machine, "Most extra balls won on one ball").Id] = 4,
            [Named(machine, "First replay score").Id] = 275,
        }, Now);

        var after = File.ReadAllBytes(MemoryPath);
        Assert.Equal((55, 200), (after[0], after[1]));
        Assert.Equal((1, 254), (after[4], after[5]));
        Assert.Equal((0, 4), (after[0x10], after[0x11]));
        var sum = after[0x10..0x1E].Sum(value => value);
        Assert.Equal((ushort)~sum, (ushort)((after[0x1E] << 8) | after[0x1F]));
        Assert.All(new[] { 0x20, 0x28, 0x30 }, at => Assert.Equal((0x02, 0x75), (after[at], after[at + 1])));
        var changed = Enumerable.Range(0, before.Length).Where(at => before[at] != after[at]);
        Assert.Equal([0, 1, 4, 5, 0x11, 0x1F, 0x20, 0x21, 0x28, 0x29, 0x30, 0x31], changed);

        // The file as it was is kept, and reading again shows what was saved.
        Assert.Equal(before, File.ReadAllBytes(copy));
        Assert.Equal("smpl_100 2026-12-25 09.30.00.nv", Path.GetFileName(copy));
        Assert.Equal(55, Named(Ready(Table(null)), "Volume").Value);
        Assert.False(File.Exists(OptionsPath));
    }

    [Fact]
    public void MemoryTheMachineItselfWouldNotTrustIsNotOffered()
    {
        var memory = StandInMachine.Memory();
        memory[1] ^= 1;
        memory[0x1F] ^= 1;
        var names = Ready(Table(memory)).Settings.Select(setting => setting.Name).ToList();
        Assert.Equal(["Balls per game", "Free play", "First replay score"], names);
    }

    [Fact]
    public void AGamePlayedInTheMeantimeIsNotOverwritten()
    {
        var machine = Ready(Table(StandInMachine.Memory()));
        var played = StandInMachine.Memory();
        played[0x39] = 7;
        File.WriteAllBytes(MemoryPath, played);

        var change = new Dictionary<string, long> { [Named(machine, "Volume").Id] = 10 };
        Assert.Contains("has been played since", Assert.Throws<InvalidOperationException>(() => machine.Save(change, Now)).Message);
        Assert.Equal(played, File.ReadAllBytes(MemoryPath));
        Assert.False(Directory.Exists(machine.CopiesFolder));
    }

    [Fact]
    public void AValueTheMachineDoesNotKnowIsRefused()
    {
        var machine = Ready(Table(StandInMachine.Memory()));
        foreach (var (name, value) in new[] { ("Volume", 64L), ("Balls per game", 0), ("Free play", 2), ("Best score after a reset", 1_500_000) })
        {
            Assert.Throws<InvalidOperationException>(() => machine.Save(new Dictionary<string, long> { [Named(machine, name).Id] = value }, Now));
        }

        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public void OnlyTheNewestCopiesAreKept()
    {
        for (var turn = 0; turn < 13; turn++)
        {
            var machine = Ready(Table(turn == 0 ? StandInMachine.Memory() : null));
            machine.Save(new Dictionary<string, long> { [Named(machine, "Volume").Id] = 10 + turn }, Now.AddMinutes(turn));
        }

        var copies = Directory.GetFiles(Path.Combine(Path.GetDirectoryName(MemoryPath)!, "before-changes")).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(10, copies.Count);
        Assert.Equal("smpl_100 2026-12-25 09.33.00.nv", copies[0]);
    }

    [Fact]
    public void SwitchesComeFromTheTablesOwnFormAndAreSetInItsOptionsToo()
    {
        var memory = StandInMachine.Memory();
        memory[^6] = 0x0D;
        memory[^5] = 0x80;
        memory[^3] = 0xF0;
        var machine = Ready(Table(memory, withForm: true));

        var left = Named(machine, "Left coin slot");
        Assert.Equal("4 coins for 1 credit", left.Show(left.Value));
        Assert.Equal(["4 coins for 1 credit", "2 coins for 1 credit", "1 coin for 1 credit", "1 coin for 2 credits"], left.Options.Select(option => option.Text));
        Assert.Equal("10 credits", Named(machine, "Most credits").Show(Named(machine, "Most credits").Value));
        Assert.DoesNotContain(machine.Settings, setting => setting.MakersLabel is "Worked out" or "Commented out");

        machine.Save(new Dictionary<string, long> { [left.Id] = 0, [Named(machine, "Match at the end of a game").Id] = 0x02000000, [Named(machine, "Idle tune").Id] = 0x40 }, Now);
        Assert.Equal([0x40, 0x80, 0x00, 0xF2], File.ReadAllBytes(MemoryPath)[^6..^2]);

        // The option that is no switch comes first in Visual Pinball's list and has a name of its own; an "On, Off" pair is kept as "is it on".
        Assert.Equal(
            "[TableOption]\nDIP___Left_Coin_Chute__Coins_Credit_ = 2\nDIP___Attract_tune = 1\nDIP___Match_feature = 1\n",
            File.ReadAllText(OptionsPath));
    }

    /// <summary>The emulator's file for a ROM: whatever comes first, then the levels its channels started at and the levels they have now.</summary>
    private void PutMixer(byte[] started, byte[]? now = null)
    {
        var file = new byte[120];
        "MAMECFG"u8.CopyTo(file);
        file.AsSpan(file.Length - 50).Fill(0xFF);
        started.CopyTo(file, file.Length - 50);
        (now ?? started).CopyTo(file, file.Length - 25);
        Directory.CreateDirectory(Path.GetDirectoryName(MixerPath)!);
        File.WriteAllBytes(MixerPath, file);
    }

    private string MixerPath => Path.Combine(Path.GetDirectoryName(TablePath)!, "pinmame", "cfg", StandInMachine.Rom + ".cfg");

    private byte[] MixerNow => File.ReadAllBytes(MixerPath)[^25..^22];

    [Fact]
    public void ATablesOwnVolumeIsReadWrittenAndTakenOutAgain()
    {
        var table = Table(null, withMaps: false);
        Assert.Equal(new TableSound(null, null), TableSound.Read(table));
        Assert.Equal(200, TableSound.MostMachine(table));

        // Nothing to say makes no file.
        TableSound.Save(table, new TableSound(null, null));
        Assert.False(File.Exists(OptionsPath));

        File.WriteAllText(OptionsPath, "[TableOption]\nA = 1\n\n[Player]\n; kept\nBallTrailStrength = 0.5\n");
        TableSound.Save(table, new TableSound(150, 40));
        Assert.Equal("[TableOption]\nA = 1\n\n[Player]\n; kept\nBallTrailStrength = 0.5\nSoundVolume = 40\nAudioSource.PinMAME.Gain = 1.5\n", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(150, 40), TableSound.Read(table));

        TableSound.Save(table, new TableSound(null, null));
        Assert.Equal("[TableOption]\nA = 1\n\n[Player]\n; kept\nBallTrailStrength = 0.5\n", File.ReadAllText(OptionsPath));

        // What counts for every table comes from Visual Pinball's own settings, where an empty line means its own default.
        var all = Path.Combine(_root, "VPinballX.ini");
        File.WriteAllText(all, "[Player]\nSoundVolume = 60\nAudioSource.PinMAME.Gain = \n");
        Assert.Equal((100, 60), TableSound.Usual(all, "VPinMAME"));
        Assert.Equal((100, 100), TableSound.Usual(null, "VPinMAME"));
    }

    [Fact]
    public void TheOtherEmulatorsSoundHasANameOfItsOwn()
    {
        var other = Table(null, withMaps: false, script: "Const cGameName = \"smpl_116\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");
        TableSound.Save(other, new TableSound(80, 40));
        Assert.Equal("[Player]\nSoundVolume = 40\nAudioSource.VPMU.Gain = 0.8\n", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(80, 40), TableSound.Read(other));
    }

    [Fact]
    public void ATableThatRunsNoMachineHasOnlyItsPlayfield()
    {
        // What another table left in the file for an emulator is not this table's to read or to change.
        var none = Table(null, withMaps: false, script: "Sub Table_Init\r\nEnd Sub\r\n");
        File.WriteAllText(OptionsPath, "[Player]\nSoundVolume = 40\nAudioSource.VPMU.Gain = 0.8\n");
        Assert.Equal(new TableSound(null, 40), TableSound.Read(none));
        TableSound.Save(none, new TableSound(150, 35));
        Assert.Equal("[Player]\nSoundVolume = 35\nAudioSource.VPMU.Gain = 0.8\n", File.ReadAllText(OptionsPath));
    }

    [Fact]
    public void AMachineTheEmulatorStartsSoftIsMadeLouderAtTheEmulatorFirst()
    {
        // One channel at a fifth of what it can be: five times louder is within reach, and none of it is Visual Pinball's doing.
        var table = Table(null, withMaps: false);
        PutMixer([20]);
        Assert.Equal(500, TableSound.MostMachine(table));
        Assert.Equal(new TableSound(null, null), TableSound.Read(table));

        TableSound.Save(table, new TableSound(300, null));
        Assert.Equal(60, MixerNow[0]);
        Assert.Equal("[Player]\nAudioSource.PinMAME.Gain = 1\n", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(300, null), TableSound.Read(table));

        TableSound.Save(table, new TableSound(900, null));
        Assert.Equal(100, MixerNow[0]);
        Assert.Equal(new TableSound(500, null), TableSound.Read(table));

        // Softer than the emulator starts it is Visual Pinball's part alone, and the levels are as they started.
        TableSound.Save(table, new TableSound(50, null));
        Assert.Equal(20, MixerNow[0]);
        Assert.Contains("AudioSource.PinMAME.Gain = 0.5", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(50, null), TableSound.Read(table));

        // Giving the table back to the volume for all tables puts the levels back too.
        TableSound.Save(table, new TableSound(400, null));
        TableSound.Save(table, new TableSound(null, null));
        Assert.Equal(20, MixerNow[0]);
        Assert.DoesNotContain("Gain", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(null, null), TableSound.Read(table));
    }

    [Fact]
    public void SeveralChannelsKeepTheirBalanceAndVisualPinballDoesWhatTheLevelsCannot()
    {
        var table = Table(null, withMaps: false);
        PutMixer([30, 30, 60]);
        Assert.Equal(200, TableSound.MostMachine(table));

        // The loudest channel can go from 60 to 100, and the rest of twice as loud is Visual Pinball's.
        TableSound.Save(table, new TableSound(200, null));
        Assert.Equal([50, 50, 100], MixerNow);
        Assert.Contains("AudioSource.PinMAME.Gain = 1.2", File.ReadAllText(OptionsPath));
        Assert.Equal(new TableSound(200, null), TableSound.Read(table));

        // A machine whose channels are as high as they go has only Visual Pinball's part.
        PutMixer([100, 75]);
        TableSound.Save(table, new TableSound(150, null));
        Assert.Equal([100, 75], MixerNow[..2]);
        Assert.Contains("AudioSource.PinMAME.Gain = 1.5", File.ReadAllText(OptionsPath));
    }

    [Fact]
    public async Task ATableThatWasNeverPlayedGetsItsMemoryAndItsLevelsFromAFirstRunOfTheMachine()
    {
        StandInMachine.WriteMaps(Program);
        var table = Table(null, withMaps: false);
        var roms = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(TablePath)!, "pinmame", "roms")).FullName;
        File.WriteAllBytes(Path.Combine(roms, StandInMachine.Rom + ".zip"), [1]);
        File.WriteAllBytes(Path.Combine(roms, "shared.zip"), [2]);
        table = TableScanner.Scan(Path.Combine(_root, "Tables")).Single();
        var work = Path.Combine(_root, "work");
        var (runs, leaves) = (0, true);
        Task<IReadOnlyList<int>?> Run(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel)
        {
            // The machine has its ROM and the ones it may take files from, and leaves its memory and its levels behind when it stops.
            runs++;
            Assert.Equal(["shared.zip", StandInMachine.Rom + ".zip"], Directory.GetFiles(Path.Combine(folder, "roms")).Select(Path.GetFileName).Order());
            if (leaves)
            {
                var file = new byte[120];
                "MAMECFG"u8.CopyTo(file);
                file.AsSpan(file.Length - 50).Fill(0xFF);
                (file[^50], file[^25]) = (20, 20);
                File.WriteAllBytes(Path.Combine(folder, "cfg", rom + ".cfg"), file);
                File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInMachine.Memory());
            }

            return Task.FromResult<IReadOnlyList<int>?>([]);
        }

        Assert.True(FirstRun.IsNeeded(table));
        Assert.Equal(SettingsState.NotPlayedYet, MachineSettings.Load(Program, table).State);

        // A machine that leaves nothing behind did not start, and the table is as it was.
        leaves = false;
        Assert.Equal(FirstRunResult.DidNotStart, await FirstRun.RunAsync("library", table, work, Run, TestContext.Current.CancellationToken));
        Assert.Equal(FirstRunResult.DidNotStart, await FirstRun.RunAsync("library", table, work, (_, _, _, _, _) => Task.FromResult<IReadOnlyList<int>?>(null), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(MemoryPath));
        Assert.Empty(Directory.GetFileSystemEntries(work));

        leaves = true;
        Assert.Equal(FirstRunResult.Done, await FirstRun.RunAsync("library", table, work, Run, TestContext.Current.CancellationToken));
        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath));
        Assert.Equal(SettingsState.Ready, MachineSettings.Load(Program, table).State);
        Assert.Equal(20, TableSound.LeftSoftAt(table));
        Assert.Empty(Directory.GetFileSystemEntries(work));

        // Once both files are there the machine is not run again, and without an emulator it is not run at all.
        Assert.False(FirstRun.IsNeeded(table));
        Assert.Equal(FirstRunResult.NotNeeded, await FirstRun.RunAsync("library", table, work, Run, TestContext.Current.CancellationToken));
        Assert.Equal(2, runs);
        File.Delete(MixerPath);
        Assert.Equal(FirstRunResult.NotNeeded, await FirstRun.RunAsync(null, table, work, Run, TestContext.Current.CancellationToken));

        // A table that was played keeps its own memory: only what is missing is taken from the run.
        var played = StandInMachine.Memory();
        played[0x39] = 7;
        File.WriteAllBytes(MemoryPath, played);
        Assert.Equal(FirstRunResult.Done, await FirstRun.RunAsync("library", table, work, Run, TestContext.Current.CancellationToken));
        Assert.Equal(played, File.ReadAllBytes(MemoryPath));
        Assert.True(File.Exists(MixerPath));
    }

    [Fact]
    public void OnlyAMachineLeftAtHalfOrLessCountsAsSoft()
    {
        var table = Table(null, withMaps: false);
        PutMixer([50]);
        Assert.Equal(50, TableSound.LeftSoftAt(table));
        PutMixer([75, 50]);
        Assert.Null(TableSound.LeftSoftAt(table));
        PutMixer([20], [60]);
        Assert.Null(TableSound.LeftSoftAt(table));
    }

    [Fact]
    public void AFileThatIsNotTheEmulatorsIsLeftAlone()
    {
        var table = Table(null, withMaps: false);
        PutMixer([20], [120]);
        Assert.Null(MachineMixer.Read(MixerPath));
        PutMixer([20, 0xFF], [20, 30]);
        Assert.Null(MachineMixer.Read(MixerPath));
        File.WriteAllBytes(MixerPath, new byte[120]);
        Assert.Null(MachineMixer.Read(MixerPath));
        Assert.Equal(200, TableSound.MostMachine(table));

        var before = File.ReadAllBytes(MixerPath);
        TableSound.Save(table, new TableSound(180, null));
        Assert.Equal(before, File.ReadAllBytes(MixerPath));
        Assert.Contains("AudioSource.PinMAME.Gain = 1.8", File.ReadAllText(OptionsPath));
    }

    [Fact]
    public void ATableWithAnOldCameraFileAndNoSettingsFileKeepsItsCamera()
    {
        var table = Table(null, withMaps: false);
        File.WriteAllText(Path.ChangeExtension(table.TablePath, ".pov"), "camera");
        Assert.Throws<InvalidOperationException>(() => TableSound.Save(table, new TableSound(150, null)));
        Assert.False(File.Exists(OptionsPath));
    }

    [Fact]
    public void ATableWithNoMapStillShowsItsOwnSwitches()
    {
        var table = Table(new byte[302], withForm: true, withMaps: false);
        var machine = Ready(table);
        Assert.Equal(4, machine.Settings.Count);
        Assert.All(machine.Settings, setting => Assert.StartsWith("switches:", setting.Id));

        // How the switches stand now is none of the choices: it is shown as that, and not as one of them.
        var odd = new byte[302];
        odd[^6] = 0x02;
        var left = Named(Ready(Table(odd, withForm: true, withMaps: false)), "Left coin slot");
        Assert.Equal("Something else (leave as it is)", left.Show(left.Value));
    }

    [Fact]
    public void AnOldCameraFileIsNotSwitchedOffByAddingAnOptionsFile()
    {
        var table = Table(new byte[302], withForm: true, withMaps: false);
        File.WriteAllText(Path.ChangeExtension(TablePath, ".pov"), "");
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, table).State);
        File.WriteAllText(OptionsPath, "[Player]\n");
        Assert.Equal(SettingsState.Ready, MachineSettings.Load(Program, table).State);
    }

    [Fact]
    public void WhyThereIsNothingToChangeIsKnown()
    {
        Assert.Equal(SettingsState.NotPlayedYet, MachineSettings.Load(Program, Table(null)).State);
        Assert.Equal(SettingsState.NotReadable, MachineSettings.Load(Program, Table(new byte[50])).State);
        Assert.Equal(SettingsState.NoMachine, MachineSettings.Load(Program, Table(null, script: "Sub Table_Init\r\nEnd Sub")).State);
        Assert.Equal(SettingsState.NoMachine, MachineSettings.Load(Program, Table(null, script: "Const cGameName = \"smpl_100\"\r\nSet Controller = CreateObject(\"Other.Controller\")")).State);
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(null, Table(StandInMachine.Memory())).State);
        File.WriteAllText(Path.Combine(MemoryMap.FolderFor(Program), "maps", "sample.map.json"), "{ not json");
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, TableScanner.Scan(_root).Single()).State);
    }

    [Fact]
    public void AMapCannotNameAFileOutsideTheMaps()
    {
        var table = Table(StandInMachine.Memory());
        File.Copy(Path.Combine(MemoryMap.FolderFor(Program), "maps", "sample.map.json"), Path.Combine(_root, "outside.json"));
        File.WriteAllText(Path.Combine(MemoryMap.FolderFor(Program), "index.json"), """{ "smpl_100": "../../../../outside.json" }""");
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, table).State);
    }

    [Fact]
    public void FourBitMemoryKeepsItsOtherHalf()
    {
        using var machine = System.Text.Json.JsonDocument.Parse("""{ "endian": "big", "memory_layout": [ { "address": 0, "size": 8, "type": "nvram", "nibble": "high" } ] }""");
        using var map = System.Text.Json.JsonDocument.Parse("""
            { "_metadata": { "platform": "x", "validation": { "mirror": [ { "length": 4, "offsets": [ 0, 4 ] } ] } },
              "adjustments": { "a": { "1": { "label": "First Replay Level", "encoding": "bcd", "start": 0, "length": 3 } } } }
            """);
        var parsed = MemoryMap.Parse(map.RootElement, machine.RootElement, "x");
        var data = new byte[8 + MemoryMap.Trailer];
        data.AsSpan(0, 8).Fill(0x1F);
        var memory = new SavedMemory(data, parsed);
        Assert.Equal(111, memory.Read(parsed.Settings[0]));
        memory.Write(parsed.Settings[0], 250);
        Assert.Equal(250, memory.Read(parsed.Settings[0]));
        Assert.Equal([0x2F, 0x5F, 0x0F, 0x1F, 0x2F, 0x5F, 0x0F, 0x1F], memory.ToArray()[..8]);
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.Write(parsed.Settings[0], 1000));
    }

    [Theory]
    [InlineData("", "[TableOption]\nA = 1\nB = 2\n")]
    [InlineData("[Player]\nVolume = 5\n", "[Player]\nVolume = 5\n\n[TableOption]\nA = 1\nB = 2\n")]
    [InlineData("[TableOption]\n; note\nB = 9\nC = 4\n\n[Player]\nA = 7\n", "[TableOption]\n; note\nB = 2\nC = 4\nA = 1\n\n[Player]\nA = 7\n")]
    [InlineData("[tableoption]\r\na=3\r\n", "[tableoption]\r\na = 1\r\nB = 2\r\n")]
    public void OnlyTheOptionsAskedForChangeInTheOptionsFile(string before, string after)
    {
        Assert.Equal(after, TableOptions.With(before, new Dictionary<string, int> { ["A"] = 1, ["B"] = 2 }));
    }

    [Theory]
    [InlineData("Max E.B. Per B.I.P.", "Most extra balls won on one ball", SettingTopic.Awards)]
    [InlineData("HSTD Reset Count", "Games until high scores reset", SettingTopic.HighScores)]
    [InlineData("Replay Level #2", "Second replay score", SettingTopic.Awards)]
    [InlineData("High Score #3", "High score 3 after a reset", SettingTopic.HighScores)]
    [InlineData("Balls/Game", "Balls per game", SettingTopic.Basics)]
    [InlineData("Coin chute 1 and 2 control", "Left and right slots priced together", SettingTopic.Credits)]
    public void TheMakersShortLabelsAreSpelledOut(string label, string name, SettingTopic topic)
    {
        var text = SettingWords.Describe(label, ownRules: false);
        Assert.Equal((name, topic), (text.Name, text.Topic));
        Assert.NotNull(text.Explanation);
    }

    [Fact]
    public void ASettingNobodyHasExplainedIsNotGuessedAt()
    {
        Assert.NotNull(SettingWords.Describe("WOZZLE TIMER", ownRules: true).Explanation);
        Assert.Null(SettingWords.Describe("WOZZLE STYLE", ownRules: true).Explanation);
        Assert.Equal("Wozzle style", SettingWords.Describe("WOZZLE STYLE", ownRules: true).Name);
    }

    [Theory]
    [InlineData("FREEZE TIME", "Freeze time", SettingTopic.Basics)]
    [InlineData("OUTLANE TOGGLE", "Outlane toggle", SettingTopic.Rules)]
    [InlineData("MBALL RESTART", "Multiball restart", SettingTopic.Rules)]
    [InlineData("RECALL TOP LANE", "Recall top lane", SettingTopic.Rules)]
    [InlineData("MAX EBS FROM RAMP", "Most extra balls from ramp", SettingTopic.Awards)]
    [InlineData("ALLOW VOLUME EFFECTS", "Allow volume effects", SettingTopic.Sound)]
    public void AGamesOwnRulesKeepTheirNamesAndAreExplained(string label, string name, SettingTopic topic)
    {
        var text = SettingWords.Describe(label, ownRules: true);
        Assert.Equal((name, topic), (text.Name, text.Topic));
        Assert.NotNull(text.Explanation);
    }

    [Theory]
    [InlineData("Jackpot Diff.", "Jackpot difficulty")]
    [InlineData("Ramp Ex. Ball 2", "Ramp extra ball 2")]
    [InlineData("Tunnel M.B. S.J. W/Bomb", "Tunnel multiball super jackpot with Bomb")]
    [InlineData("2ND+ Tower E.B. Every", "Second and later Tower extra ball Every")]
    [InlineData("Dis. L. Ramp Div.", "Disable left Ramp diverter")]
    [InlineData("L.M.S. Lit", "L.M.S. Lit")]
    [InlineData("2X Scoring Timer Inc.", "2X Scoring Timer increase")]
    public void ShortFormsInsideOtherLabelsAreSpelledOutToo(string label, string name)
    {
        Assert.Equal(name, SettingWords.Spell(label));
    }

    [Theory]
    [InlineData("EXTRA HARD", "x", "Extra hard")]
    [InlineData("AUTO", "x", "Automatic")]
    [InlineData("4/1", "Left coin chute (Coins/Credit)", "4 coins for 1 credit")]
    [InlineData("1/2", "Game speed", "1/2")]
    [InlineData("1 credit/4 coins", "x", "4 coins for 1 credit")]
    [InlineData("2 credits/coin", "x", "1 coin for 2 credits")]
    [InlineData("incentive: 1@2, 2@4", "x", "Bonus price: 1 credit after 2 coins, 2 credits after 4 coins")]
    [InlineData("USA 10", "x", "USA 10")]
    public void ChoicesReadLikeSentences(string value, string label, string words)
    {
        Assert.Equal(words, SettingWords.Choice(value, label));
    }

    [Fact]
    public void NumbersInAFormAreReadTheWayTheLanguageReadsThem()
    {
        const string script = """"
            Set vpmShowDips = GetRef("Dips")
            Sub Dips
              .AddForm 1,1,"x"
              .AddFrame 1,1,1,"High switch",32768,Array("no",0,"yes",32768)
              .AddFrame 1,1,1,"Negative number",&H8000,Array("no",0,"yes",&H8000)
              .AddFrame 1,1,1,"Marked long",&H8000&,Array("no ""quotes""",0,"yes, really",&H8000&)
              .AddFrame 0, 0, 60, "", 0,_
                Array("DIP  1",&H00000001,"DIP  2",&H00000002)
              .AddFrame 1,1,1,"High switch",&H00010000,Array("no",0,"yes",&H00010000)
            End Sub
            Sub Other
              .AddFrame 1,1,1,"Elsewhere",1,Array("no",0,"yes",1)
            End Sub
            """";
        var form = SwitchForm.Read(script);
        Assert.Equal([0x8000u, 0xFFFF8000u, 0x8000u, 1u, 2u, 0x10000u], form.Select(option => option.Mask));
        Assert.Equal("no \"quotes\"", form[2].Choices[0].Label);
        Assert.Equal("yes, really", form[2].Choices[1].Label);
        Assert.True(form[3].IsCheckBox);
        Assert.Equal("DIP - High switch (1)", form[5].OptionName);
        Assert.Equal("DIP___High_switch__1_", form[5].Key);
        Assert.Empty(SwitchForm.Read("Sub editDips\n.AddFrame 1,1,1,\"x\",1,Array(\"a\",0,\"b\",1)\nEnd Sub"));
        Assert.Empty(SwitchForm.Read(null));
    }
}
