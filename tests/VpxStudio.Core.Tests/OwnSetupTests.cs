using System.IO.Compression;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Vpx;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

/// <summary>The first setup of machines on VPMU, which open a setup of their own and start no game until it is saved.</summary>
public sealed class OwnSetupTests : IDisposable
{
    private const string Rom = StandInOwnSetup.Rom;
    private const int Setting = StandInOwnSetup.Setting, Volume = StandInOwnSetup.Volume;
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 30, 0, TimeSpan.Zero);
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program => Path.Combine(_root, "install", "VPinballX_BGFX");
    private string Library => Path.Combine(_root, "user", "plugins", "vpmu", "libvpmu.so");
    private string TablePath => Path.Combine(_root, "Tables", "Sample", "Sample v1.vpx");
    private string Pinmame => Path.Combine(_root, "Tables", "Sample", "pinmame");
    private string MemoryPath => Path.Combine(Pinmame, "nvram", Rom + ".nv");
    private string Work => Path.Combine(_root, "work");

    private static byte[] Copy(byte saved, byte volume = 13) => StandInOwnSetup.Copy(saved, volume);

    private static byte[] Memory(params byte[][] copies) => StandInOwnSetup.Memory(copies);

    private static byte[] New() => StandInOwnSetup.New();

    private LocalTable Table(byte[]? memory, string rom = Rom, bool withSetup = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        Directory.CreateDirectory(Path.GetDirectoryName(Library)!);
        File.WriteAllBytes(Library, []);
        var archive = Path.Combine(Pinmame, "roms", rom + ".zip");
        StandInOwnSetup.WriteGameFile(archive, withSetup);

        // The archive's time is part of what is remembered about it.
        File.SetLastWriteTimeUtc(archive, DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 100_000)));
        TableFile.Write(TablePath, $"Const cGameName = \"{rom}\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath)!);
        File.Delete(MemoryPath);
        if (memory is not null)
        {
            File.WriteAllBytes(MemoryPath, memory);
        }

        return TableScanner.Scan(Path.Combine(_root, "Tables")).Single();
    }

    /// <summary>Stands in for the machine: it saves its setup when the right buttons are pressed behind an open coin door.</summary>
    private sealed class Machine
    {
        /// <summary>What the machine saves at the end, given its settings as they were. Null saves nothing.</summary>
        public Func<byte[], byte[]?> Saves { get; set; } = was => Copy(2, was[Volume]);
        public Action Meanwhile { get; set; } = () => { };
        public bool Starts { get; set; } = true;
        public List<(string Library, string Steps)> Runs { get; } = [];

        public async Task<IReadOnlyList<int>?> RunAsync(string library, string rom, string folder, IReadOnlyList<MachineStep> steps, CancellationToken cancel)
        {
            await Task.Yield();
            cancel.ThrowIfCancellationRequested();
            Runs.Add((library, string.Join(' ', steps.Where(step => step.What != "wait").Select(step => $"{step.What}:{step.First}" + (step.What == "set" ? $":{step.Second}" : "")))));
            Assert.True(File.Exists(Path.Combine(folder, "roms", rom + ".zip")));
            if (!Starts)
            {
                return null;
            }

            var path = Path.Combine(folder, "nvram", rom + ".nv");
            var copies = FirstSetup.SettingsCopies(File.Exists(path) ? File.ReadAllBytes(path) : New()).Values.ToList();
            if (Saves(copies[^1]) is { } saved)
            {
                copies.Add(saved);
            }

            File.WriteAllBytes(path, Memory([.. copies]));
            Meanwhile();
            return [];
        }
    }

    private Task SetUp(LocalTable table, Machine machine, CancellationToken? cancel = null) =>
        FirstSetup.RunAsync(Program, table, Work, Now, machine.RunAsync, cancel ?? TestContext.Current.CancellationToken, Library);

    [Fact]
    public void CopiesOfRunsThatWereCutShortAreRemovedAndTheGameFileTheyPointToStays()
    {
        var root = Directory.CreateTempSubdirectory("vpx-studio-test-").FullName;
        try
        {
            var game = Path.Combine(root, "game.zip");
            File.WriteAllText(game, "game");
            var work = Path.Combine(root, "work");
            foreach (var name in new[] { "setup-old", "first-run-old", "setup-new", "manuals" })
            {
                Directory.CreateDirectory(Path.Combine(work, name, "roms"));
                if (!OperatingSystem.IsWindows())
                {
                    File.CreateSymbolicLink(Path.Combine(work, name, "roms", "game.zip"), game);
                }

                Directory.SetLastWriteTimeUtc(Path.Combine(work, name), DateTime.UtcNow.AddHours(name == "setup-new" ? 0 : -2));
            }

            FirstRun.ClearLeftovers(work);
            FirstRun.ClearLeftovers(Path.Combine(root, "not-there"));

            Assert.Equal(["manuals", "setup-new"], Directory.GetDirectories(work).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal("game", File.ReadAllText(game));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OnlyANewMachineThatHasSuchASetupIsOfferedIt()
    {
        Assert.Equal(SetupKind.OwnSetup, FirstSetup.KindOf(Program, Table(null), Library));
        Assert.Equal(SetupKind.OwnSetup, FirstSetup.KindOf(Program, Table(New()), Library));
        Assert.True(FirstSetup.IsNeeded(Program, Table(New()), Library));

        // A change that someone saved means the setup is behind them.
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, Table(Memory(Copy(0), Copy(0), Copy(0), Copy(2))), Library));

        // No VPMU to run it with, a program without such a setup, and a machine whose buttons are not known.
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, Table(null), null));
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, Table(null), Path.Combine(_root, "missing.so")));
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, Table(null, withSetup: false), Library));
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, Table(null, "smpl_116"), Library));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSetupIsSavedWithTheButtonsBehindTheCoinDoor(bool played)
    {
        var before = played ? New() : null;
        var table = Table(before);
        var machine = new Machine();

        await SetUp(table, machine);

        // The door is opened, Minus steps back to "save and exit", Select saves, and the door is shut again.
        Assert.Equal([(Library, "set:124:0 press:111 press:109 set:124:1")], machine.Runs);
        var copies = FirstSetup.SettingsCopies(File.ReadAllBytes(MemoryPath));
        Assert.Equal([0u, 1u, 2u, 3u], copies.Keys);
        Assert.Equal(2, copies[3][Setting]);
        Assert.Equal(SetupKind.None, FirstSetup.KindOf(Program, table, Library));
        Assert.Equal(played, Directory.Exists(Path.Combine(Pinmame, "nvram", "before-changes")));
        if (played)
        {
            Assert.Equal(before, File.ReadAllBytes(Directory.GetFiles(Path.Combine(Pinmame, "nvram", "before-changes")).Single()));
        }

        Assert.Empty(Directory.GetFileSystemEntries(Work));

        // The machine's screen gets a place beside the table, and one that is there is never replaced.
        var layout = Path.ChangeExtension(TablePath, ".nix");
        Assert.Contains("Src: ctrl://VPMU/display?id=0", File.ReadAllText(layout));
        File.WriteAllText(layout, "the author's own");
        Assert.False(Vpmu.GiveScreenLayout(TablePath));
        Assert.Equal("the author's own", File.ReadAllText(layout));

        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, machine));
    }

    [Fact]
    public async Task NothingChangesUnlessTheMachineSavedItsSetup()
    {
        var before = New();
        var table = Table(before);

        // It saved nothing, it only turned its volume down, or it did not run at all.
        var nothing = await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Saves = _ => null }));
        Assert.Contains("nothing was changed", nothing.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Saves = was => Copy(0, (byte)(was[Volume] - 1)) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Starts = false }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => FirstSetup.RunAsync(Program, table, Work, Now, new Machine().RunAsync, TestContext.Current.CancellationToken));

        Assert.Equal(before, File.ReadAllBytes(MemoryPath));
        Assert.False(Directory.Exists(Path.Combine(Pinmame, "nvram", "before-changes")));
        Assert.False(File.Exists(Path.ChangeExtension(TablePath, ".nix")));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
    }

    [Fact]
    public async Task ATablePlayedInTheMeantimeIsLeftAlone()
    {
        var table = Table(New());
        var played = Memory(Copy(0), Copy(0), Copy(0, 11));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SetUp(table, new Machine { Meanwhile = () => File.WriteAllBytes(MemoryPath, played) }));
        Assert.Equal(played, File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public void TheButtonsAreWhereEachMachineHasThem()
    {
        Assert.Equal((124, 109, 111), FirstSetup.GuidedButtons("dpool_116"));
        Assert.Equal((125, 109, 111), FirstSetup.GuidedButtons("godzilla_117"));
        Assert.Equal((1024, 1009, 1011), FirstSetup.GuidedButtons("dnd_111h"));
        Assert.Equal((125, 109, 111), FirstSetup.GuidedButtons("jpark_116h"));
        Assert.Equal((124, 109, 111), FirstSetup.GuidedButtons("jpark_105e"));
        Assert.Null(FirstSetup.GuidedButtons("smpl_116"));

        foreach (var step in new[] { MachineStep.Set(124, 0), MachineStep.Set(1024, 1) })
        {
            Assert.Equal(step, MachineStep.Parse(step.ToString()));
        }
    }

    [Fact]
    public void AGameFilesNameSaysWhichModelAndVersionItIs()
    {
        Assert.Equal("the Pro model, version 1.17.0", Vpmu.SoftwareOf("godzilla_117")!.ToString());
        Assert.Equal("the Premium/LE model, version 1.17.0", Vpmu.SoftwareOf("godzilla_117h")!.ToString());
        Assert.Equal("the Home Edition model, version 1.05.0", Vpmu.SoftwareOf("jpark_105e")!.ToString());
        Assert.Null(Vpmu.SoftwareOf("smpl_116"));
        Assert.Null(Vpmu.SoftwareOf("jpark_115hc"));

        Assert.Equal(Vpmu.SoftwareOf("godzilla_117h"), Vpmu.SoftwareIn(Path.Combine(_root, "sample_le-1_17_0_spike2.Release.8G.sdcard.raw.zip")));
        Assert.Equal(Vpmu.SoftwareOf("dpool_116"), Vpmu.SoftwareIn(Path.Combine(_root, "sample_pro-1_16_0.Release.8G.sdcard.raw.zip")));
        Assert.Null(Vpmu.SoftwareIn(Path.Combine(_root, "dpool_116.zip")));

        // A renamed archive still has the maker's name inside.
        var renamed = Path.Combine(_root, "godzilla_117.zip");
        using (var zip = ZipFile.Open(renamed, ZipArchiveMode.Create))
        {
            zip.CreateEntry("sample_le-1_17_0_spike2.Release.8G.sdcard.raw");
        }

        Assert.Equal(Vpmu.SoftwareOf("godzilla_117h"), Vpmu.SoftwareIn(renamed));
    }

    [Fact]
    public async Task AnImageForAnotherModelIsTurnedDownBeforeAnythingIsMade()
    {
        var image = Path.Combine(_root, "sample_le-1_17_0_spike2.Release.8G.sdcard.raw.zip");
        using (var zip = ZipFile.Open(image, ZipArchiveMode.Create))
        {
            zip.CreateEntry("sample_le-1_17_0_spike2.Release.8G.sdcard.raw");
        }

        var refused = await Assert.ThrowsAsync<VpxInstallException>(() =>
            Vpmu.MakeGameAsync(Path.Combine(_root, "user", "VPinballX.ini"), image, "godzilla_117", Path.Combine(_root, "Tables", "Sample"), _ => Task.FromResult(true), TestContext.Current.CancellationToken));
        Assert.Equal("That image is for the Premium/LE model, version 1.17.0. This table needs the image of the Pro model, version 1.17.0.", refused.Message);
    }

    [Fact]
    public void TheLibraryIsFoundWhereVpmuWasInstalled()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The library has another name on other systems.");
        Table(null);
        var settings = Path.Combine(_root, "user", "VPinballX.ini");
        Assert.Equal(Library, Vpmu.LibraryFor(Program, settings));
        Assert.Null(Vpmu.LibraryFor(Program, null));
        Assert.Null(Vpmu.LibraryFor(null, null));
    }
}
