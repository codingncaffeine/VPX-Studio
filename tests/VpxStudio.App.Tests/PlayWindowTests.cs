using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class PlayWindowTests
{
    private static string Count(MainWindow window) => window.FindControl<TextBlock>("ResultCount")!.Text ?? "";

    private static ScrollViewer OpenTable(MainWindow window, int index)
    {
        Ui.Click(window, BrowseWindowTests.Card(window, index));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.IsEffectivelyVisible));
        return detail;
    }

    [Fact]
    public Task TheTablesFromLastTimeAreShownWhileTheFolderIsStillBeingRead() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var third = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        string? Mine() => window.FindControl<ToggleButton>("MineToggle")!.Content as string;
        Assert.True(Ui.PumpUntil(() => Mine() == "My tables (1)"));
        window.Close();

        // Another table arrives while the app is closed, and the drive is slow.
        rig.AddTable("fifth", "Sample Table 0005 (Eastwick 1975).vpx");
        using var slow = new ManualResetEventSlim();
        window = rig.Reopen(services => services.ScanTables = (folder, matcher) =>
        {
            slow.Wait(TimeSpan.FromSeconds(20));
            return LocalLibrary.Scan(folder, matcher);
        });
        Assert.True(Ui.PumpUntil(() => Mine() == "My tables (1)"), Mine());
        Assert.True(Ui.PumpUntil(() => !window.FindControl<TextBlock>("LoadingText")!.IsVisible));
        Assert.False(slow.IsSet);

        // The table can be played before the folder has been read.
        var detail = OpenTable(window, 2);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.Equal([(rig.Program, third)], rig.Played);
        Assert.False(slow.IsSet);

        // Then the new one is found, and the game goes on.
        slow.Set();
        Assert.True(Ui.PumpUntil(() => Mine() == "My tables (2)"), Mine());
        Assert.False(detail.Shown<Button>("launch").Single().IsEffectivelyEnabled);
        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
    });

    [Fact]
    public Task MyTablesShowsOnlyWhatIsInstalledAndTheLaunchButtonPlaysIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var table = rig.AddTable("third one", "Sample Table 0003 (Eastwick 1973) v2.vpx");
        rig.AddTable("something else", "Zebra Parade.vpx");
        var window = rig.OpenMain();
        var toggle = window.FindControl<ToggleButton>("MineToggle")!;
        Assert.True(Ui.PumpUntil(() => toggle.Content as string == "My tables (1)"), toggle.Content as string);

        // The installed game is marked in the full grid, and it is the only one left when the switch is on.
        Assert.Equal("30 tables", Count(window));
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count(card => card.Shown<Border>("badge").Count == 1) == 1));
        Ui.Click(window, toggle);
        Assert.True(Ui.PumpUntil(() => Count(window) == "1 table"), Count(window));
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));

        var detail = OpenTable(window, 0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        var texts = detail.ShownTexts();
        Assert.Contains("ON THIS COMPUTER", texts);
        Assert.Contains("Sample Table 0003 (Eastwick 1973) v2", texts);
        Assert.Contains("In \"third one\", no backglass file yet", texts);

        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Playing. Close Visual Pinball to come back here.")), string.Join(" | ", detail.ShownTexts()));
        // The program is started on a worker, a moment after the row says so.
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.Equal([(rig.Program, table)], rig.Played);
        Assert.False(detail.Shown<Button>("launch").Single().IsEffectivelyEnabled);

        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
        Assert.DoesNotContain("Playing. Close Visual Pinball to come back here.", detail.ShownTexts());

        // Turning the switch off brings everything back.
        BrowseWindowTests.Back(window);
        Ui.Click(window, toggle);
        Assert.True(Ui.PumpUntil(() => Count(window) == "30 tables"), Count(window));
    });

    [Fact]
    public Task WithoutTheProgramTheRowSaysSoAndLeadsToTheVisualPinballTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)), withProgram: false);
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        var detail = OpenTable(window, 2);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));

        Ui.Click(window, detail.Shown<Button>("launch").Single());

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Choose your Visual Pinball program first.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(rig.Played);
        Ui.Click(window, detail.Shown<Button>("link").Single(button => button.Content as string == "Choose your Visual Pinball program"));
        Assert.Equal([SettingsTab.VisualPinball], rig.OpenedSettings);
    });

    [Fact]
    public Task AProgramThatClosesRightAwayIsReported() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        rig.Playing.SetResult(134);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        var detail = OpenTable(window, 2);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));

        Ui.Click(window, detail.Shown<Button>("launch").Single());

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Visual Pinball closed right away (exit code 134).")), string.Join(" | ", detail.ShownTexts()));
        Assert.True(OpenTable(window, 2).Shown<Button>("launch").Single().IsEffectivelyEnabled);
    });

    [Fact]
    public Task ATableCanBePlayedAsSoonAsItIsDownloaded() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("table.zip", StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", StandInSite.Bytes("table"))))];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        var detail = OpenTable(window, 2);
        Assert.Empty(detail.Shown<Button>("launch"));

        Ui.Click(window, detail.Shown<Button>("accent").First(button => button.Content as string == "Download"));

        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal("My tables (1)", window.FindControl<ToggleButton>("MineToggle")!.Content as string);
        Assert.Single(BrowseWindowTests.Card(window, 2).Shown<Border>("badge"));
        OpenTable(window, 2);

        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.Equal(Path.Combine(rig.Tables, "Sample Table 0003 (Eastwick 1973)", "Sample Table 0003 (Eastwick 1973).vpx"), rig.Played[0].Table);

        // The play is let finish, so that its record is written before the test's folder is cleared away.
        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
    });

    [Fact]
    public Task ADownloadedTableWhoseFileCarriesAnotherGamesNameStillBelongsToTheGameItWasDownloadedFor() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("retheme.zip", StandInSite.Zip(("Sample Table 0009 (Eastwick 1979) 1.02.vpx", StandInSite.Bytes("table"))))];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 8));
        var detail = OpenTable(window, 2);

        Ui.Click(window, detail.Shown<Button>("accent").First(button => button.Content as string == "Download"));

        // The play button is on the page the table was downloaded from, and the badge on that game's card.
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("Sample Table 0009 (Eastwick 1979) 1.02", detail.ShownTexts());
        Assert.Single(BrowseWindowTests.Card(window, 2).Shown<Border>("badge"));
        Assert.Empty(BrowseWindowTests.Card(window, 8).Shown<Border>("badge"));
        Assert.Equal("My tables (1)", window.FindControl<ToggleButton>("MineToggle")!.Content as string);
    });

    [Fact]
    public Task TheVisualPinballTabShowsTheProgramAndSaysWhenATypedOneCannotBeRun() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var window = rig.OpenSettings(SettingsTab.VisualPinball);
        var box = window.FindControl<TextBox>("ProgramBox")!;
        var note = window.FindControl<TextBlock>("ProgramNote")!;

        Assert.Equal(rig.Program, box.Text);
        Assert.True(Ui.PumpUntil(() => note.Text == "Tables are played with this program."), note.Text);

        box.Focus();
        box.SelectAll();
        Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(window, Path.Combine(rig.Tables, "missing"));
        Assert.True(Ui.PumpUntil(() => note.Text == "This is not a program that can be run."), note.Text);
        Assert.Contains("error", note.Classes);
        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.VisualPinballPath) == Path.Combine(rig.Tables, "missing")));
    });
}

public sealed class GridStabilityTests
{
    [Fact]
    public Task ReadingTheTablesFolderAgainLeavesTheGridAndItsScrollPositionAlone() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(200)));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0));
        var viewModel = (ViewModels.MainViewModel)window.DataContext!;
        var scroll = window.FindControl<ScrollViewer>("GridScroll")!;
        Ui.Pump(0.3);
        var rows = viewModel.Rows;
        scroll.Offset = new Avalonia.Vector(0, 3000);
        Ui.Pump(0.1);

        // A table turns up in the folder, as after a download.
        rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979).vpx");
        Ui.Wait(viewModel.RefreshLibraryAsync());
        Ui.Pump(0.1);

        Assert.Same(rows, viewModel.Rows);
        Assert.Equal(3000, scroll.Offset.Y);
        Assert.Equal("My tables (1)", window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("MineToggle")!.Content as string);
    });
}

public sealed class RomHintWindowTests
{
    private static ScrollViewer OpenThird(Rig rig, MainWindow window)
    {
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        return detail;
    }

    /// <summary>The titles of the ROM rows, top to bottom.</summary>
    private static List<string?> RomTitles(ScrollViewer detail) =>
        detail.ShownTexts().Where(text => text is "sample_3.zip" or "sample_3_new.zip").ToList();

    [Fact]
    public Task TheRomATableAsksForIsNamedMarkedInTheListAndPutFirst() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, twoRoms: true, romsNeedLogin: true)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("Sample_3"));
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.LogIn(KnownSites.PinballNirvana);
        var window = rig.OpenMain();
        var detail = OpenThird(rig, window);

        Assert.Contains("Asks for the ROM file sample_3.zip, which is not in its folder.", detail.ShownTexts());
        Assert.Contains("error", detail.Shown<TextBlock>("status").Single(text => text.Text!.StartsWith("Asks for", StringComparison.Ordinal)).Classes);

        // The list has the newer ROM first; the one this table asks for is moved above it and says so.
        Assert.Equal(["sample_3.zip", "sample_3_new.zip"], RomTitles(detail));
        var note = detail.Shown<TextBlock>("note").Single();
        Assert.Equal("Your table asks for this ROM.", note.Text);
        Assert.Contains("wanted", note.Classes);

        // Its Download button is the first of the two ROM buttons: the last two buttons are the ROMs'.
        var downloads = detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").ToList();
        Ui.Click(window, downloads[^2]);

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Asks for the ROM file sample_3.zip, which is in its folder.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal("Your table asks for this ROM, and you have it.", detail.Shown<TextBlock>("note").Single().Text);
        Assert.Equal(["third/Sample Table 0003 (Eastwick 1973).vpx", "third/pinmame/roms/sample_3.zip"], rig.Installed());
    });

    [Fact]
    public Task TheRomIsOneButtonBesideTheTablesOthersAndThenSaysItIsThere() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withBackglass: true, romsNeedLogin: true)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3"));
        rig.AddTable("third again", "Sample Table 0003 (Eastwick 1973) v2.vpx", TableFile.ScriptFor("sample_3"));
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.LogIn(KnownSites.PinballNirvana);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("getrom").Count == 2));
        Assert.Empty(detail.Shown<Border>("rom"));

        // In the list the ROMs come right after the tables.
        var sections = detail.Shown<TextBlock>("section").Select(heading => heading.Text).ToList();
        Assert.Equal(sections.IndexOf("TABLES") + 1, sections.IndexOf("ROMS"));
        Assert.Equal(sections.IndexOf("ROMS") + 1, sections.IndexOf("BACKGLASSES"));

        // One download is enough for both tables, each of which reads the ROM from its own folder.
        Ui.Click(window, detail.Shown<Button>("getrom")[1]);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Border>("rom").Count == 2), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(detail.Shown<Button>("getrom"));
        Assert.Contains("✓ ROM installed", detail.ShownTexts());
        Assert.Contains("third/pinmame/roms/sample_3.zip", rig.Installed());
        Assert.Contains("third again/pinmame/roms/sample_3.zip", rig.Installed());

        // It can still be had again from the list.
        Assert.Contains("Your table asks for this ROM, and you have it.", detail.ShownTexts());
    });

    [Fact]
    public Task ARomWithoutItsSoundFilesIsReplacedWithACompleteOneFromAnotherSite() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, romsNeedLogin: true)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3"));
        var rom = Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms", "sample_3.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        var (split, complete) = (StandInSite.Zip(("no sound", []), ("u6.rom", [1])), StandInSite.Zip(("sound.u1", [2]), ("u6.rom", [1])));
        File.WriteAllBytes(rom, split);
        var library = Path.Combine(Path.GetDirectoryName(rig.Program)!, "plugins", "pinmame", OperatingSystem.IsWindows() ? "pinmame64.dll" : OperatingSystem.IsMacOS() ? "libpinmame.dylib" : "libpinmame.so");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        File.WriteAllBytes(library, []);
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", split)];
        rig.LogIn(KnownSites.PinballNirvana);

        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains(detail.ShownTexts(), text => text!.StartsWith("sample_3.zip is missing sound files", StringComparison.Ordinal));

        // Another copy that is no better is not called installed.
        Ui.Click(window, detail.Shown<Button>("fix")[0]);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Any(text => text!.StartsWith("The copy from Pinball Nirvana is missing sound files", StringComparison.Ordinal))), string.Join(" | ", detail.ShownTexts()));

        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", complete)];
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 1));
        Ui.Click(window, detail.Shown<Button>("fix")[0]);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Ready to play")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(complete, File.ReadAllBytes(rom));
        Assert.Empty(detail.Shown<Button>("fix"));
    });

    [Fact]
    public Task AMisreadChipIsCorrectedWithAButtonAndAfterADownload() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, romsNeedLogin: true)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3"));
        var rom = Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms", "sample_3.zip");
        var old = StandInSite.Zip(("misread.u5", StandInSite.MisreadBytes));
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllBytes(rom, old);
        var library = Path.Combine(Path.GetDirectoryName(rig.Program)!, "plugins", "pinmame", OperatingSystem.IsWindows() ? "pinmame64.dll" : OperatingSystem.IsMacOS() ? "libpinmame.dylib" : "libpinmame.so");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        File.WriteAllBytes(library, []);
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", old)];
        rig.LogIn(KnownSites.PinballNirvana);

        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains(detail.ShownTexts(), text => text!.StartsWith("sample_3.zip has an old copy of a chip", StringComparison.Ordinal));
        Ui.Click(window, detail.Shown<Button>("fix")[0]);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Ready to play")), string.Join(" | ", detail.ShownTexts()));

        // Without the ROM, the same old copy comes from the site, and is corrected without being asked.
        File.Delete(rom);
        _ = rig.Services.RefreshLibrary();
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("getrom").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, detail.Shown<Button>("getrom")[0]);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Any(text => text!.EndsWith("so VPX Studio added a corrected one.", StringComparison.Ordinal))), string.Join(" | ", detail.ShownTexts()));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Ready to play")), string.Join(" | ", detail.ShownTexts()));
    });

    [Fact]
    public Task ASplitRomGetsTheRomWithTheRestOfItsFilesBesideIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, romsNeedLogin: true)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3"));
        var plugin = Path.Combine(Path.GetDirectoryName(rig.Program)!, "plugins", "pinmame");
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(rig.Program))!);
        File.WriteAllBytes(Path.Combine(plugin, OperatingSystem.IsWindows() ? "pinmame64.dll" : OperatingSystem.IsMacOS() ? "libpinmame.dylib" : "libpinmame.so"), []);
        File.WriteAllText(RomCatalog.PathFor(rig.Program), """
            { "drivers": [
              { "id": "sample_3", "description": "Sample Table 0003 (2.0)", "manufacturer": "Eastwick", "root_driver": "sample_main", "clone_of": "sample_main" },
              { "id": "sample_main", "description": "Sample Table 0003 (1.0)", "manufacturer": "Eastwick", "root_driver": "sample_main" }
            ] }
            """);
        rig.Services.RomPages = RomPages.Read(new StringReader("sample_main 44 -"));
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", StandInSite.Zip(("no sound", []), ("u6.rom", [1])))];
        rig.Sites[SiteId.PinballNirvana].Files[44] = [("sample_main.zip", StandInSite.Zip(("sound.u1", [2]), ("u6.rom", [3])))];
        rig.LogIn(KnownSites.PinballNirvana);

        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("getrom").Count == 1));
        Ui.Click(window, detail.Shown<Button>("getrom")[0]);

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Any(text => text!.EndsWith("The rest of its files are in sample_main.zip, which VPX Studio put beside it.", StringComparison.Ordinal))), string.Join(" | ", detail.ShownTexts()));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Ready to play")), string.Join(" | ", detail.ShownTexts()));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms", "sample_main.zip")));
    });

    [Fact]
    public Task ARomThatCannotBeDownloadedHereIsLookedForInTheBrowserAndATableWithoutOneSaysNothing() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3_x9"));
        rig.AddTable("fifth", "Sample Table 0005 (Eastwick 1975).vpx", "Option Explicit");
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (2)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("findrom").Count == 1));
        Assert.Empty(detail.Shown<Button>("getrom"));
        Ui.Click(window, detail.Shown<Button>("findrom")[0]);
        Assert.Contains("sample_3_x9", Assert.Single(rig.LinksOnceOpened()).AbsoluteUri);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Ui.Pump(0.2);
        Ui.Click(window, BrowseWindowTests.Card(window, 4));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Empty(detail.Shown<Button>("findrom"));
        Assert.Empty(detail.Shown<Border>("have"));
    });

    [Fact]
    public Task ARomThatIsNotInTheListIsSaidToBeMissingFromIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("sample_3_x9"));
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms")).FullName, "sample_3.zip"), []);
        var window = rig.OpenMain();
        var detail = OpenThird(rig, window);

        Assert.Contains("Asks for the ROM file sample_3_x9.zip, which is not in its folder. The folder has sample_3.zip.", detail.ShownTexts());

        // The ROM the table asks for is named in the list all the same, first, and without a button: there is no download for it.
        var titles = detail.ShownTexts().Where(text => text is "sample_3.zip" or "sample_3_x9.zip").ToList();
        Assert.Equal(["sample_3_x9.zip", "sample_3.zip"], titles);
        Assert.Contains("The table list has no download for this ROM.", detail.ShownTexts());
        Assert.Equal(["Your table asks for this ROM.", "This ROM is in your table's folder."], detail.Shown<TextBlock>("note").Select(note => note.Text));
    });

    [Fact]
    public Task ATableSaysWhichRomItAsksForAsSoonAsItIsDownloaded() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] =
        [
            ("table.zip", StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", TableFile.Bytes(TableFile.ScriptFor("sample_3"))))),
        ];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("accent").Any(button => button.Content as string == "Download")));

        Ui.Click(window, detail.Shown<Button>("accent").First(button => button.Content as string == "Download"));

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Sample Table 0003 (Eastwick 1973)\". It asks for the ROM file sample_3.zip.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("Asks for the ROM file sample_3.zip, which is not in its folder.", detail.ShownTexts());
        Assert.Equal(["You have this one.", "Your table asks for this ROM."], detail.Shown<TextBlock>("note").Select(note => note.Text));
    });
}

public sealed class RemoveTableWindowTests
{
    private static ScrollViewer OpenThird(MainWindow window)
    {
        Assert.True(Ui.PumpUntil(() => (window.FindControl<ToggleButton>("MineToggle")!.Content as string)?.StartsWith("My tables (", StringComparison.Ordinal) == true));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count >= 1));
        return detail;
    }

    private static Button? Button(ScrollViewer detail, string text) =>
        detail.Shown<Button>().FirstOrDefault(button => button.Content as string == text);

    [Fact]
    public Task RemovingATableAsksFirstSaysWhatGoesAndPutsItInTheTrash() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var table = rig.AddTable("third one", "Sample Table 0003 (Eastwick 1973).vpx");
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms")).FullName, "sample_3.zip"), new byte[2048]);
        rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Assert.Contains(
            "Remove this table? The whole folder \"third one\" goes to the trash (2 files, 2 KB): the table, the ROMs in it, and your settings and scores for it.",
            detail.ShownTexts());
        Assert.Null(Button(detail, "Remove"));

        // Keeping it changes nothing.
        Ui.Click(window, Button(detail, "Keep it")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is null && Button(detail, "Remove") is not null));
        Assert.Equal(3, rig.Installed().Count());
        Assert.Empty(rig.Trashed());

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Ui.Click(window, Button(detail, "Remove it")!);

        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 0), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["ninth/Sample Table 0009 (Eastwick 1979).vpx"], rig.Installed());
        Assert.Equal(["third one/Sample Table 0003 (Eastwick 1973).vpx", "third one/pinmame/roms/sample_3.zip"], rig.Trashed());
        Assert.Equal("My tables (1)", window.FindControl<ToggleButton>("MineToggle")!.Content as string);
        Assert.Empty(BrowseWindowTests.Card(window, 2).Shown<Border>("badge"));
        Assert.DoesNotContain("ON THIS COMPUTER", detail.ShownTexts());
    });

    [Fact]
    public Task OneOfTwoTablesInAFolderGoesAloneAndTheRowSaysSo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973) v1.vpx");
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973) v2.vpx");
        File.WriteAllText(Path.Combine(rig.Tables, "third", "Sample Table 0003 (Eastwick 1973) v1.directb2s"), "backglass");
        var window = rig.OpenMain();
        var detail = OpenThird(window);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 2));

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Assert.Contains(
            "Remove this table? Its file and the files named after it go to the trash (2 files, 1 KB). The folder holds other tables, so its ROMs and everything else stay.",
            detail.ShownTexts());
        Ui.Click(window, Button(detail, "Remove it")!);

        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["third/Sample Table 0003 (Eastwick 1973) v2.vpx"], rig.Installed());
        Assert.Equal("My tables (1)", window.FindControl<ToggleButton>("MineToggle")!.Content as string);
    });

    [Fact]
    public Task WhenTheTrashRefusesNothingIsDeletedUnlessTheUserSaysForGood() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30))) { TrashRefuses = true };
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Ui.Click(window, Button(detail, "Remove it")!);

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("\"third\" could not be moved to the trash. Nothing else was removed.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Single(rig.Installed());

        Ui.Click(window, Button(detail, "Delete it for good instead")!);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 0), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(rig.Installed());
        Assert.Empty(rig.Trashed());
    });

    [Fact]
    public Task WithoutATrashThePromptSaysTheTableIsDeletedForGood() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Services.TrashAvailable = false;
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Assert.Contains(detail.ShownTexts(), text => text?.Contains("goes for good: this system has no trash VPX Studio can use", StringComparison.Ordinal) == true);

        Ui.Click(window, Button(detail, "Remove it")!);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 0));
        Assert.Empty(rig.Installed());
    });

    [Fact]
    public Task ATableThatIsBeingPlayedIsNotRemoved() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));

        Ui.Click(window, Button(detail, "Remove")!);
        Assert.True(Ui.PumpUntil(() => Button(detail, "Remove it") is not null));
        Ui.Click(window, Button(detail, "Remove it")!);

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Visual Pinball is running. Close it before removing a table.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("third/Sample Table 0003 (Eastwick 1973).vpx", rig.Installed());
        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
    });
}

public sealed class PlayHistoryWindowTests
{
    private static ScrollViewer OpenThird(MainWindow window)
    {
        Assert.True(Ui.PumpUntil(() => (window.FindControl<ToggleButton>("MineToggle")!.Content as string)?.StartsWith("My tables (", StringComparison.Ordinal) == true));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count >= 1));
        return detail;
    }

    private static string? Played(Avalonia.Visual root) => root.Shown<TextBlock>("played").Select(text => text.Text).FirstOrDefault(text => !string.IsNullOrEmpty(text));

    [Fact]
    public Task ATablesRowAndCardSayWhenItWasLastPlayedForHowLongAndHowOften() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        File.WriteAllText(Path.ChangeExtension(table, ".info"), """{ "VPX": { "LastRun": "2026-12-22T18:30:00Z", "RunCount": 4, "RunTime": 3900 } }""");
        rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);

        Assert.Equal("Last played 2 days ago · 1 h 5 min in total · 4 plays", Played(detail));
        Assert.Equal("Played 2 days ago · 1 h 5 min", Played(BrowseWindowTests.Card(window, 2)));
        Assert.Equal("Not played yet", Played(BrowseWindowTests.Card(window, 8)));
        Assert.Null(Played(BrowseWindowTests.Card(window, 0)));
    });

    [Fact]
    public Task PlayingATableFromTheAppIsCountedAndShownStraightAway() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var window = rig.OpenMain();
        var detail = OpenThird(window);
        Assert.Equal("Not played yet.", Played(detail));
        Assert.False(File.Exists(Path.ChangeExtension(table, ".info")));

        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));

        // The table gets its information file before it starts, so that Visual Pinball can count the play too.
        var info = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(table, ".info")))!;
        Assert.Equal("Sample Table 0003", (string?)info["Info"]!["Title"]);
        Assert.Equal("g3", (string?)info["Info"]!["VPSId"]);

        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => Played(detail) == "Last played just now · under a minute in total · 1 play"), Played(detail));
        Assert.Equal("Played just now · under a minute", Played(BrowseWindowTests.Card(window, 2)));
        info = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(table, ".info")))!;
        Assert.Equal(1, (int?)info["User"]!["StartCount"]);
    });

    [Fact]
    public Task ADownloadedTableGetsItsInformationFile() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("table.zip", StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", StandInSite.Bytes("table"))))];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("accent").Any(button => button.Content as string == "Download")));

        Ui.Click(window, detail.Shown<Button>("accent").First(button => button.Content as string == "Download"));

        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(
            ["Sample Table 0003 (Eastwick 1973)/Sample Table 0003 (Eastwick 1973).info", "Sample Table 0003 (Eastwick 1973)/Sample Table 0003 (Eastwick 1973).vpx"],
            rig.Installed());
        Assert.Equal("Not played yet.", Played(detail));
    });

    [Theory]
    [InlineData(30, "just now")]
    [InlineData(26 * 3600, "yesterday")]
    [InlineData(3 * 86400, "3 days ago")]
    public void TimeSinceAPlayIsPutInEverydayWords(int secondsAgo, string words)
    {
        var now = new DateTimeOffset(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);

        Assert.Equal(words, ViewModels.PlayedText.When(now.AddSeconds(-secondsAgo), now));
        Assert.StartsWith("today at ", ViewModels.PlayedText.When(now.AddHours(-3), now));
        Assert.StartsWith("on ", ViewModels.PlayedText.When(now.AddDays(-30), now));
        Assert.Equal("under a minute", ViewModels.PlayedText.Duration(TimeSpan.FromSeconds(20)));
        Assert.Equal("45 min", ViewModels.PlayedText.Duration(TimeSpan.FromMinutes(45.9)));
        Assert.Equal("2 h", ViewModels.PlayedText.Duration(TimeSpan.FromHours(2)));
        Assert.Equal("26 h 30 min", ViewModels.PlayedText.Duration(TimeSpan.FromMinutes(1590)));
    }
}

public sealed class EmulatorRomListWindowTests
{
    private static ScrollViewer Open(MainWindow window, int card)
    {
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > card));
        Ui.Pump(0.3);
        Ui.Click(window, BrowseWindowTests.Card(window, card));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.IsEffectivelyVisible && detail.ShownTexts().Contains("TABLES")));
        return detail;
    }

    private static List<string?> RomFiles(ScrollViewer detail) =>
        detail.ShownTexts().Where(text => text?.EndsWith(".zip", StringComparison.Ordinal) == true && !text.Contains(' ')).ToList();

    [Fact]
    public Task AGameTheListHasNoRomForIsGivenTheEmulatorsNamesForItsRoms() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.AddEmulatorList(
            ("smpl3_150", "Sample Table 0003 (1.50)", "Eastwick", null),
            ("smpl3_140", "Sample Table 0003 (1.40)", "Eastwick", "smpl3_150"),
            ("smpl3_150c", "Sample Table 0003 (1.50) (Colored MOD)", "Eastwick", "smpl3_150"),
            ("other_100", "Sample Table 0003 (1.00)", "Somebody Else", null),
            ("smpl4_100", "Sample Table 0004 (1.00)", "Northwind", null));
        var window = rig.OpenMain();
        var detail = Open(window, 2);

        // The ROM the others are variants of comes first, then the newest names; another maker's machine of the same name is left out.
        Assert.Contains("ROMS", detail.ShownTexts());
        Assert.Equal(["smpl3_150.zip", "smpl3_150c.zip", "smpl3_140.zip"], RomFiles(detail));
        Assert.Contains("Sample Table 0003 (1.50) (Colored MOD)", detail.ShownTexts());
        Assert.Equal(3, detail.ShownTexts().Count(text => text == "The table list has no download for this ROM."));
        Assert.Empty(detail.Shown<TextBlock>("sectionnote"));

        // A game neither list knows says so in words, and what happens once a table is downloaded.
        Ui.Click(window, BrowseWindowTests.Card(window, 4));
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == "Sample Table 0005"));
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("sectionnote").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("ROMS", detail.ShownTexts());
        Assert.Equal(
            "Not known yet. The table list names no ROM for this game. Once you download a table, VPX Studio reads the ROM file it asks for from the table itself and shows it here.",
            detail.Shown<TextBlock>("sectionnote").Single().Text);
        Assert.Empty(RomFiles(detail));
    });

    [Fact]
    public Task WhenThereAreManyVersionsOnlySomeAreListedAndTheOneATableAsksForIsAlwaysAmongThem() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.AddEmulatorList(Enumerable.Range(0, 14)
            .Select(i => ($"smpl3_{100 + i}", $"Sample Table 0003 (1.{i:00})", "Eastwick", i == 13 ? null : (string?)"smpl3_113"))
            .ToArray());
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("smpl3_101"));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        var detail = Open(window, 2);

        var files = RomFiles(detail);
        Assert.Equal(8, files.Count);
        Assert.Equal("smpl3_101.zip", files[0]);
        Assert.Equal("smpl3_113.zip", files[1]);
        Assert.Equal("Your table asks for this ROM.", detail.Shown<TextBlock>("note").Single().Text);
        Assert.Equal("The emulator knows 6 more versions of this ROM.", detail.Shown<TextBlock>("sectionnote").Single().Text);
        Assert.Contains("Asks for the ROM file smpl3_101.zip, which is not in its folder.", detail.ShownTexts());
    });

    [Fact]
    public Task ATableThatAsksForANameTheEmulatorDoesNotKnowIsToldWhatTheRomsAreReallyCalled() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddEmulatorList(
            ("smpl_320", "Sample Table 0003 (3.20)", "Eastwick", null),
            ("smpl_130", "Sample Table 0003 (1.30)", "Eastwick", "smpl_320"));
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", TableFile.ScriptFor("Smpl"));
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms")).FullName, "smpl_320.zip"), []);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        var detail = Open(window, 2);

        Assert.Contains(
            "Asks for the ROM file smpl.zip, which is not in its folder. The folder has smpl_320.zip. The emulator knows no ROM by that name; this machine's are called smpl_320.zip, smpl_130.zip.",
            detail.ShownTexts());
    });

    [Fact]
    public Task ATableThatRunsOnAnotherEmulatorSaysSo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.AddEmulatorList(("smpl4_100", "Sample Table 0004 (1.00)", "Northwind", null));
        var table = rig.AddTable(
            "third",
            "Sample Table 0003 (Eastwick 1973).vpx",
            "Const cGameName = \"newer_117\"\r\nSet Controller = CreateObject(\"Other.Controller\") : Controller.GameName = cGameName\r\n");
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "roms")).FullName, "newer_117.zip"), []);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        var detail = Open(window, 2);

        Assert.Contains(
            "Asks for the ROM file newer_117.zip, which is in its folder. It runs on the Other emulator, not the one built into Visual Pinball.",
            detail.ShownTexts());
        Assert.Equal(["newer_117.zip"], RomFiles(detail));
        Assert.Equal("Your table asks for this ROM, and you have it.", detail.Shown<TextBlock>("note").Single().Text);
    });

    [Fact]
    public Task WhatTheTableListSaysAboutRomsIsShownOnEachTable() => Ui.Run(() =>
    {
        var catalog = VpxStudio.Core.Catalog.GameCatalog.LoadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            [
              { "id": "a", "name": "Scripted Sample", "manufacturer": "Eastwick", "year": 2019, "updatedAt": 1, "tableFiles": [
                  { "id": "a1", "version": "1.0", "tableFormat": "VPX", "updatedAt": 3, "features": ["no ROM", "VR"], "urls": [ { "url": "https://tables.example/a1" } ] },
                  { "id": "a2", "version": "0.9", "tableFormat": "VPX", "updatedAt": 2, "features": ["no ROM"], "urls": [ { "url": "https://tables.example/a2" } ] } ] },
              { "id": "b", "name": "Second Sample", "manufacturer": "Eastwick", "year": 2020, "updatedAt": 1, "tableFiles": [
                  { "id": "b1", "version": "2.0", "tableFormat": "VPX", "updatedAt": 3, "features": ["incl. ROM"], "urls": [ { "url": "https://tables.example/b1" } ] },
                  { "id": "b2", "version": "1.0", "tableFormat": "VPX", "updatedAt": 2, "urls": [ { "url": "https://tables.example/b2" } ] } ] }
            ]
            """))).GetAwaiter().GetResult();
        using var rig = new Rig(_ => Task.FromResult(catalog));
        var window = rig.OpenMain();
        var detail = Open(window, 0);

        Assert.Equal(["Needs no ROM, the table list says.", "Needs no ROM, the table list says."], detail.Shown<TextBlock>("note").Select(note => note.Text));
        Assert.Equal("The table list says the tables of this game need no ROM.", detail.Shown<TextBlock>("sectionnote").Single().Text);

        Ui.Click(window, BrowseWindowTests.Card(window, 1));
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == "Second Sample"));
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("note").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal("Its ROM comes with the download, the table list says.", detail.Shown<TextBlock>("note").Single().Text);
        Assert.StartsWith("Not known yet.", detail.Shown<TextBlock>("sectionnote").Single().Text);
    });

    [Fact]
    public Task ATableThatRunsItselfSaysItNeedsNoRomAndOneThatChoosesItsRomSaysSo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", "Const cGameName = \"sample\"\r\nFlexDMD.GameName = cGameName\r\n");
        var chooser = rig.AddTable(
            "fifth",
            "Sample Table 0005 (Eastwick 1975).vpx",
            "LoadVPM \"1\", \"de.vbs\", 3\r\ncGameName = Array(RomSet1, RomSet2)(Choice)\r\nConst RomSet1 = \"smpl5_303\"\r\n");
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(chooser)!, "pinmame", "roms")).FullName, "smpl5_303.zip"), []);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (2)"));

        var detail = Open(window, 2);
        Assert.Contains("Needs no ROM. Its script runs the game itself, without an emulator.", detail.ShownTexts());
        Assert.DoesNotContain("ROMS", detail.ShownTexts());

        Ui.Click(window, BrowseWindowTests.Card(window, 4));
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == "Sample Table 0005"));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains(
            "Uses a ROM, but its script picks the name from the table's own options, so it cannot be read here. Its folder has smpl5_303.zip.")),
            string.Join(" | ", detail.ShownTexts()));
    });

    [Fact]
    public Task ADownloadedTableThatNeedsNoRomSaysSoStraightAway() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withRoms: false)));
        rig.Sites[SiteId.VpUniverse].Files[3] =
        [
            ("table.zip", StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", TableFile.Bytes("Const cGameName = \"sample\"\r\nFlexDMD.GameName = cGameName\r\n")))),
        ];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        var detail = Open(window, 2);

        Ui.Click(window, detail.Shown<Button>("accent").First(button => button.Content as string == "Download"));

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Sample Table 0003 (Eastwick 1973)\". It needs no ROM.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("Needs no ROM. Its script runs the game itself, without an emulator.", detail.ShownTexts());
    });
}

public sealed class BackglassWindowTests
{
    [Fact]
    public Task ABackglassIsDownloadedAndNamedAfterTheTableItBelongsTo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withBackglass: true)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973) v2.vpx");
        rig.Sites[SiteId.VpUniverse].Files[2003] = [("Sample BG.zip", StandInSite.Zip(("Sample Backglass by someone.directb2s", StandInSite.Bytes("backglass"))))];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Contains("In \"third\", no backglass file yet", detail.ShownTexts());

        // The buttons run tables, ROMs, backglasses: the third Download is the backglass's.
        var downloads = detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").ToList();
        Assert.Equal(3, downloads.Count);
        Ui.Click(window, downloads[2]);

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"third\". The table's backglass is now \"Sample Table 0003 (Eastwick 1973) v2.directb2s\".")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["third/Sample Table 0003 (Eastwick 1973) v2.directb2s", "third/Sample Table 0003 (Eastwick 1973) v2.vpx"], rig.Installed());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("In \"third\", with a backglass file")), string.Join(" | ", detail.ShownTexts()));
    });

    [Theory]
    [InlineData(BackglassDisplay.InPlayfield)]
    [InlineData(BackglassDisplay.OwnWindow)]
    [InlineData(BackglassDisplay.Off)]
    public Task ATableWhoseBackglassWouldNotShowSaysSoAndWhereToTurnItOn(BackglassDisplay display) => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30))) { BackglassDisplay = display };
        var table = rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        File.WriteAllText(Path.ChangeExtension(table, ".directb2s"), "backglass");
        rig.AddTable("fifth", "Sample Table 0005 (Eastwick 1975).vpx");
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (2)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Contains("In \"third\", with a backglass file", detail.ShownTexts());

        if (display == BackglassDisplay.Off)
        {
            var line = detail.Shown<TextBlock>("backglasshint").Single();
            Assert.Equal(
                "The backglass will not show yet: Visual Pinball's backglass display is turned off. To turn it on, open the in-game menu while playing (F12), then Display Settings, then Backglass Display.",
                line.Text);
            Assert.Contains("error", line.Classes);
        }
        else
        {
            // When the display is on there is nothing to do, and nothing is said.
            Assert.Empty(detail.Shown<TextBlock>("backglasshint"));
        }

        // A table without a backglass has nothing to say about showing one.
        Ui.Click(window, BrowseWindowTests.Card(window, 4));
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == "Sample Table 0005"));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("In \"fifth\", no backglass file yet")));
        Assert.Empty(detail.Shown<TextBlock>("backglasshint"));
    });
}
