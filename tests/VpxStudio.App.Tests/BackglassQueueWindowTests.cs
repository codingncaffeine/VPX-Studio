using Avalonia.Controls;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The page of the maintenance window that fetches the backglasses the player's tables lack, a few a day.</summary>
public sealed class BackglassQueueWindowTests
{
    private static (MaintenanceWindow Window, MainWindow Main) Open(Rig rig)
    {
        var main = rig.OpenMain();
        MaintenanceWindow? opened = null;
        rig.Services.OpenFixAll = () =>
        {
            opened = Ui.Show(new MaintenanceWindow { DataContext = new MaintenanceViewModel(rig.Services) });
            return Task.CompletedTask;
        };
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2 && rig.Services.Library.Tables.Any()));
        Ui.Click(main, main.FindControl<Button>("FixAllButton")!);
        Assert.True(Ui.PumpUntil(() => opened is not null));
        opened!.FindControl<TabControl>("MaintenanceTabs")!.SelectedIndex = 1;
        Ui.Pump(0.3);
        return (opened!, main);
    }

    [Fact]
    public Task MissingBackglassesAreFetchedAFewADayAndTheRestTheNextDay() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withBackglass: true)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        rig.AddTable("fifth", "Sample Table 0005 (Eastwick 1975).vpx");
        rig.AddTable("seventh", "Sample Table 0007 (Eastwick 1977).vpx");
        File.WriteAllText(Path.Combine(rig.Tables, "seventh", "Sample Table 0007 (Eastwick 1977).directb2s"), "has one");
        rig.Sites[SiteId.VpUniverse].Files[2003] = [("Third BG.zip", StandInSite.Zip(("Third.directb2s", StandInSite.Bytes("third backglass"))))];
        rig.Sites[SiteId.VpUniverse].Files[2005] = [("Fifth.directb2s", StandInSite.Bytes("fifth backglass"))];
        rig.LogIn(KnownSites.VpUniverse);
        var (window, _) = Open(rig);
        string? Text(string name) => window.FindControl<TextBlock>(name)!.Text;

        // Two of the three tables have none, and the site has one for both.
        Assert.StartsWith("2 of your tables have no backglass file. The sites VPX Studio can sign in to have one for all of them.", Text("BackglassSummary"));
        Assert.Equal(["Sample Table 0003", "Sample Table 0005"], window.Shown<TextBlock>("name").Select(text => text.Text));
        Assert.Equal(["On VPUniverse", "On VPUniverse"], window.Shown<TextBlock>("what").Select(text => text.Text));
        MachineSettingsWindowTests.Picture(window, "backglasses");

        // One a day: the first is fetched and put beside its table, and the queue says when it goes on.
        window.FindControl<NumericUpDown>("BackglassesPerDay")!.Value = 1;
        Ui.Pump(0.1);
        Ui.Click(window, window.FindControl<Button>("BackglassStart")!);
        Assert.True(Ui.PumpUntil(() => Text("BackglassStatus") == "Today's 1 are in. It goes on tomorrow, by itself, when VPX Studio is open."), Text("BackglassStatus"));
        Assert.True(File.Exists(Path.Combine(rig.Tables, "fifth", "Sample Table 0005 (Eastwick 1975).directb2s")) ^ File.Exists(Path.Combine(rig.Tables, "third", "Sample Table 0003 (Eastwick 1973).directb2s")));
        Assert.True(Ui.PumpUntil(() => Text("BackglassSummary")!.StartsWith("1 of your tables has no backglass file.", StringComparison.Ordinal)), Text("BackglassSummary"));
        Assert.True(rig.Services.Backglasses.IsWanted);

        // Pressed again the same day, nothing more is fetched.
        Assert.True(Ui.PumpUntil(() => window.FindControl<Button>("BackglassStart")!.IsEffectivelyEnabled));
        Ui.Click(window, window.FindControl<Button>("BackglassStart")!);
        Ui.Pump(0.5);
        Assert.Single(Directory.GetFiles(rig.Tables, "*.directb2s", SearchOption.AllDirectories), file => !file.Contains("seventh", StringComparison.Ordinal));

        // The next day it goes on, and says so when nothing is left.
        rig.Now = rig.Now.AddDays(1);
        Assert.True(Ui.PumpUntil(() => window.FindControl<Button>("BackglassStart")!.IsEffectivelyEnabled));
        Ui.Click(window, window.FindControl<Button>("BackglassStart")!);
        Assert.True(Ui.PumpUntil(() => Text("BackglassStatus") == "Done. Every backglass the sites have is in place."), Text("BackglassStatus"));
        Assert.Equal("Every table of yours has a backglass file.", Text("BackglassSummary"));
        Assert.False(rig.Services.Backglasses.IsWanted);
        Assert.Equal(3, Directory.GetFiles(rig.Tables, "*.directb2s", SearchOption.AllDirectories).Length);
    });

    [Fact]
    public Task LeftoversGoToTheTrashAndABackupPutsScoresBack() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", StandInMachine.Script());
        var folder = Path.Combine(rig.Tables, "third");
        var memory = Path.Combine(folder, "pinmame", "nvram", StandInMachine.Rom + ".nv");
        Directory.CreateDirectory(Path.GetDirectoryName(memory)!);
        File.WriteAllText(memory, "high scores");
        using (var big = File.Create(Path.Combine(folder, "Music.rar")))
        {
            big.SetLength(25L * 1024 * 1024);
        }

        var (window, _) = Open(rig);
        var tabs = window.FindControl<TabControl>("MaintenanceTabs")!;

        // The archive beside the table is found, checked to go, and goes to the trash with one press.
        tabs.SelectedIndex = 2;
        Assert.True(Ui.PumpUntil(() => window.Shown<TextBlock>("name").Select(text => text.Text).SequenceEqual(["Music.rar"])), string.Join(" | ", window.ShownTexts()));
        Assert.StartsWith("1 big file in your table folders that Visual Pinball does not read, 25 MB in all.", window.FindControl<TextBlock>("LeftoverSummary")!.Text);
        var trash = window.FindControl<Button>("LeftoverTrash")!;
        Assert.Equal("Move 25 MB to the trash", trash.Content);
        MachineSettingsWindowTests.Picture(window, "leftovers");
        Ui.Click(window, trash);
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("LeftoverStatus")!.Text == "1 file was moved to the trash."), window.FindControl<TextBlock>("LeftoverStatus")!.Text);
        Assert.False(File.Exists(Path.Combine(folder, "Music.rar")));
        Assert.Equal(["Music.rar"], rig.Trashed());
        Assert.Equal("Nothing big is left over in your table folders.", window.FindControl<TextBlock>("LeftoverSummary")!.Text);

        // A backup is made, the scores are lost, and the backup puts them back after keeping how things were.
        tabs.SelectedIndex = 3;
        Ui.Pump(0.3);
        Ui.Click(window, window.FindControl<Button>("BackupCreate")!);
        var status = window.FindControl<TextBlock>("BackupStatus")!;
        Assert.True(Ui.PumpUntil(() => status.Text == "Backed up the scores and settings of 1 table."), status.Text);
        Assert.True(Ui.PumpUntil(() => window.Shown<Button>("restore").Count == 1));
        Assert.Contains(window.ShownTexts(), text => text?.StartsWith("1 table · ", StringComparison.Ordinal) == true);
        MachineSettingsWindowTests.Picture(window, "backups");
        File.WriteAllText(memory, "wiped");
        rig.Now = rig.Now.AddMinutes(5);
        Ui.Click(window, window.Shown<Button>("restore").Single());
        Assert.True(Ui.PumpUntil(() => status.Text == "Put back the scores and settings of 1 table. How they were before is in the backup made just now."), status.Text);
        Assert.Equal("high scores", File.ReadAllText(memory));
        Assert.True(Ui.PumpUntil(() => window.Shown<Button>("restore").Count == 2));
        Assert.Equal(2, Directory.GetFiles(rig.Services.BackupsFolder).Length);
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task WithoutALoginTheQueueSaysSoAndStops() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30, withBackglass: true)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        var (window, _) = Open(rig);
        Ui.Click(window, window.FindControl<Button>("BackglassStart")!);
        var status = window.FindControl<TextBlock>("BackglassStatus")!;
        Assert.True(Ui.PumpUntil(() => status.IsEffectivelyVisible && status.Text!.Contains("VPUniverse", StringComparison.Ordinal)), status.Text);
        Assert.False(rig.Services.Backglasses.IsWanted);
        Assert.Empty(Directory.GetFiles(rig.Tables, "*.directb2s", SearchOption.AllDirectories));
    });
}
