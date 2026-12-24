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
