using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using VpxStudio.App.Services;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class PlayWindowTests
{
    private static string Count(MainWindow window) => window.FindControl<TextBlock>("ResultCount")!.Text ?? "";

    private static ScrollViewer OpenTable(MainWindow window, int index)
    {
        Ui.Click(window, BrowseWindowTests.Cards(window)[index]);
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.IsEffectivelyVisible));
        return detail;
    }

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
        Assert.Equal(1, BrowseWindowTests.Cards(window).Count(card => card.Shown<Border>("badge").Count == 1));
        Ui.Click(window, toggle);
        Assert.True(Ui.PumpUntil(() => Count(window) == "1 table"), Count(window));
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));

        var detail = OpenTable(window, 0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1), string.Join(" | ", detail.ShownTexts()));
        var texts = detail.ShownTexts();
        Assert.Contains("ON THIS COMPUTER", texts);
        Assert.Contains("Sample Table 0003 (Eastwick 1973) v2", texts);
        Assert.Contains("In \"third one\"", texts);

        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Playing. Close Visual Pinball to come back here.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal([(rig.Program, table)], rig.Played);
        Assert.False(detail.Shown<Button>("launch").Single().IsEffectivelyEnabled);

        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
        Assert.DoesNotContain("Playing. Close Visual Pinball to come back here.", detail.ShownTexts());

        // Searching still works inside "My tables", and turning the switch off brings everything back.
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
        Assert.True(detail.Shown<Button>("launch").Single().IsEffectivelyEnabled);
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
        Assert.Single(BrowseWindowTests.Cards(window)[2].Shown<Border>("badge"));

        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.Equal(Path.Combine(rig.Tables, "Sample Table 0003 (Eastwick 1973)", "Sample Table 0003 (Eastwick 1973).vpx"), rig.Played[0].Table);
        rig.Playing.SetResult(0);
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
