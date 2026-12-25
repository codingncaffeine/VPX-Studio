using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class ArrivalsWindowTests
{
    private static Border Bar(MainWindow window) => window.FindControl<Border>("ArrivalsBar")!;

    /// <summary>What the strip at the bottom says, one line per download.</summary>
    private static List<string?> Lines(MainWindow window) =>
        Bar(window).IsEffectivelyVisible ? Bar(window).Shown<TextBlock>("arrival").Select(text => text.Text).ToList() : [];

    private static Button? Press(MainWindow window, string text) =>
        Bar(window).Shown<Button>().FirstOrDefault(button => button.Content as string == text);

    private static ScrollViewer OpenThird(MainWindow window)
    {
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 2));
        Ui.Pump(0.2);
        Ui.Click(window, BrowseWindowTests.Cards(window)[2]);
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("accent").Count(button => button.Content as string == "Download") == 2));
        return detail;
    }

    /// <summary>Asks for the third game's ROM, which is on the site that only lets a browser in.</summary>
    private static void AskForRom(MainWindow window, ScrollViewer detail)
    {
        Ui.Click(window, detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").Last());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("link").Any(button => button.Content as string == "Get it with your browser")), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(window, detail.Shown<Button>("link").First(button => button.Content as string == "Get it with your browser"));
    }

    private static byte[] Rom => StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip")));

    [Fact]
    public Task AFileHandedToTheBrowserIsOfferedWhenItLandsInstalledAndClearedOutOfDownloads() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpForums].BrowserCheck = true;
        File.WriteAllText(Path.Combine(rig.Downloads, "from last week.zip"), "already here");
        var window = rig.OpenMain();
        var detail = OpenThird(window);
        Assert.Empty(Lines(window));

        AskForRom(window, detail);

        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 1), string.Join(" | ", Lines(window)));
        Assert.Equal(["Waiting for your browser to download the ROM sample_3.zip for Sample Table 0003."], Lines(window));
        Assert.Equal([new Uri("https://www.vpforums.org/index.php?app=downloads&showfile=3")], rig.LinksOnceOpened());
        Assert.Contains(
            "Handed to your browser. When the file lands in your Downloads folder, VPX Studio offers to install it at the bottom of the window.",
            detail.ShownTexts());

        // Something that is not the ROM lands first: it is offered, the user says no, and the wait goes on.
        File.WriteAllText(Path.Combine(rig.Downloads, "something else.zip"), "not a table at all");
        Assert.True(Ui.PumpUntil(() => Lines(window).Any(line => line!.StartsWith("\"something else.zip\" is in your Downloads folder.", StringComparison.Ordinal))), string.Join(" | ", Lines(window)));
        Ui.Click(window, Press(window, "Not this one")!);
        Assert.True(Ui.PumpUntil(() => Lines(window).SequenceEqual(["Waiting for your browser to download the ROM sample_3.zip for Sample Table 0003."])), string.Join(" | ", Lines(window)));
        Assert.Empty(rig.Installed());

        var rom = Path.Combine(rig.Downloads, "sample_3.zip");
        File.WriteAllBytes(rom, Rom);
        Assert.True(
            Ui.PumpUntil(() => Lines(window).SequenceEqual(["\"sample_3.zip\" is in your Downloads folder. Install it as the ROM for Sample Table 0003?"])),
            string.Join(" | ", Lines(window)));
        Ui.Click(window, Press(window, "Install it")!);

        Assert.True(
            Ui.PumpUntil(() => Lines(window).SequenceEqual(["Installed \"sample_3.zip\" for Sample Table 0003 in \"Sample Table 0003 (Eastwick 1973)\". The download was moved to the trash."])),
            string.Join(" | ", Lines(window)));
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)/pinmame/roms/sample_3.zip"], rig.Installed());
        Assert.False(File.Exists(rom));
        Assert.Equal(["sample_3.zip"], rig.Trashed());
        Assert.True(File.Exists(Path.Combine(rig.Downloads, "something else.zip")));
        Assert.True(File.Exists(Path.Combine(rig.Downloads, "from last week.zip")));

        Ui.Click(window, Press(window, "OK")!);
        Assert.True(Ui.PumpUntil(() => !Bar(window).IsEffectivelyVisible));
    });

    [Fact]
    public Task ADownloadThatLandedWhileTheAppWasClosedIsOfferedWhenItIsOpenedAgain() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpForums].BrowserCheck = true;
        var window = rig.OpenMain();
        AskForRom(window, OpenThird(window));
        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 1));

        // The app is closed, the browser finishes under a name that says nothing, and the app is opened again.
        window.Close();
        File.WriteAllBytes(Path.Combine(rig.Downloads, "download (3).zip"), Rom);
        window = rig.Reopen();

        Assert.True(
            Ui.PumpUntil(() => Lines(window).SequenceEqual(["\"download (3).zip\" is in your Downloads folder. Install it as the ROM for Sample Table 0003?"])),
            string.Join(" | ", Lines(window)));
        Ui.Click(window, Press(window, "Install it")!);
        Assert.True(Ui.PumpUntil(() => rig.Installed().SequenceEqual(["Sample Table 0003 (Eastwick 1973)/pinmame/roms/sample_3.zip"])), string.Join(" | ", Lines(window)));

        // The wait is over for good: another restart offers nothing.
        Assert.True(Ui.PumpUntil(() => Press(window, "OK") is not null));
        window.Close();
        window = rig.Reopen();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0));
        Ui.Pump(0.4);
        Assert.Empty(Lines(window));
    });

    [Fact]
    public Task ATableFoundInDownloadsThatNobodyAskedForIsOfferedAndOneAlreadyInstalledIsOfferedForClearingAway() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var installed = rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979) v2.vpx");
        File.WriteAllText(installed, "the ninth table");
        File.WriteAllBytes(
            Path.Combine(rig.Downloads, "Sample Table 0009 (Eastwick 1979) v2.vpx.zip"),
            StandInSite.Zip(("Sample Table 0009 (Eastwick 1979) v2.vpx", StandInSite.Bytes("the ninth table"))));
        File.WriteAllBytes(
            Path.Combine(rig.Downloads, "Sample Table 0003 (Eastwick 1973)_mod 3.1.vpx.zip"),
            StandInSite.Zip(("Sample Table 0003 (Eastwick 1973)_mod 3.1.vpx", StandInSite.Bytes("the third table"))));
        File.WriteAllText(Path.Combine(rig.Downloads, "holiday pictures.zip"), "nothing to do with pinball");
        var window = rig.OpenMain();

        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 2), string.Join(" | ", Lines(window)));
        Assert.Contains("\"Sample Table 0003 (Eastwick 1973)_mod 3.1.vpx.zip\" is in your Downloads folder. Install it as a table for Sample Table 0003?", Lines(window));
        Assert.Contains("\"Sample Table 0009 (Eastwick 1979) v2.vpx.zip\" in your Downloads folder is already installed for Sample Table 0009.", Lines(window));

        Ui.Click(window, Press(window, "Remove the download")!);
        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 1), string.Join(" | ", Lines(window)));
        Assert.Equal(["Sample Table 0009 (Eastwick 1979) v2.vpx.zip"], rig.Trashed());
        Assert.Equal("the ninth table", File.ReadAllText(installed));

        Ui.Click(window, Press(window, "Install it")!);
        Assert.True(Ui.PumpUntil(() => Lines(window).Any(line => line!.StartsWith("Installed ", StringComparison.Ordinal))), string.Join(" | ", Lines(window)));
        Assert.Contains("Sample Table 0003 (Eastwick 1973)/Sample Table 0003 (Eastwick 1973)_mod 3.1.vpx", rig.Installed());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (2)"));
        Assert.True(File.Exists(Path.Combine(rig.Downloads, "holiday pictures.zip")));
    });

    [Fact]
    public Task ADownloadTheUserInstallsByHandTurnsIntoALeftover() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        File.WriteAllBytes(
            Path.Combine(rig.Downloads, "Sample Table 0003 (Eastwick 1973).zip"),
            StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", StandInSite.Bytes("the third table"))));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Lines(window).Any(line => line!.EndsWith("Install it as a table for Sample Table 0003?", StringComparison.Ordinal))), string.Join(" | ", Lines(window)));

        // The user unpacks it into the Tables folder themselves.
        File.WriteAllText(rig.AddTable("my own folder", "Sample Table 0003 (Eastwick 1973).vpx"), "the third table");
        Ui.Wait(((ViewModels.MainViewModel)window.DataContext!).RefreshLibraryAsync());

        Assert.True(
            Ui.PumpUntil(() => Lines(window).SequenceEqual(["\"Sample Table 0003 (Eastwick 1973).zip\" in your Downloads folder is already installed for Sample Table 0003."])),
            string.Join(" | ", Lines(window)));
    });

    [Fact]
    public Task NotNowIsRememberedAndTheSettingKeepsDownloadsWhereTheyAre() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Settings.Update(settings => settings.KeepDownloads = true);
        var third = Path.Combine(rig.Downloads, "Sample Table 0003 (Eastwick 1973).zip");
        var fifth = Path.Combine(rig.Downloads, "Sample Table 0005 (Eastwick 1975).zip");
        File.WriteAllBytes(third, StandInSite.Zip(("Sample Table 0003 (Eastwick 1973).vpx", StandInSite.Bytes("third"))));
        File.WriteAllBytes(fifth, StandInSite.Zip(("Sample Table 0005 (Eastwick 1975).vpx", StandInSite.Bytes("fifth"))));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 2), string.Join(" | ", Lines(window)));

        // The first line is the third table's: it is installed, and its download stays.
        Ui.Click(window, Bar(window).Shown<Button>().First(button => button.Content as string == "Install it"));
        Assert.True(
            Ui.PumpUntil(() => Lines(window).Any(line => line!.EndsWith("The download is still in your Downloads folder.", StringComparison.Ordinal))),
            string.Join(" | ", Lines(window)));
        Assert.True(File.Exists(third));
        Assert.Empty(rig.Trashed());

        // "Not now" on the other is remembered across a restart.
        Ui.Click(window, Press(window, "Not now")!);
        Assert.True(Ui.PumpUntil(() => !Lines(window).Any(line => line!.Contains("0005", StringComparison.Ordinal))));
        window.Close();
        window = rig.Reopen();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0));
        Ui.Pump(0.4);
        Assert.DoesNotContain(Lines(window), line => line!.Contains("0005", StringComparison.Ordinal));
        Assert.True(File.Exists(fifth));
    });

    [Fact]
    public Task AWaitCanBeForgotten() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Sites[SiteId.VpForums].BrowserCheck = true;
        var window = rig.OpenMain();
        AskForRom(window, OpenThird(window));
        Assert.True(Ui.PumpUntil(() => Lines(window).Count == 1));

        Ui.Click(window, Press(window, "Forget it")!);
        Assert.True(Ui.PumpUntil(() => !Bar(window).IsEffectivelyVisible));

        File.WriteAllBytes(Path.Combine(rig.Downloads, "download.zip"), Rom);
        Ui.Pump(0.4);
        Assert.Empty(Lines(window));
        Assert.Empty(rig.Installed());
    });
}
