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
        var page = main.FindControl<StackPanel>("SettingsPage")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible), string.Join(" | ", detail.ShownTexts()));

        // It sits between the table and the achievements.
        Assert.Equal(["TableTab", "SettingsTab", "AchievementsTab"], main.FindControl<StackPanel>("PageTabs")!.Children.OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Name));
        Assert.False(page.IsEffectivelyVisible);

        Ui.Click(main, tab);
        Assert.True(Ui.PumpUntil(() => page.Shown<Border>("setting").Count > 2), string.Join(" | ", detail.ShownTexts()));
        MachineSettingsWindowTests.Picture(main, "settings-tab");

        // Every setting the machine's switches stand for is there, under its heading, with what it is now.
        var table = TableScanner.Scan(Path.Combine(rig.Tables, Folder)).Single();
        var known = MachineSettings.Load(rig.Program, table).Settings!.Settings;
        Assert.Equal(known.Select(setting => setting.Name).Concat(["The machine's sound", "The playfield's sounds"]).Order(), page.Shown<TextBlock>("name").Select(text => text.Text).Order());
        Assert.Equal(["Volume", "The machine's switches"], page.Shown<TextBlock>("settingspage").Select(text => text.Text));
        Assert.DoesNotContain(page.Shown<Button>(), button => button.Name == "SettingsPreferences");
        Assert.NotEmpty(page.Shown<TextBlock>("settingstopic"));
        Assert.Contains(page.ShownTexts(), text => text?.StartsWith("This machine's options are small switches on a circuit board inside it.", StringComparison.Ordinal) == true);
        Assert.Equal("For Sample Table 0003 (Eastwick 1973)", page.Shown<TextBlock>().Single(text => text.Name == "SettingsTable").Text);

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
    public Task AMachineWithAMenuOfItsOwnHasItsVolumeThereAndAWayToItsPreferences() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        StandInMachine.WriteMaps(rig.Program);
        var (main, _) = Open(rig, StandInMachine.Script(), StandInMachine.Memory());
        var opened = 0;
        rig.Services.OpenPreferences = _ =>
        {
            opened++;
            return Task.CompletedTask;
        };
        var tab = main.FindControl<Button>("SettingsTab")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible));
        Ui.Click(main, tab);
        var page = main.FindControl<StackPanel>("SettingsPage")!;
        Assert.True(Ui.PumpUntil(() => page.Shown<Slider>().Count == 2), string.Join(" | ", page.ShownTexts()));

        // No switches to show, and the machine's own settings are one press away.
        Assert.Equal(["The machine's sound", "The playfield's sounds"], page.Shown<TextBlock>("name").Select(text => text.Text));
        Assert.Equal(["Volume", "The machine's own settings"], page.Shown<TextBlock>("settingspage").Select(text => text.Text));
        Ui.Click(main, page.Shown<Button>().Single(button => button.Name == "SettingsPreferences"));
        Assert.True(Ui.PumpUntil(() => opened == 1));
    });

    [Fact]
    public Task ATablesVolumeIsItsOwnOnceASliderIsMoved() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.ControlsFile = Path.Combine(Path.GetDirectoryName(rig.Program)!, "user", "VPinballX.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(rig.ControlsFile)!);
        File.WriteAllText(rig.ControlsFile, "[Player]\nSoundVolume = 80\nAudioSource.PinMAME.Gain = \n");
        var (main, _) = Open(rig, StandInMachine.Script(withForm: true, hardware: "bally.vbs"), new byte[302]);
        var options = Path.Combine(rig.Tables, Folder, Path.ChangeExtension(FileName, ".ini"));
        File.WriteAllText(options, "[Player]\nBallTrailStrength = 0.5\n\n[TableOption]\nDIP___Match_feature = 1\n");
        var tab = main.FindControl<Button>("SettingsTab")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible));
        Ui.Click(main, tab);
        var page = main.FindControl<StackPanel>("SettingsPage")!;
        Slider Named(string name) => page.Shown<Slider>().Single(slider => slider.Name == name);
        string? Text(string name) => page.Shown<TextBlock>().SingleOrDefault(text => text.Name == name)?.Text;
        Assert.True(Ui.PumpUntil(() => page.Shown<Slider>().Count == 2 && Text("PlayfieldVolumeText") == "80%"), string.Join(" | ", page.ShownTexts()));

        // Until a slider is moved the table goes by what counts for every table, and nothing is offered to take back.
        Assert.Equal(("100%", "80%"), (Text("MachineVolumeText"), Text("PlayfieldVolumeText")));
        Assert.DoesNotContain(page.Shown<Button>(), button => button.Name is "MachineVolumeReset" or "PlayfieldVolumeReset");
        MachineSettingsWindowTests.Picture(main, "settings-tab-volume");

        // The machine is turned up past what the emulator plays, and that is saved by itself, beside what the file had.
        Named("MachineVolume").Focus();
        for (var press = 0; press < 6; press++)
        {
            main.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Ui.Pump(0.03);
        }

        Assert.Equal("130%", Text("MachineVolumeText"));
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus") == "Saved. It counts from the next time you start the table."), Text("SoundStatus"));
        Assert.Equal("[Player]\nBallTrailStrength = 0.5\nAudioSource.PinMAME.Gain = 1.3\n\n[TableOption]\nDIP___Match_feature = 1\n", File.ReadAllText(options));
        Assert.Equal("Same as all tables (100%)", page.Shown<Button>().Single(button => button.Name == "MachineVolumeReset").Content);

        // The playfield is turned down, and then the machine is given back to the volume for all tables.
        Named("PlayfieldVolume").Focus();
        main.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Ui.Pump(0.05);
        Assert.True(Ui.PumpUntil(() => File.ReadAllText(options).Contains("SoundVolume = 75", StringComparison.Ordinal)), File.ReadAllText(options));
        Ui.Click(main, page.Shown<Button>().Single(button => button.Name == "MachineVolumeReset"));
        Assert.True(Ui.PumpUntil(() => !File.ReadAllText(options).Contains("Gain", StringComparison.Ordinal)), File.ReadAllText(options));
        Assert.Equal("[Player]\nBallTrailStrength = 0.5\nSoundVolume = 75\n\n[TableOption]\nDIP___Match_feature = 1\n", File.ReadAllText(options));
        Assert.Equal("100%", Text("MachineVolumeText"));

        // While Visual Pinball runs nothing is written: it would put back what it had when the table closes.
        rig.VisualPinballRunning = true;
        Named("PlayfieldVolume").Focus();
        main.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus")?.StartsWith("Visual Pinball is running.", StringComparison.Ordinal) == true), Text("SoundStatus"));
        Assert.Contains("SoundVolume = 75", File.ReadAllText(options));
    });

    [Fact]
    public Task ATableThatWasNeverPlayedSaysWhatToDoOnTheTab() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (main, _) = Open(rig, StandInMachine.Script(withForm: true, hardware: "bally.vbs"), null);
        var tab = main.FindControl<Button>("SettingsTab")!;
        Assert.True(Ui.PumpUntil(() => tab.IsEffectivelyVisible));
        Ui.Click(main, tab);
        var page = main.FindControl<StackPanel>("SettingsPage")!;
        Assert.True(Ui.PumpUntil(() => page.ShownTexts().Any(text => text?.StartsWith("Play this table once and close it.", StringComparison.Ordinal) == true)), string.Join(" | ", page.ShownTexts()));
        Assert.Empty(main.FindControl<ContentControl>("SwitchesPart")!.Shown<Border>("setting"));

        // Its volume needs no memory of the machine's, so that is there all the same.
        Assert.Equal(2, page.Shown<Slider>().Count);
    });
}
