using Avalonia.Controls;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.Core.Vpx;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class ReadyVpmuWindowTests
{
    private static readonly VpmuRelease Newest = new(new Version(1, 4, 3), new Uri("https://files.example/vpmu"), "vpmu.tar.gz", 1, "00");

    /// <summary>What the installer leaves behind, for a version.</summary>
    private static void Put(string settingsFile, Version version)
    {
        var folder = Path.Combine(Path.GetDirectoryName(settingsFile)!, "plugins", "vpmu");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.cfg"), $"version = \"{version}\"\n");
        File.WriteAllText(settingsFile, "[Plugin.VPMU]\nEnable = 1\n");
    }

    private static Rig Start()
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)), programRevision: 7482) { Latest = Rig.Release(7482, "Visual Pinball X 10.9.0") };
        rig.ControlsFile = Path.Combine(Path.GetDirectoryName(rig.Program)!, "user", "VPinballX.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(rig.ControlsFile)!);
        File.WriteAllText(rig.ControlsFile, "");
        rig.Services.LatestVpmu = _ => Task.FromResult<VpmuRelease?>(Newest);
        rig.Services.InstallVpmu = (release, _, file, _) =>
        {
            Put(file, release.Version);
            return Task.CompletedTask;
        };
        return rig;
    }

    [Fact]
    public Task ATableGetsItsEmulatorAndItsGameFileFromItsPage() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", "Const cGameName = \"smpl_116\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");
        string? picked = null;
        rig.Services.MakeVpmuGame = (_, software, rom, folder) =>
        {
            if (software == "wrong")
            {
                throw new VpxInstallException("That file is the update for a USB stick.");
            }

            Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
            File.WriteAllText(Path.Combine(folder, "pinmame", "roms", rom + ".zip"), software);
            return Task.CompletedTask;
        };
        var main = rig.OpenMain();
        rig.Services.PickGameSoftware = () => Task.FromResult(picked);
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        List<string?> Fixes() => detail.Shown<Button>("fix").Select(button => ((TextBlock)button.Content!).Text).ToList();
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Install VPMU", "Choose the card image…"]), string.Join(" | ", detail.ShownTexts()));
        MachineSettingsWindowTests.Picture(main, "vpmu-missing");
        Assert.DoesNotContain(detail.ShownTexts(), text => text?.Contains("ROM file", StringComparison.Ordinal) == true);
        Assert.Empty(detail.Shown<Button>("findrom"));
        Assert.Empty(detail.Shown<Button>("fixpage"));

        rig.VisualPinballRunning = true;
        Ui.Click(main, detail.Shown<Button>("fix").First());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Visual Pinball is running. Close it first.")));
        rig.VisualPinballRunning = false;

        Ui.Click(main, detail.Shown<Button>("fix").First());
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Choose the card image…"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("VPMU 1.4.3 is installed.", detail.ShownTexts());

        // Closing the file window without a choice changes nothing.
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Ui.Pump(0.2);
        Assert.Single(Fixes());

        picked = "wrong";
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("That file is the update for a USB stick.")), string.Join(" | ", detail.ShownTexts()));

        picked = "right";
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("smpl_116.zip is made and is in the table's folder.", detail.ShownTexts());
        Assert.Empty(Fixes());
    });

    private const string Script = "Const cGameName = \"smpl_116\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n";

    private static byte[] Card => StandInSite.Zip(("sample_pro-1_16_0.Release.8G.sdcard.raw", StandInSite.Bytes("a whole card")));

    /// <summary>Stands in for VPMU's builder: it leaves a game file where the table looks for one, and remembers what it was made from.</summary>
    private static List<string> MakesGameFiles(Rig rig)
    {
        var from = new List<string>();
        rig.Services.MakeVpmuGame = (file, software, rom, folder) =>
        {
            Assert.Equal(rig.ControlsFile, file);
            Assert.True(Vpmu.IsCardImage(software));
            lock (from)
            {
                from.Add(software);
            }

            Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
            File.WriteAllBytes(Path.Combine(folder, "pinmame", "roms", rom + ".zip"), StandInSite.Zip(("game", StandInSite.Bytes("x")), ("conagent", StandInSite.Bytes("y"))));
            return Task.CompletedTask;
        };
        return from;
    }

    [Fact]
    public Task ACardImageUnderTheGameFilesNameBecomesTheGameFileWithOnePress() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", Script);
        var named = Path.Combine(rig.Tables, "third", "pinmame", "roms", "smpl_116.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(named)!);
        File.WriteAllBytes(named, Card);
        var from = MakesGameFiles(rig);
        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        List<string?> Fixes() => detail.Shown<Button>("fix").Select(button => ((TextBlock)button.Content!).Text).ToList();
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Install VPMU", "Make the game file"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains(detail.ShownTexts(), text => text?.StartsWith("smpl_116.zip is the machine's SD card image under the game file's name.", StringComparison.Ordinal) == true);
        MachineSettingsWindowTests.Picture(main, "vpmu-card-image");

        // One press does both: the emulator the game file is made with, then the game file.
        Ui.Click(main, detail.Shown<Button>("fix").Last());
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("smpl_116.zip is made and is in the table's folder.", detail.ShownTexts());
        Assert.Equal([named], from);
        Assert.False(Vpmu.IsCardImage(named));
        Assert.Empty(Fixes());
    });

    [Fact]
    public Task ACardImageInDownloadsIsMadeIntoTheGameFileOfTheTableThatLacksIt() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", Script);
        Put(rig.ControlsFile!, new Version(1, 4, 3));
        var from = MakesGameFiles(rig);
        var main = rig.OpenMain();
        var bar = main.FindControl<Border>("ArrivalsBar")!;
        List<string?> Lines() => bar.IsEffectivelyVisible ? bar.Shown<TextBlock>("arrival").Select(text => text.Text).ToList() : [];
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));
        Assert.Empty(Lines());

        const string name = "sample_pro-1_16_0.Release.8G.sdcard.raw.zip";
        var card = Path.Combine(rig.Downloads, name);
        File.WriteAllBytes(card, Card);
        Assert.True(Ui.PumpUntil(() => Lines().SequenceEqual([$"\"{name}\" is in your Downloads folder. Make smpl_116.zip for Sample Table 0003 from it?"])), string.Join(" | ", Lines()));
        MachineSettingsWindowTests.Picture(main, "vpmu-card-arrived");

        Ui.Click(main, bar.Shown<Button>().First(button => button.Content as string == "Make it"));
        Assert.True(Ui.PumpUntil(() => Lines().SequenceEqual([$"Made smpl_116.zip for Sample Table 0003 from \"{name}\"; it is in \"third\". The download was moved to the trash."])), string.Join(" | ", Lines()));

        // It was made straight from the download, and that is what the table has now.
        Assert.Equal([card], from);
        Assert.Equal(["third/Sample Table 0003 (Eastwick 1973).vpx", "third/pinmame/roms/smpl_116.zip"], rig.Installed());
        Assert.False(File.Exists(card));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task AMakersUpdateIsMadeIntoTheGameFileFromDownloadsAndFromTheTablesFolder() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", Script.Replace("smpl_116", "evildead_261030", StringComparison.Ordinal));
        Put(rig.ControlsFile!, new Version(1, 4, 6));
        var from = new List<string>();
        rig.Services.MakeVpmuGame = (_, software, rom, folder) =>
        {
            from.Add(software);
            Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
            File.WriteAllBytes(Path.Combine(folder, "pinmame", "roms", rom + ".zip"), StandInSite.Zip(("game", StandInSite.Bytes("x"))));
            return Task.CompletedTask;
        };
        var main = rig.OpenMain();
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        var bar = main.FindControl<Border>("ArrivalsBar")!;
        List<string?> Lines() => bar.IsEffectivelyVisible ? bar.Shown<TextBlock>("arrival").Select(text => text.Text).ToList() : [];
        List<string?> Fixes() => detail.Shown<Button>("fix").Select(button => ((TextBlock)button.Content!).Text).ToList();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Choose the update…"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains(detail.ShownTexts(), text => text?.Contains("from the maker's update 2026.10.30.ed", StringComparison.Ordinal) == true);
        Assert.Single(detail.Shown<Button>("fixpage"));
        MachineSettingsWindowTests.Picture(main, "vpmu-update-missing");

        // Another version, and a package of anybody else's, are left alone. The right one is offered.
        File.WriteAllText(Path.Combine(rig.Downloads, "2026.07.15.ed"), "another version");
        File.WriteAllText(Path.Combine(rig.Downloads, "something-1.0.pkg"), "a package");
        var update = Path.Combine(rig.Downloads, "2026.10.30.ed");
        File.WriteAllText(update, "the update");
        Assert.True(Ui.PumpUntil(() => Lines() is [{ } line] && line.StartsWith("\"2026.10.30.ed\" is in your Downloads folder. Make evildead_261030.zip for Sample Table 0003 from it?", StringComparison.Ordinal)), string.Join(" | ", Lines()));

        // The same file put in the table's folder by hand will do as well.
        var roms = Directory.CreateDirectory(Path.Combine(rig.Tables, "third", "pinmame", "roms")).FullName;
        var byHand = Path.Combine(roms, "2026.10.30.ed");
        File.Copy(update, byHand);
        _ = rig.Services.RefreshLibrary();
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Make the game file"]), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => File.Exists(Path.Combine(roms, "evildead_261030.zip")) && Fixes().Count == 0), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal([byHand], from);

        File.Delete(Path.Combine(roms, "evildead_261030.zip"));
        File.Delete(byHand);
        _ = rig.Services.RefreshLibrary();
        Assert.True(Ui.PumpUntil(() => bar.Shown<Button>().Any(button => button.Content as string == "Make it")), string.Join(" | ", Lines()));
        Ui.Click(main, bar.Shown<Button>().First(button => button.Content as string == "Make it"));
        Assert.True(Ui.PumpUntil(() => Lines() is [{ } line] && line.StartsWith("Made evildead_261030.zip", StringComparison.Ordinal)), string.Join(" | ", Lines()));
        Assert.Equal([byHand, update], from);
        Assert.False(File.Exists(update));
        Assert.True(File.Exists(Path.Combine(rig.Downloads, "2026.07.15.ed")));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task ANewMachineHasItsOwnSetupSavedFromTheTablesRow() => Ui.Run(() =>
    {
        using var rig = Start();
        var script = Script.Replace("smpl_116", StandInOwnSetup.Rom, StringComparison.Ordinal);
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", script);
        StandInOwnSetup.WriteGameFile(Path.Combine(rig.Tables, "third", "pinmame", "roms", StandInOwnSetup.Rom + ".zip"));
        Put(rig.ControlsFile!, new Version(1, 4, 3));
        var library = Path.Combine(Path.GetDirectoryName(rig.ControlsFile!)!, "plugins", "vpmu", "libvpmu.so");
        File.WriteAllBytes(library, []);
        rig.Services.FindVpmuLibrary = () => library;
        var ran = new List<string>();
        rig.Services.RunMachine = (with, rom, folder, steps, _) =>
        {
            lock (ran)
            {
                ran.Add(with);
            }

            // The machine saves its setup, as it does when the buttons behind its coin door are pressed.
            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInOwnSetup.Memory(StandInOwnSetup.Copy(0, 0), StandInOwnSetup.Copy(0, 12), StandInOwnSetup.Copy(0), StandInOwnSetup.Copy(2)));
            return Task.FromResult<IReadOnlyList<int>?>([]);
        };
        var main = rig.OpenMain();
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("setup").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("A new machine of this kind opens its own first-time setup and won't start a game until that has been saved.", detail.ShownTexts());

        // Which model's software the table is made for is said at all times.
        Assert.Contains("Needs the Pro game code, version 1.16.0 (the game file dpool_116.zip).", detail.ShownTexts());

        // So does the list of ROMs, where a file name alone would say nothing about what to get.
        Assert.Contains(detail.ShownTexts(), text => text?.Contains("Pro game code, version 1.16.0. Made from the Pro SD card image (\"_pro-\" is in its file name), not from the update for a USB stick.", StringComparison.Ordinal) == true);
        Assert.Contains("VPX Studio makes this file from the maker's SD card image.", detail.ShownTexts());
        MachineSettingsWindowTests.Picture(main, "vpmu-own-setup");

        Ui.Click(main, detail.Shown<Button>("setup").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("This table is set up. The machine starts games now.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal([library], ran);
        Assert.Empty(detail.Shown<Button>("setup"));
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.True(File.Exists(Path.Combine(rig.Tables, "third", "Sample Table 0003 (Eastwick 1973).nix")));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task TheSetupDoneAlongWithAGameFileShowsOnTheTablesPage() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", Script.Replace("smpl_116", StandInOwnSetup.Rom, StringComparison.Ordinal));
        Put(rig.ControlsFile!, new Version(1, 4, 3));
        var library = Path.Combine(Path.GetDirectoryName(rig.ControlsFile!)!, "plugins", "vpmu", "libvpmu.so");
        File.WriteAllBytes(library, []);
        rig.Services.FindVpmuLibrary = () => library;
        rig.Services.MakeVpmuGame = (_, _, rom, folder) =>
        {
            StandInOwnSetup.WriteGameFile(Path.Combine(folder, "pinmame", "roms", rom + ".zip"));
            return Task.CompletedTask;
        };
        var go = new TaskCompletionSource();
        rig.Services.RunMachine = async (_, rom, folder, _, cancel) =>
        {
            await go.Task.WaitAsync(cancel);
            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInOwnSetup.Memory(StandInOwnSetup.Copy(0, 0), StandInOwnSetup.Copy(0, 12), StandInOwnSetup.Copy(0), StandInOwnSetup.Copy(2)));
            return [];
        };
        var main = rig.OpenMain();
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        var bar = main.FindControl<Border>("ArrivalsBar")!;
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        void Make()
        {
            File.WriteAllBytes(Path.Combine(rig.Downloads, "sample_pro-1_16_0.Release.8G.sdcard.raw.zip"), Card);
            Assert.True(Ui.PumpUntil(() => bar.IsEffectivelyVisible && bar.Shown<Button>().Any(button => button.Content as string == "Make it")), string.Join(" | ", bar.ShownTexts()));
            Ui.Click(main, bar.Shown<Button>().First(button => button.Content as string == "Make it"));

            // Nobody pressed the button, and the page shows that the setup is under way in its place.
            Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("cancelsetup").Count == 1), string.Join(" | ", detail.ShownTexts()));
            Assert.Empty(detail.Shown<Button>("setup"));
        }

        Make();
        MachineSettingsWindowTests.Picture(main, "vpmu-own-setup-along");
        Assert.False(rig.Services.TryBeginPlaying());
        Assert.Equal("VPX Studio is setting up the machine of \"Sample Table 0003 (Eastwick 1973)\". Try again when that's done.", rig.Services.WhyBusy("A table is running."));

        // It can be stopped there, and is offered again then.
        Ui.Click(main, detail.Shown<Button>("cancelsetup").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("setup").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("Stopped. Nothing was changed.", detail.ShownTexts());
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
        Assert.Equal("A table is running.", rig.Services.WhyBusy("A table is running."));
        rig.Services.EndPlaying();

        // Left alone, it is seen through, and nothing is left to press.
        Ui.Click(main, detail.Shown<Button>("setup").Single());
        go.SetResult();
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("This table is set up. The machine starts games now.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(detail.Shown<Button>("setup"));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task AGameFileThatVpmuCannotRunIsPointedOutInItsOwnWords() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", Script);
        var file = Path.Combine(rig.Tables, "third", "pinmame", "roms", "smpl_116.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, StandInSite.Zip(("game", StandInSite.Bytes("x")), ("conagent", StandInSite.Bytes("y"))));
        Put(rig.ControlsFile!, new Version(1, 4, 3));

        // The file has the right name and looks like a game file, and only VPMU itself knows that it is not a whole one.
        rig.Services.ReadVpmuVerdicts = () => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["smpl_116"] = "44 ROMs wrong", ["other_100"] = "Missing" });
        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("VPMU has looked into smpl_116.zip and can't run it. It says: \"44 ROMs wrong\". Make the game file again from the machine's SD card image.", detail.ShownTexts());

        // Once VPMU calls it ready, nothing is said.
        rig.Services.ReadVpmuVerdicts = () => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["smpl_116"] = "Ready" });
        _ = rig.Services.RefreshLibrary();
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
    });

    [Fact]
    public Task TheSettingsInstallAndUpdateIt() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.OpenMain();
        var settings = rig.OpenSettings(SettingsTab.VisualPinball);
        string? Text(string name) => settings.FindControl<TextBlock>(name)!.Text;
        var install = settings.FindControl<Button>("VpmuInstall")!;
        var remove = settings.FindControl<Button>("VpmuRemove")!;
        Assert.True(Ui.PumpUntil(() => install.IsEffectivelyVisible));
        Assert.Equal("VPMU is not installed.", Text("VpmuInstalled"));
        Assert.Equal("Install VPMU", install.Content as string);
        Assert.False(remove.IsEffectivelyVisible);
        MachineSettingsWindowTests.Picture(settings, "vpmu-settings");

        Ui.Click(settings, install);
        Assert.True(Ui.PumpUntil(() => Text("VpmuStatus") == "VPMU 1.4.3 is installed."), Text("VpmuStatus"));
        Assert.Equal("Installed: VPMU 1.4.3.", Text("VpmuInstalled"));
        Assert.False(install.IsEffectivelyVisible);
        Assert.True(remove.IsEffectivelyVisible);

        Put(rig.ControlsFile!, new Version(1, 2, 0));
        Ui.Click(settings, settings.FindControl<Button>("VpmuCheck")!);
        Assert.True(Ui.PumpUntil(() => install.IsEffectivelyVisible));
        Assert.Equal("Update to 1.4.3", install.Content as string);
    });
}
