using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The settings tab on a table's page, for machines that have their options on switches and no menu for them.</summary>
public sealed class SettingsTabWindowTests
{
    private const string Folder = "third", FileName = "Sample Table 0003 (Eastwick 1973).vpx";

    private static (MainWindow Main, ScrollViewer Detail) Open(Rig rig, string script, byte[]? memory)
    {
        rig.AddTable(Folder, FileName, script);
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        if (memory is not null)
        {
            var path = Path.Combine(rig.Tables, Folder, "pinmame", "nvram", StandInMachine.Rom + ".nv");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, memory);
        }

        var main = rig.OpenMain();
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => main.FindControl<Button>("TableTab")!.IsEffectivelyVisible));
        Ui.Pump(0.3);
        return (main, detail);
    }

    private static Border Row(Control page, string name) =>
        page.Shown<Border>("setting").Single(row => row.All<TextBlock>("name").Single().Text == name);

    [Fact]
    public Task AMachineWithSwitchesHasItsSettingsOnATabOfItsOwn() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (main, detail) = Open(rig, StandInMachine.Script(withForm: true, hardware: "bally.vbs"), new byte[302]);
        var tab = main.FindControl<Button>("SettingsTab")!;
        var page = main.FindControl<ContentControl>("SettingsPage")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible), string.Join(" | ", detail.ShownTexts()));

        // It sits between the table and the achievements.
        Assert.Equal(["TableTab", "SettingsTab", "AchievementsTab"], main.FindControl<StackPanel>("PageTabs")!.Children.OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Name));
        Assert.False(page.IsEffectivelyVisible);

        Ui.Click(main, tab);
        Assert.True(Ui.PumpUntil(() => page.Shown<Border>("setting").Count > 0), string.Join(" | ", detail.ShownTexts()));
        MachineSettingsWindowTests.Picture(main, "settings-tab");

        // Every setting the machine's switches stand for is there, under its heading, with what it is now.
        var table = TableScanner.Scan(Path.Combine(rig.Tables, Folder)).Single();
        var known = MachineSettings.Load(rig.Program, table).Settings!.Settings;
        Assert.Equal(known.Select(setting => setting.Name).Order(), page.Shown<TextBlock>("name").Select(text => text.Text).Order());
        Assert.NotEmpty(page.Shown<TextBlock>("settingspage"));
        Assert.Contains(page.ShownTexts(), text => text?.StartsWith("This machine's options are small switches on a circuit board inside it.", StringComparison.Ordinal) == true);
        Assert.Equal("For Sample Table 0003 (Eastwick 1973)", main.FindControl<ContentControl>("SettingsPage")!.Shown<TextBlock>().Single(text => text.Name == "SettingsTable").Text);

        // The table's own rows are away while the tab is open.
        Assert.Empty(detail.Shown<Button>("machine"));
        var save = page.Shown<Button>().Single(button => button.Name == "SettingsSave");
        Assert.False(save.IsEffectivelyEnabled);

        // A change is counted, and saved to the table's options, where Visual Pinball sets the switches from.
        var credits = known.Single(setting => setting.MakersLabel == "Maximum credits");
        var list = Row(page, credits.Name).Shown<ComboBox>().Single();
        list.Focus();
        main.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Ui.Pump(0.1);
        Assert.Equal("1 change, not saved yet", page.Shown<TextBlock>().Single(text => text.Name == "SettingsChanges").Text);
        Ui.Click(main, save);
        Assert.True(Ui.PumpUntil(() => page.Shown<TextBlock>().SingleOrDefault(text => text.Name == "SettingsStatus")?.Text?.StartsWith("Saved.", StringComparison.Ordinal) == true), string.Join(" | ", page.ShownTexts()));
        Assert.Contains("DIP___Maximum_credits = 1", File.ReadAllText(Path.ChangeExtension(table.TablePath, ".ini")));
        Assert.False(save.IsEffectivelyEnabled);

        // Back on the table's tab, everything is as before.
        Ui.Click(main, main.FindControl<Button>("TableTab")!);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("machine").Count == 1));
        Assert.False(page.IsEffectivelyVisible);
    });

    [Fact]
    public Task AMachineWithAMenuOfItsOwnHasNoSuchTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        StandInMachine.WriteMaps(rig.Program);
        var (main, _) = Open(rig, StandInMachine.Script(), StandInMachine.Memory());
        Ui.Pump(0.5);
        Assert.False(main.FindControl<Button>("SettingsTab")!.IsEffectivelyVisible);
        Assert.True(main.FindControl<Button>("AchievementsTab")!.IsEffectivelyVisible);
    });

    [Fact]
    public Task ATableThatWasNeverPlayedSaysWhatToDoOnTheTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (main, _) = Open(rig, StandInMachine.Script(withForm: true, hardware: "bally.vbs"), null);
        var tab = main.FindControl<Button>("SettingsTab")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible));
        Ui.Click(main, tab);
        var page = main.FindControl<ContentControl>("SettingsPage")!;
        Assert.True(Ui.PumpUntil(() => page.ShownTexts().Any(text => text?.StartsWith("Play this table once and close it.", StringComparison.Ordinal) == true)), string.Join(" | ", page.ShownTexts()));
        Assert.Empty(page.Shown<Border>("setting"));
    });
}
