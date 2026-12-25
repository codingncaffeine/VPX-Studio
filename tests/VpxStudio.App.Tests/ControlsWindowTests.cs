using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The window that gives a controller's buttons something to do.</summary>
public sealed class ControlsWindowTests
{
    private const string Settings = "[Input]\nDevices = Key\nMapping.LeftFlipper = \nMapping.LeftStagedFlipper = \nMapping.Start = \n";

    private static ControlsWindow Open(Rig rig, string? settings = Settings)
    {
        if (settings is not null)
        {
            rig.ControlsFile = Path.Combine(Directory.CreateDirectory(Path.Combine(rig.Tables, "..", "vp-settings")).FullName, "VPinballX.ini");
            File.WriteAllText(rig.ControlsFile, settings);
        }

        var model = new ControlsViewModel(rig.Services);
        var window = Ui.Show(new ControlsWindow { DataContext = model });
        Ui.Wait(model.LoadAsync());
        Ui.Pump(0.2);
        return window;
    }

    private static Button Part(Window window, string name) => window.All<Button>("part").First(button => button.All<TextBlock>("name").Any(text => text.Text == name));

    private static string Assigned(Window window, string name) => Part(window, name).All<TextBlock>("button").Single().Text ?? "";

    private static string Line(Rig rig, string key) => File.ReadAllLines(rig.ControlsFile!).First(line => line.StartsWith(key + " =", StringComparison.Ordinal))[(key.Length + 2)..].Trim();

    [Fact]
    public Task AClickOnAPartAndAPressGiveItAButtonBesideItsKey() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        var window = Open(rig);
        Assert.True(rig.Controllers.Started);
        Assert.Contains("No controller is connected. Plug one in, or turn it on, and it shows up here.", window.ShownTexts());
        Assert.False(window.FindControl<Button>("Save")!.IsEffectivelyEnabled);

        // Without a controller a part can be looked at, and nothing is waited for.
        Ui.Click(window, Part(window, "Left flipper"));
        Assert.Contains("Keyboard: Left Shift", window.ShownTexts());
        Assert.Contains("Connect a controller to add a button.", window.ShownTexts());
        Assert.False(window.FindControl<Border>("Waiting")!.IsVisible);

        // Plugged in while the window is open, it is there by its name.
        rig.Controllers.Plug(StandInPad.Gamepad(), StandInPad.Plain());
        Ui.Pump(0.1);
        Assert.Equal(["Sample Pad", "Sample Buttons"], window.Shown<TextBlock>("controller").Select(text => text.Text));
        Assert.False(window.FindControl<TextBlock>("NoController")!.IsEffectivelyVisible);
        rig.Controllers.Move(StandInPad.Id, 0x202, -1);

        // One click, one press.
        Ui.Click(window, Part(window, "Left flipper"));
        Assert.True(window.FindControl<Border>("Waiting")!.IsVisible);
        rig.Controllers.Move(StandInPad.Id, 0x202, -0.9f);
        Ui.Pump(0.1);
        Assert.True(window.FindControl<Border>("Waiting")!.IsVisible);
        rig.Controllers.Move(StandInPad.Id, 0x202, 0.4f);
        Ui.Pump(0.1);
        Assert.False(window.FindControl<Border>("Waiting")!.IsVisible);
        Assert.Equal("Left trigger", Assigned(window, "Left flipper"));
        Assert.Equal("Left trigger", Assigned(window, "Left flipper, second stage"));
        Assert.Contains("Keyboard: Left Shift", window.ShownTexts());

        // The part lights up while its button is held, on the picture and in the list.
        Assert.Contains("held", Part(window, "Left flipper").Classes);
        rig.Controllers.Move(StandInPad.Id, 0x202, -1);
        Ui.Pump(0.1);
        Assert.DoesNotContain("held", Part(window, "Left flipper").Classes);

        // A second controller's button joins it; the same button elsewhere is pointed out.
        Ui.Click(window, window.FindControl<Button>("AddButton")!);
        rig.Controllers.Press(StandInPad.PlainId, 1);
        Ui.Pump(0.1);
        Assert.Equal("Left trigger, Button 2", Assigned(window, "Left flipper"));
        Ui.Click(window, Part(window, "Start"));
        rig.Controllers.Press(StandInPad.PlainId, 1);
        Ui.Pump(0.1);
        Assert.Equal("The same button is also used for: Left flipper, Left flipper, second stage.", window.FindControl<TextBlock>("SharedNote")!.Text);
        Ui.Click(window, window.Shown<Button>("remove").Single());
        Assert.Equal("", Assigned(window, "Start"));

        // Esc stops waiting, and a press after that changes nothing.
        Ui.Click(window, Part(window, "Coin"));
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        rig.Controllers.Press(StandInPad.Id, 0);
        Ui.Pump(0.1);
        Assert.Equal("", Assigned(window, "Coin"));

        Assert.Equal(Settings, File.ReadAllText(rig.ControlsFile!));
        Ui.Click(window, window.FindControl<Button>("Save")!);
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("Status")!.Text == "Saved. Your controller works the next time you start a table."), window.FindControl<TextBlock>("Status")!.Text);
        Assert.Equal($"Key;225 | {StandInPad.Id};514;o;-0.300000 | {StandInPad.PlainId};1", Line(rig, "Mapping.LeftFlipper"));
        Assert.Equal("", Line(rig, "Mapping.Start"));
        window.Close();
        Assert.True(rig.Controllers.Disposed);
    });

    [Fact]
    public Task TheUsualLayoutIsOnePressAndUnplugsWithItsNames() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        rig.Controllers.Plugged.AddRange([StandInPad.Gamepad(), StandInPad.Plain()]);
        var window = Open(rig);

        // Only the gamepad has one.
        Ui.Click(window, window.Shown<Button>("usual").Single());
        Assert.Equal(["Left trigger", "A", "B", "Y"], new[] { "Left flipper", "Plunger", "Start", "Coin" }.Select(name => Assigned(window, name)));
        Assert.True(window.Shown<CheckBox>("plunger").Single().IsChecked);
        Assert.True(window.Shown<CheckBox>("nudge").Single().IsChecked);
        Ui.Click(window, window.Shown<CheckBox>("nudge").Single());
        Ui.Click(window, window.FindControl<Button>("Save")!);
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("Status")!.IsVisible));
        Assert.Equal("1", Line(rig, "PlungerSensorCount"));
        Assert.DoesNotContain("Nudge0", File.ReadAllText(rig.ControlsFile!), StringComparison.Ordinal);

        // Unplugged, it is still listed, with the names of its buttons.
        rig.Controllers.Plug();
        Ui.Pump(0.1);
        Assert.Equal(["Sample Pad"], window.Shown<TextBlock>("controller").Select(text => text.Text));
        Assert.Contains("Not plugged in", window.ShownTexts());
        Assert.Equal("Left trigger", Assigned(window, "Left flipper"));
        Assert.Equal("A", Assigned(window, "Plunger"));
        Ui.Click(window, window.Shown<Button>("clear").Single());
        Assert.Equal("", Assigned(window, "Plunger"));
        Assert.Empty(window.Shown<TextBlock>("controller"));
    });

    [Fact]
    public Task ChangesAreNotLostOrOverwrittenWithoutAWord() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        rig.Controllers.Plugged.Add(StandInPad.Gamepad());
        var window = Open(rig);
        Ui.Click(window, Part(window, "Start"));
        rig.Controllers.Press(StandInPad.Id, 7);
        Ui.Pump(0.1);

        // Visual Pinball writes its controls when it closes, so nothing is saved while it is open.
        rig.VisualPinballRunning = true;
        Ui.Click(window, window.FindControl<Button>("Save")!);
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("Status")!.Text?.StartsWith("Close Visual Pinball first.", StringComparison.Ordinal) == true));
        Assert.Equal(Settings, File.ReadAllText(rig.ControlsFile!));

        window.Close();
        Ui.Pump(0.1);
        Assert.True(window.IsVisible);
        Ui.Click(window, window.FindControl<Button>("KeepEditing")!);
        Assert.Equal("Start", Assigned(window, "Start"));
        window.Close();
        Ui.Pump(0.1);
        Ui.Click(window, window.FindControl<Button>("Discard")!);
        Assert.False(window.IsVisible);
        Assert.Equal(Settings, File.ReadAllText(rig.ControlsFile!));
    });

    [Fact]
    public Task WithoutASettingsFileTheWindowSaysWhatToDo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        var window = Open(rig, settings: null);
        Assert.StartsWith("Visual Pinball keeps its controls in a file that it makes the first time it runs.", window.FindControl<TextBlock>("Reason")!.Text, StringComparison.Ordinal);
        Assert.Empty(window.Shown<Button>("part"));
        Assert.False(rig.Controllers.Started);
        window.Close();

        // The button beside Settings opens the window.
        var main = rig.OpenMain();
        var opened = 0;
        rig.Services.OpenControls = () =>
        {
            opened++;
            return Task.CompletedTask;
        };
        Ui.Click(main, main.FindControl<Button>("ControlsButton")!);
        Assert.Equal(1, opened);
    });

    /// <summary>Pictures for looking at the design, taken only when VPXSTUDIO_SHOT names a folder.</summary>
    [Fact]
    public Task SavesPicturesOfTheControlsWhenAsked() => Ui.Run(() =>
    {
        var shots = Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT");
        Assert.SkipWhen(string.IsNullOrEmpty(shots), "VPXSTUDIO_SHOT names no folder.");
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        var window = Open(rig);
        BrowseWindowTests.Save(window, Path.Combine(shots!, "controls-none.png"));
        rig.Controllers.Plug(StandInPad.Gamepad("Wireless Controller"), StandInPad.Plain());
        Ui.Pump(0.1);
        Ui.Click(window, window.Shown<Button>("usual").Single());
        Ui.Click(window, Part(window, "Right flipper"));
        rig.Controllers.Move(StandInPad.Id, 0, 1);
        Ui.Pump(0.1);
        BrowseWindowTests.Save(window, Path.Combine(shots!, "controls.png"));
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.2);
        BrowseWindowTests.Save(window, Path.Combine(shots!, "controls-small.png"));
    });
}
