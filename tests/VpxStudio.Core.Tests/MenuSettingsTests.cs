using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class MenuSettingsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 30, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Pinmame => Path.Combine(_root, "Tables", "Sample", "pinmame");
    private string MemoryPath => Path.Combine(Pinmame, "nvram", StandInMenu.Rom + ".nv");

    private LocalTable Table(byte[]? memory, bool withMenu = true)
    {
        StandInMenu.WriteMaps(Program);
        StandInMenu.WriteArchive(Path.Combine(Pinmame, "roms", StandInMenu.Rom + ".zip"), withMenu);
        TableFile.Write(Path.Combine(_root, "Tables", "Sample", "Sample v1.vpx"), StandInMenu.Script());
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

    private static MachineSetting Labeled(MachineSettings machine, string label) => machine.Settings.Single(setting => setting.MakersLabel == label);

    [Fact]
    public void TheMenusOwnRoutinesSayWhatEachSettingCanBe()
    {
        var machine = Ready(Table(StandInMenu.Memory()));

        // The setting that only counts with "fine-tune" is not among them.
        Assert.Equal(
            ["FIRST REPLAY LEVEL", "GAME PRICING", "COIN METER", "BALLS PER GAME", "TILT WARNINGS", "GAME MODE", "GAME PERCENT PAYOUT", "FREE PLAY", "HIGH GAMES RESET", "ATTRACT SOUND", "GAME DIFFICULTY", "WOZZLE EXTRA BALL"],
            machine.Settings.Select(setting => setting.MakersLabel));
        Assert.Equal(["1", "2", "3", "4", "5"], Labeled(machine, "BALLS PER GAME").Options.Select(option => option.Text));
        Assert.Equal(["Replay", "Add a ball", "Novelty"], Labeled(machine, "GAME MODE").Options.Select(option => option.Text));
        Assert.Equal("1,500", Labeled(machine, "HIGH GAMES RESET").Show(0x15));
        Assert.Equal("24%", Labeled(machine, "GAME PERCENT PAYOUT").Show(0x24));
        Assert.Equal(100, Labeled(machine, "GAME PERCENT PAYOUT").Options.Count);

        // Prices of one's own are made of settings that are not shown, so they are no choice here.
        Assert.Equal(["Australia 1: 1/3x20¢, 2/$1", "United States: 1/50¢", "Universal: 1/1 coin"], Labeled(machine, "GAME PRICING").Options.Select(option => option.Text));

        var score = Labeled(machine, "FIRST REPLAY LEVEL");
        Assert.Equal((150, 1_000_000), (score.Value, score.Scale));
        Assert.Equal("150,000,000", score.Show(150));
        Assert.Equal(SettingTopic.Rules, Labeled(machine, "WOZZLE EXTRA BALL").Topic);
        Assert.Contains("Fine-tune", Labeled(machine, "GAME DIFFICULTY").Explanation);
    }

    [Fact]
    public void AChangeIsMadeInAllThreeCopiesWithWhatBelongsToIt()
    {
        var table = Table(StandInMenu.Memory());
        var machine = Ready(table);
        machine.Save(new Dictionary<string, long>
        {
            [Labeled(machine, "BALLS PER GAME").Id] = 5,
            [Labeled(machine, "GAME MODE").Id] = 2,
            [Labeled(machine, "FIRST REPLAY LEVEL").Id] = 1234,
            [Labeled(machine, "GAME DIFFICULTY").Id] = 3,
        }, Now);

        var saved = File.ReadAllBytes(MemoryPath);
        foreach (var copy in new[] { 0xD00, 0xE00, 0xF00 })
        {
            Assert.Equal((0x12, 0x34, 5, 2, 3), (saved[copy + 1], saved[copy + 2], saved[copy + 0x0A], saved[copy + 0x0C], saved[copy + 0x11]));

            // The machine clears this one itself when the prize for a replay changes.
            Assert.Equal(0, saved[copy + 0x0D]);
        }

        // Nothing outside the settings changes.
        var before = StandInMenu.Memory();
        Assert.All(Enumerable.Range(0, before.Length).Where(at => at is < 0xD00 or >= 0x1000), at => Assert.Equal(before[at], saved[at]));

        // The factory's settings are still recognized, and "fine-tune" has brought its own setting along.
        var after = Ready(table);
        Assert.Equal((5, 3), (Labeled(after, "BALLS PER GAME").Value, Labeled(after, "BALLS PER GAME").Factory));
        Assert.Equal((1234, 150), (Labeled(after, "FIRST REPLAY LEVEL").Value, Labeled(after, "FIRST REPLAY LEVEL").Factory));
        Assert.Contains(after.Settings, setting => setting.MakersLabel == "WOZZLE TIME");
    }

    [Fact]
    public void ChangesTheMachineUndoesAreRefused()
    {
        var machine = Ready(Table(StandInMenu.Memory()));

        // The share comes after the prize in the menu, so both hold; a share the menu has no step for does not.
        machine.Save(new Dictionary<string, long> { [Labeled(machine, "GAME MODE").Id] = 1, [Labeled(machine, "GAME PERCENT PAYOUT").Id] = 0x30 }, Now);
        Assert.Equal((1, 0x30), (File.ReadAllBytes(MemoryPath)[0xD0C], File.ReadAllBytes(MemoryPath)[0xD0D]));

        var again = Ready(TableScanner.Scan(Path.Combine(_root, "Tables")).Single());
        var before = File.ReadAllBytes(MemoryPath);
        Assert.Throws<InvalidOperationException>(() => again.Save(new Dictionary<string, long> { [Labeled(again, "BALLS PER GAME").Id] = 9 }, Now));
        Assert.Equal(before, File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public void NothingIsOfferedWhenTheCopiesDisagreeOrTheRomIsOfAnotherKind()
    {
        var memory = StandInMenu.Memory();
        memory[0xE0A] = 5;
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, Table(memory)).State);
        Assert.Equal(SettingsState.NotMapped, MachineSettings.Load(Program, Table(StandInMenu.Memory(), withMenu: false)).State);
    }

    /// <summary>Stands in for the machine: setting it up needs one particular number of presses, and coins count only after that.</summary>
    private sealed class Machine
    {
        public int Presses { get; set; } = 4;

        /// <summary>The buttons that set the machine up, when it takes no others.</summary>
        public int[]? Buttons { get; set; }

        public byte CreditsPerGame { get; set; } = 3;
        public Action Meanwhile { get; set; } = () => { };
        public List<string> Folders { get; } = [];

        public async Task<IReadOnlyList<int>?> RunAsync(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel)
        {
            lock (Folders)
            {
                Folders.Add(folder);
            }

            await Task.Yield();
            cancel.ThrowIfCancellationRequested();
            Assert.True(File.Exists(Path.Combine(folder, "roms", rom + ".zip")));
            var path = Path.Combine(folder, "nvram", rom + ".nv");
            if (steps.All(step => step.What != "read"))
            {
                Assert.False(File.Exists(path));
                File.WriteAllBytes(path, (Buttons is null ? steps.Count(step => step.What == "press") == Presses : steps.Where(step => step.What == "press").Select(step => step.First).SequenceEqual(Buttons)) ? StandInMenu.Memory() : new byte[StandInMenu.MemorySize]);
                Meanwhile();
                return [];
            }

            // Playing with coins leaves credits behind, which must not reach the table.
            var memory = File.ReadAllBytes(path);
            memory[StandInMenu.Credits] = CreditsPerGame;
            File.WriteAllBytes(path, memory);
            return [0, CreditsPerGame];
        }
    }

    private Task SetUp(LocalTable table, Machine machine, CancellationToken? cancel = null) =>
        FirstSetup.RunAsync(Program, table, Path.Combine(_root, "work"), Now, machine.RunAsync, cancel ?? TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task AMachineThatWasNeverSetUpIsSetUpWithWhicheverMenuItHas(int presses)
    {
        var table = Table(new byte[StandInMenu.MemorySize]);
        Assert.True(FirstSetup.IsNeeded(Program, table));
        Assert.Equal(SettingsState.NotSetUp, MachineSettings.Load(Program, table).State);

        await SetUp(table, new Machine { Presses = presses });
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(MemoryPath));
        Assert.False(FirstSetup.IsNeeded(Program, table));
        Assert.Equal(SettingsState.Ready, MachineSettings.Load(Program, table).State);

        // The memory as it was is kept, and the copies made for this are gone.
        Assert.Equal(new byte[StandInMenu.MemorySize], File.ReadAllBytes(Directory.GetFiles(Path.Combine(Pinmame, "nvram", "before-changes")).Single()));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "work")));

        // Doing it again would clear the scores, so it is refused.
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Presses = presses }));
    }

    [Fact]
    public async Task AMachineWithItsButtonsInOtherPlacesIsSetUpToo()
    {
        var table = Table(new byte[StandInMenu.MemorySize]);
        await SetUp(table, new Machine { Buttons = [-8, 4, 3, 3] });
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(MemoryPath));
        Assert.False(FirstSetup.IsNeeded(Program, table));
    }

    [Fact]
    public async Task ATableThatWasNeverPlayedCanBeSetUpToo()
    {
        var table = Table(null);
        Assert.True(FirstSetup.IsNeeded(Program, table));
        await SetUp(table, new Machine());
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(MemoryPath));
        Assert.False(Directory.Exists(Path.Combine(Pinmame, "nvram", "before-changes")));
    }

    [Fact]
    public async Task NothingChangesUnlessCoinsBuyCreditsAfterwards()
    {
        var empty = new byte[StandInMenu.MemorySize];
        var table = Table(empty);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { CreditsPerGame = 0 }));
        Assert.Contains("nothing was changed", refused.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Presses = 99 }));
        Assert.Equal(empty, File.ReadAllBytes(MemoryPath));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "work")));
    }

    [Fact]
    public async Task ATablePlayedInTheMeantimeIsLeftAlone()
    {
        var table = Table(new byte[StandInMenu.MemorySize]);
        var played = new byte[StandInMenu.MemorySize];
        played[5] = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Meanwhile = () => { lock (table) { File.WriteAllBytes(MemoryPath, played); } } }));
        Assert.Equal(played, File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public async Task StoppingLeavesTheTableAsItWas()
    {
        var table = Table(new byte[StandInMenu.MemorySize]);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SetUp(table, new Machine { Meanwhile = cancel.Cancel }, cancel.Token));
        Assert.Equal(new byte[StandInMenu.MemorySize], File.ReadAllBytes(MemoryPath));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "work")));
    }

    [Fact]
    public async Task AMachineThatTakesAMomentToStopIsWaitedForBeforeItsFolderGoes()
    {
        var table = Table(new byte[StandInMenu.MemorySize]);
        using var cancel = new CancellationTokenSource();
        var stopped = 0;
        async Task<IReadOnlyList<int>?> Run(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken stop)
        {
            // One stops at once. The others save their memory on the way out, like real ones.
            var slow = steps.Count(step => step.What == "press") == 4;
            await cancel.CancelAsync();
            await Task.Delay(slow ? 250 : 0, CancellationToken.None);
            Directory.CreateDirectory(Path.Combine(folder, "nvram"));
            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), []);
            Interlocked.Increment(ref stopped);
            throw new OperationCanceledException(stop);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FirstSetup.RunAsync(Program, table, Path.Combine(_root, "work"), Now, Run, cancel.Token));
        Assert.Equal(3, stopped);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "work")));
    }

    [Fact]
    public void OtherMachinesAreNeverOfferedIt()
    {
        StandInMachine.WriteMaps(Program);
        var folder = Path.Combine(_root, "Tables", "Other");
        TableFile.Write(Path.Combine(folder, "Other.vpx"), StandInMachine.Script());
        Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
        File.WriteAllBytes(Path.Combine(folder, "pinmame", "roms", StandInMachine.Rom + ".zip"), []);
        Assert.False(FirstSetup.IsNeeded(Program, TableScanner.Scan(folder).Single()));
    }

    [Fact]
    public void StepsSurviveTheTripToTheOtherProcess()
    {
        foreach (var step in new[] { MachineStep.Wait(900), MachineStep.Press(-8, 1200), MachineStep.Read(0x16) })
        {
            Assert.Equal(step, MachineStep.Parse(step.ToString()));
        }

        Assert.Null(MachineStep.Parse("press:x:1"));
        Assert.Null(MachineProcess.Main(["--version"]));
    }
}
