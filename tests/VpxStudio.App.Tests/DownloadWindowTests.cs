using Avalonia.Controls;
using VpxStudio.App.Services;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class DownloadWindowTests
{
    /// <summary>Opens the window on the third sample table and returns its detail pane.</summary>
    private static (MainWindow Window, ScrollViewer Detail) OpenThirdTable(Rig rig)
    {
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.IsEffectivelyVisible && Downloads(detail).Count == 2));
        return (window, detail);
    }

    private static List<Button> Downloads(ScrollViewer detail) =>
        detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").ToList();

    private static Button? Link(ScrollViewer detail, string text) =>
        detail.Shown<Button>("link").FirstOrDefault(button => button.Content as string == text);

    private static bool Says(ScrollViewer detail, string text) => detail.ShownTexts().Contains(text);

    [Fact]
    public Task DownloadingATableAndItsRomPutsThemTogetherUnderTheTablesFolder() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, romsNeedLogin: true)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("Sample Table 0003 v1.3.zip", StandInSite.Zip(("Sample Table 0003/Sample Table 0003.vpx", StandInSite.Bytes("table"))))];
        rig.Sites[SiteId.PinballNirvana].Files[3] = [("sample_3.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.PinballNirvana);
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);
        Assert.True(Ui.PumpUntil(() => Says(detail, "Installed in \"Sample Table 0003 (Eastwick 1973)\".")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)/Sample Table 0003.info", "Sample Table 0003 (Eastwick 1973)/Sample Table 0003.vpx"], rig.Installed());

        Ui.Click(window, Downloads(detail)[1]);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Count(text => text == "Installed in \"Sample Table 0003 (Eastwick 1973)\".") == 2), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(
            [
                "Sample Table 0003 (Eastwick 1973)/Sample Table 0003.info",
                "Sample Table 0003 (Eastwick 1973)/Sample Table 0003.vpx",
                "Sample Table 0003 (Eastwick 1973)/pinmame/roms/sample_3.zip",
            ],
            rig.Installed());

        // Nothing is left spinning, and the folder can be shown.
        Assert.Empty(detail.Shown<ProgressBar>());
        Ui.Click(window, Link(detail, "Show folder")!);
        Assert.Equal([Path.Combine(rig.Tables, "Sample Table 0003 (Eastwick 1973)")], rig.ShownFolders);
    });

    [Fact]
    public Task WithoutALoginTheRowSaysSoAndLeadsToTheLoginsTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);

        Assert.True(Ui.PumpUntil(() => Says(detail, "Add your VPUniverse login to download from it.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(0, rig.Sites[SiteId.VpUniverse].SignIns);
        Ui.Click(window, Link(detail, "Add your VPUniverse login")!);
        Assert.Equal([SettingsTab.Logins], rig.OpenedSettings);
        Assert.Empty(rig.Installed());
    });

    [Fact]
    public Task WithoutATablesFolderTheRowSaysSoAndLeadsToTheVisualPinballTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)), withTablesFolder: false);
        rig.LogIn(KnownSites.VpUniverse);
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);

        Assert.True(Ui.PumpUntil(() => Says(detail, "Choose your Tables folder first, so VPX Studio knows where to install.")), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, Link(detail, "Choose your Tables folder")!);
        Assert.Equal([SettingsTab.VisualPinball], rig.OpenedSettings);
    });

    [Fact]
    public Task APageOfferingSeveralFilesAsksWhichOnesToInstall() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] =
        [
            ("Sample Table 0003.zip", StandInSite.Zip(("Sample Table 0003.vpx", StandInSite.Bytes("desktop")))),
            ("Sample Table 0003 VR.zip", StandInSite.Zip(("Sample Table 0003 VR.vpx", StandInSite.Bytes("vr")))),
        ];
        rig.LogIn(KnownSites.VpUniverse);
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);
        Assert.True(Ui.PumpUntil(() => detail.Shown<CheckBox>().Count == 2), string.Join(" | ", detail.ShownTexts()));
        Assert.True(Says(detail, "This page offers several files. Tick the ones to install."));
        Assert.Contains(detail.ShownTexts(), text => text?.StartsWith("Sample Table 0003 VR.zip", StringComparison.Ordinal) == true);
        Assert.Empty(rig.Installed());

        Ui.Click(window, detail.Shown<CheckBox>()[1]);
        Ui.Click(window, detail.Shown<Button>("accent").Single(button => button.Content as string == "Download selected"));

        Assert.True(Ui.PumpUntil(() => Says(detail, "Installed in \"Sample Table 0003 (Eastwick 1973)\".")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)/Sample Table 0003 VR.info", "Sample Table 0003 (Eastwick 1973)/Sample Table 0003 VR.vpx"], rig.Installed());
        Assert.Empty(detail.Shown<CheckBox>());
    });

    [Fact]
    public Task CancelingTheChoiceInstallsNothingAndLeavesTheRowReady() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("a.zip", StandInSite.Zip(("a.vpx", []))), ("b.zip", StandInSite.Zip(("b.vpx", [])))];
        rig.LogIn(KnownSites.VpUniverse);
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);
        Assert.True(Ui.PumpUntil(() => detail.Shown<CheckBox>().Count == 2));
        Ui.Click(window, Link(detail, "Cancel")!);

        Assert.True(Ui.PumpUntil(() => detail.Shown<CheckBox>().Count == 0 && Downloads(detail)[0].IsEffectivelyEnabled));
        Assert.Empty(rig.Installed());
        Assert.Empty(detail.Shown<ProgressBar>());
    });

    [Fact]
    public Task WhenTheSitesDailyLimitIsReachedTheRowSaysSoAndWhenItLifts() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("table.zip", StandInSite.Zip(("table.vpx", [])))];
        rig.LogIn(KnownSites.VpUniverse);
        rig.Sites[SiteId.VpUniverse].DailyLimitReached = true;
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);

        Assert.True(
            Ui.PumpUntil(() => Says(detail, "VPUniverse would not hand over this file. It says: Sorry, you aren't permitted to download this file. You may only download 25 files per day. You will be able to download this file after 12/25/26 10:04 AM.")),
            string.Join(" | ", detail.ShownTexts()));

        // It is not a login problem, and the row does not send the user to the settings for it.
        Assert.Null(Link(detail, "Add your VPUniverse login"));
        Assert.Empty(rig.Installed());
    });

    [Fact]
    public Task AFailedDownloadIsExplainedInTheRow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [];
        rig.LogIn(KnownSites.VpUniverse);
        var (window, detail) = OpenThirdTable(rig);

        Ui.Click(window, Downloads(detail)[0]);

        Assert.True(
            Ui.PumpUntil(() => Says(detail, "VPX Studio could not find the download on this VPUniverse page. Open the page in your browser instead.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("error", detail.Shown<TextBlock>("status").Single().Classes);
        Assert.True(Downloads(detail)[0].IsEffectivelyEnabled);
    });
}

public sealed class OtherPlacesWindowTests
{
    /// <summary>Two games that share a ROM, listed on a different site by each, and a third whose ROM is listed in one place only.</summary>
    private static VpxStudio.Core.Catalog.GameCatalog Catalog() =>
        VpxStudio.Core.Catalog.GameCatalog.LoadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            [
              { "id": "a", "name": "First Sample", "manufacturer": "Eastwick", "year": 1990, "updatedAt": 1,
                "tableFiles": [ { "id": "ta", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/a" } ] } ],
                "romFiles": [
                  { "id": "ra1", "version": "smpl_a", "updatedAt": 5, "urls": [ { "url": "https://vpuniverse.com/files/file/11-sample/" } ] },
                  { "id": "ra2", "version": "SMPL_A.zip", "updatedAt": 2, "urls": [ { "url": "https://www.vpforums.org/index.php?app=downloads&showfile=12" }, { "url": "https://roms.example/smpl_a" } ] } ] },
              { "id": "b", "name": "Reskin Sample", "manufacturer": "Original", "year": 2020, "updatedAt": 1,
                "tableFiles": [ { "id": "tb", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/b" } ] } ],
                "romFiles": [ { "id": "rb", "version": "smpl_a", "updatedAt": 1, "urls": [ { "url": "https://pinballnirvana.com/forums/resources/sample.13/" } ] } ] },
              { "id": "c", "name": "Third Sample", "manufacturer": "Eastwick", "year": 1991, "updatedAt": 1,
                "tableFiles": [ { "id": "tc", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/c" } ] } ],
                "romFiles": [ { "id": "rc", "version": "smpl_c", "updatedAt": 1, "urls": [ { "url": "https://vpuniverse.com/files/file/21-sample/" } ] } ] }
            ]
            """))).GetAwaiter().GetResult();

    private static ScrollViewer Open(MainWindow window, string title)
    {
        BrowseWindowTests.Back(window);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 3));
        Ui.Pump(0.2);
        var card = BrowseWindowTests.Cards(window).Single(button => button.All<TextBlock>().Any(text => text.Text == title && text.FontSize == 13));
        Ui.Click(window, card);
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == title && detail.ShownTexts().Contains("ROMS")));
        return detail;
    }

    private static List<string?> Places(ScrollViewer detail) => detail.Shown<Button>("place").Select(button => button.Content as string).ToList();

    private static Button Place(ScrollViewer detail, string text) => detail.Shown<Button>("place").Single(button => button.Content as string == text);

    [Fact]
    public Task ARomListedInSeveralPlacesIsOneRowWithEveryPlaceOnIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        rig.Sites[SiteId.PinballNirvana].Files[13] = [("smpl_a.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.Sites[SiteId.VpUniverse].Files[11] = [("smpl_a.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.PinballNirvana);
        rig.Sites[SiteId.VpUniverse].DailyLimitReached = true;
        var window = rig.OpenMain();
        var detail = Open(window, "First Sample");

        // Two entries of this game and one of another game name the same ROM: it is one row.
        Assert.Single(detail.ShownTexts(), text => text == "smpl_a.zip");
        // The site with room for many downloads has the main button; the others follow, the browser's site last.
        Assert.Equal(["Download from VPUniverse", "Download from VPForums", "Open on roms.example"], Places(detail));
        Assert.DoesNotContain(detail.Shown<Button>("link"), button => button.Content as string == "Open on pinballnirvana.com");

        // One place can be asked for by itself. It has reached its daily limit; the row says so and points at the others.
        Ui.Click(window, Place(detail, "Download from VPUniverse"));
        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Any(text => text?.EndsWith("You will be able to download this file after 12/25/26 10:04 AM. Try another place for it, below.", StringComparison.Ordinal) == true)),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(rig.Installed());

        // Now that a download has failed, the page itself is offered too, until one works.
        Assert.Contains(detail.Shown<Button>("link"), button => button.Content as string == "Open on pinballnirvana.com");

        Ui.Click(window, Download(detail));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"First Sample (Eastwick 1990)\".")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["First Sample (Eastwick 1990)/pinmame/roms/smpl_a.zip"], rig.Installed());
        Assert.DoesNotContain(detail.Shown<Button>("link"), button => button.Content as string == "Open on pinballnirvana.com");

        Ui.Click(window, Place(detail, "Open on roms.example"));
        Assert.Equal([new Uri("https://roms.example/smpl_a")], rig.LinksOnceOpened());
    });

    private static Button Download(ScrollViewer detail) => detail.Shown<Button>("accent").Single(button => button.Content as string == "Download");

    private static readonly (string Name, byte[] Bytes) Rom = ("smpl_c.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))));

    /// <summary>A rig whose third sample's ROM, which the table list links in one place, is known to be on another page too.</summary>
    private static Rig WithRomPages(string line)
    {
        var rig = new Rig(_ => Task.FromResult(Catalog()));
        rig.Services.RomPages = RomPages.Read(new StringReader(line));
        return rig;
    }

    [Fact]
    public Task ARomIsFetchedFromAPageTheTableListDoesNotLink() => Ui.Run(() =>
    {
        using var rig = WithRomPages("smpl_c 31 -");
        rig.Sites[SiteId.PinballNirvana].Files[31] = [Rom];
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.PinballNirvana);
        var window = rig.OpenMain();
        var detail = Open(window, "Third Sample");
        Assert.Equal(["Download from VPUniverse", "Look for it on VPForums"], Places(detail));
        var before = rig.Sites[SiteId.VpUniverse].Requests;

        Ui.Click(window, Download(detail));

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Third Sample (Eastwick 1991)\".")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Third Sample (Eastwick 1991)/pinmame/roms/smpl_c.zip"], rig.Installed());
        Assert.Equal(before, rig.Sites[SiteId.VpUniverse].Requests);
    });

    [Fact]
    public Task WhenTheFirstSiteDoesNotHandTheRomOverTheNextOneIsAsked() => Ui.Run(() =>
    {
        // The first site no longer has the file.
        using var rig = WithRomPages("smpl_c 31 -");
        rig.Sites[SiteId.VpUniverse].Files[21] = [Rom];
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.PinballNirvana);
        var window = rig.OpenMain();
        var detail = Open(window, "Third Sample");

        Ui.Click(window, Download(detail));

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Third Sample (Eastwick 1991)\". It came from VPUniverse, because Pinball Nirvana did not hand it over.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Third Sample (Eastwick 1991)/pinmame/roms/smpl_c.zip"], rig.Installed());
        Assert.DoesNotContain("error", detail.Shown<TextBlock>("status").Single().Classes);
    });

    [Fact]
    public Task ASiteWithoutALoginIsPassedOverForOneThatHasIt() => Ui.Run(() =>
    {
        using var rig = WithRomPages("smpl_c 31 -");
        rig.Sites[SiteId.VpUniverse].Files[21] = [Rom];
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        var detail = Open(window, "Third Sample");

        Ui.Click(window, Download(detail));

        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Third Sample (Eastwick 1991)\".")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(0, rig.Sites[SiteId.PinballNirvana].Requests);
    });

    [Fact]
    public Task WhenOnlyASiteWithoutALoginIsLeftTheRowSaysSoAndLeadsToTheLogins() => Ui.Run(() =>
    {
        using var rig = WithRomPages("smpl_c 31 -");
        rig.Sites[SiteId.VpUniverse].Files[21] = [Rom];
        rig.Sites[SiteId.VpUniverse].DailyLimitReached = true;
        rig.LogIn(KnownSites.VpUniverse);
        var window = rig.OpenMain();
        var detail = Open(window, "Third Sample");

        Ui.Click(window, Download(detail));

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Any(text => text?.EndsWith("You will be able to download this file after 12/25/26 10:04 AM. Pinball Nirvana has this ROM too.", StringComparison.Ordinal) == true)),
            string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, detail.Shown<Button>("link").Single(button => button.Content as string == "Add your Pinball Nirvana login"));
        Assert.Equal([SettingsTab.Logins], rig.OpenedSettings);
        Assert.Empty(rig.Installed());
        Assert.Empty(rig.OpenedLinks);
    });

    [Fact]
    public Task WhenNoSiteHandsTheRomOverTheBrowserIsTheLastResort() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.PinballNirvana);
        rig.Sites[SiteId.VpUniverse].Files[11] = [Rom];
        rig.Sites[SiteId.VpUniverse].DailyLimitReached = true;
        var window = rig.OpenMain();
        var detail = Open(window, "First Sample");

        Ui.Click(window, Download(detail));

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Pinball Nirvana and VPUniverse did not hand it over, so VPForums is open in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Equal([new Uri("https://www.vpforums.org/index.php?app=downloads&showfile=12")], rig.LinksOnceOpened());
        Assert.Empty(rig.Installed());
    });

    [Fact]
    public Task ARomListedInOnePlaceCanBeLookedForOnTheOtherSiteAndIsInstalledWhenItLands() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        var window = rig.OpenMain();
        var detail = Open(window, "Third Sample");
        Assert.Equal(["Look for it on VPForums"], Places(detail));

        Ui.Click(window, Place(detail, "Look for it on VPForums"));

        var search = new Uri("https://www.vpforums.org/index.php?app=core&module=search&do=search&search_term=smpl_c&search_app=downloads");
        Assert.True(Ui.PumpUntil(() => rig.OpenedLinks.Count == 1));
        Assert.Equal([search], rig.OpenedLinks);
        Assert.Contains(
            "Opened VPForums's search in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.",
            detail.ShownTexts());
        var bar = window.FindControl<Border>("ArrivalsBar")!;
        Assert.True(Ui.PumpUntil(() => bar.IsEffectivelyVisible && bar.Shown<TextBlock>("arrival").Any(text => text.Text == "Waiting for your browser to download the ROM smpl_c.zip for Third Sample.")));

        File.WriteAllBytes(Path.Combine(rig.Downloads, "smpl_c.zip"), StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))));
        Assert.True(Ui.PumpUntil(() => bar.Shown<Button>().Any(button => button.Content as string == "Install it")));
        Ui.Click(window, bar.Shown<Button>().First(button => button.Content as string == "Install it"));
        Assert.True(Ui.PumpUntil(() => rig.Installed().SequenceEqual(["Third Sample (Eastwick 1991)/pinmame/roms/smpl_c.zip"])));
    });
}

public sealed class MakerSiteWindowTests
{
    /// <summary>Two machines of a maker that publishes its game code: one whose ROM the list links there, one with no ROM in the list at all.</summary>
    private static VpxStudio.Core.Catalog.GameCatalog Catalog() =>
        VpxStudio.Core.Catalog.GameCatalog.LoadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            [
              { "id": "a", "name": "The Sample Machine (Pro)", "manufacturer": "Stern", "year": 2011, "updatedAt": 1,
                "tableFiles": [ { "id": "ta", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/a" } ] } ],
                "romFiles": [ { "id": "ra", "version": "smpl_180", "updatedAt": 5, "urls": [ { "url": "https://wp.sternpinball.com/?post_type=game_code&s=sample" } ] } ] },
              { "id": "b", "name": "Second Machine (Limited Edition)", "manufacturer": "Stern", "year": 2016, "updatedAt": 1,
                "tableFiles": [ { "id": "tb", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/b" } ] } ] },
              { "id": "c", "name": "Old Machine", "manufacturer": "Stern", "year": 1980, "updatedAt": 1,
                "tableFiles": [ { "id": "tc", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/c" } ] } ],
                "romFiles": [ { "id": "rc", "version": "oldm", "updatedAt": 1, "urls": [ { "url": "https://www.vpforums.org/index.php?app=downloads&showfile=5" } ] } ] }
            ]
            """))).GetAwaiter().GetResult();

    private static ScrollViewer Open(MainWindow window, string title)
    {
        BrowseWindowTests.Back(window);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 3));
        Ui.Pump(0.2);
        Ui.Click(window, BrowseWindowTests.Cards(window).Single(button => button.All<TextBlock>().Any(text => text.Text == title && text.FontSize == 13)));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == title && detail.ShownTexts().Contains("ROMS")));
        return detail;
    }

    private static List<string?> Places(ScrollViewer detail) => detail.Shown<Button>("place").Select(button => button.Content as string).ToList();

    [Fact]
    public Task AFileFetchedFromTheMakersSiteIsInstalledUnderTheNameTheTableLooksFor() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        var window = rig.OpenMain();
        var detail = Open(window, "The Sample Machine (Pro)");

        // The maker's site is not one the app signs in to: its link opens the browser and the app waits for the file.
        Assert.DoesNotContain(detail.Shown<Button>("accent"), button => button.Content as string == "Download");
        Ui.Click(window, detail.Shown<Button>("link").Single(button => button.Content as string == "Open on wp.sternpinball.com"));

        Assert.Equal([new Uri("https://wp.sternpinball.com/?post_type=game_code&s=sample")], rig.LinksOnceOpened());
        Assert.Contains("Opened in your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.", detail.ShownTexts());
        var bar = window.FindControl<Border>("ArrivalsBar")!;
        Assert.True(Ui.PumpUntil(() => bar.IsEffectivelyVisible && bar.Shown<TextBlock>("arrival").Any(text => text.Text == "Waiting for your browser to download the ROM smpl_180.zip for The Sample Machine (Pro).")));

        // The maker names its file its own way.
        File.WriteAllBytes(Path.Combine(rig.Downloads, "SM_V1-80.zip"), StandInSite.Zip(("SM_V1-80.bin", StandInSite.Bytes("game code"))));
        Assert.True(Ui.PumpUntil(() => bar.Shown<Button>().Any(button => button.Content as string == "Install it")), string.Join(" | ", bar.ShownTexts()));
        Ui.Click(window, bar.Shown<Button>().First(button => button.Content as string == "Install it"));

        Assert.True(Ui.PumpUntil(() => rig.Installed().SequenceEqual(["The Sample Machine (Pro) (Stern 2011)/pinmame/roms/smpl_180.zip"])), string.Join(" | ", bar.ShownTexts()));
        Assert.True(
            Ui.PumpUntil(() => bar.Shown<TextBlock>("arrival").Any(text => text.Text!.Contains("It was saved as \"smpl_180.zip\", the name the table looks for.", StringComparison.Ordinal))),
            string.Join(" | ", bar.ShownTexts()));
    });

    [Fact]
    public Task EveryNewerMachineOfTheMakerHasALinkToItsGameCodeAndOlderOnesDoNot() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        rig.AddEmulatorList(("secnd_117h", "Second Machine Limited Edition (1.17.0)", "Stern", null));
        var window = rig.OpenMain();

        // The list has no ROM for this one: the emulator's list names it, and the maker's page is where to get it.
        var detail = Open(window, "Second Machine (Limited Edition)");
        Assert.Contains("secnd_117h.zip", detail.ShownTexts());
        Assert.Equal(["Look for it on VPUniverse", "Look for it on VPForums", "Look for it on Stern's site"], Places(detail));
        Ui.Click(window, detail.Shown<Button>("place").Single(button => button.Content as string == "Look for it on Stern's site"));
        Assert.Equal([new Uri("https://wp.sternpinball.com/?post_type=game_code&s=Second%20Machine")], rig.LinksOnceOpened());

        // The one that already links there does not get a second link to the same place.
        detail = Open(window, "The Sample Machine (Pro)");
        Assert.Equal(["Look for it on VPUniverse", "Look for it on VPForums"], Places(detail));

        // A machine from before the maker published its code has no such link.
        detail = Open(window, "Old Machine");
        Assert.Equal(["Look for it on VPUniverse"], Places(detail));
    });
}
