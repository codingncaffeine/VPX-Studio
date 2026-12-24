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
        Ui.Click(window, BrowseWindowTests.Cards(window)[2]);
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
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpUniverse].Files[3] = [("Sample Table 0003 v1.3.zip", StandInSite.Zip(("Sample Table 0003/Sample Table 0003.vpx", StandInSite.Bytes("table"))))];
        rig.Sites[SiteId.VpForums].Files[3] = [("sample_3.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        rig.LogIn(KnownSites.VpUniverse);
        rig.LogIn(KnownSites.VpForums);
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

public sealed class BrowserHandoffWindowTests
{
    [Fact]
    public Task AFileOnASiteBehindABrowserCheckIsFetchedByTheBrowserAndInstalledFromDownloads() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpForums].BrowserCheck = true;
        File.WriteAllText(Path.Combine(rig.Downloads, "from last week.zip"), "already here");
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Click(window, BrowseWindowTests.Cards(window)[2]);
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("accent").Count(button => button.Content as string == "Download") == 2));
        Button? Link(string text) => detail.Shown<Button>("link").FirstOrDefault(button => button.Content as string == text);
        Button? Accent(string text) => detail.Shown<Button>("accent").FirstOrDefault(button => button.Content as string == text);

        // The ROM is on the site that checks for a browser. No login is asked for: it could never be saved.
        Ui.Click(window, detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").Last());
        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("VPForums only lets a real browser in, so VPX Studio cannot fetch this itself.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Null(Link("Add your VPForums login"));

        Ui.Click(window, Link("Get it with your browser")!);
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Download the file in your browser. VPX Studio is watching your Downloads folder for it.")));
        Assert.Equal([new Uri("https://www.vpforums.org/index.php?app=downloads&showfile=3")], rig.OpenedLinks);
        Assert.NotNull(Link("Stop watching"));

        // Something else lands first; the user says it is not the one, and nothing is installed.
        File.WriteAllBytes(Path.Combine(rig.Downloads, "another table.zip"), StandInSite.Zip(("other.vpx", StandInSite.Bytes("other"))));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Found \"another table.zip\" in your Downloads folder.")), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, Link("Not this one")!);
        Assert.True(Ui.PumpUntil(() => Accent("Install it") is null));
        Assert.Empty(rig.Installed());

        var rom = Path.Combine(rig.Downloads, "sample_3.zip");
        File.WriteAllBytes(rom, StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Found \"sample_3.zip\" in your Downloads folder.")), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, Accent("Install it")!);

        Assert.True(
            Ui.PumpUntil(() => detail.ShownTexts().Contains("Installed in \"Sample Table 0003 (Eastwick 1973)\". The download is still in your Downloads folder.")),
            string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)/pinmame/roms/sample_3.zip"], rig.Installed());
        Assert.True(File.Exists(rom));
        Assert.Null(Link("Stop watching"));
        Assert.Empty(detail.Shown<ProgressBar>());
    });

    [Fact]
    public Task WatchingCanBeStopped() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpForums].BrowserCheck = true;
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Click(window, BrowseWindowTests.Cards(window)[2]);
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("accent").Count(button => button.Content as string == "Download") == 2));
        Button? Link(string text) => detail.Shown<Button>("link").FirstOrDefault(button => button.Content as string == text);

        Ui.Click(window, detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").Last());
        Assert.True(Ui.PumpUntil(() => Link("Get it with your browser") is not null));
        Ui.Click(window, Link("Get it with your browser")!);
        Assert.True(Ui.PumpUntil(() => Link("Stop watching") is not null));

        Ui.Click(window, Link("Stop watching")!);

        Assert.True(Ui.PumpUntil(() => Link("Stop watching") is null));
        File.WriteAllBytes(Path.Combine(rig.Downloads, "sample_3.zip"), StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))));
        Ui.Pump(0.4);
        Assert.DoesNotContain(detail.ShownTexts(), text => text?.StartsWith("Found", StringComparison.Ordinal) == true);
        Assert.Empty(rig.Installed());
    });
}
