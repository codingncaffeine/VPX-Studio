using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Controls;

namespace VpxStudio.App.Tests;

public sealed class RecordingWindowTests
{
    [Fact]
    public Task ThePlayerChoosesAKeyAndWhereRecordingsGo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Services.FindRecorder = () => "/somewhere";
        var window = rig.OpenSettings();
        window.FindControl<TabControl>("Tabs")!.SelectedItem = window.FindControl<TabItem>("RecordingTab");
        Ui.Pump(0.1);
        var button = window.FindControl<Button>("RecordingKeyButton")!;
        Assert.Equal("Choose a key", button.Content);

        // Esc leaves things as they were.
        Ui.Click(window, button);
        Assert.Equal("Press a key, or Esc to cancel", button.Content);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal("Choose a key", button.Content);

        Ui.Click(window, button);
        window.KeyPress(Key.F9, RawInputModifiers.None, PhysicalKey.F9, null);
        Assert.Equal("F9", button.Content);
        Assert.True(Ui.PumpUntil(() => rig.Services.Settings.Read(settings => settings.RecordingKey) == 66));

        // Other keys are not taken once one is chosen.
        window.KeyPress(Key.F8, RawInputModifiers.None, PhysicalKey.F8, null);
        Assert.Equal("F9", button.Content);

        if (Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_RECORDING") is { Length: > 0 } shots)
        {
            Ui.Pump(0.2);
            window.CaptureRenderedFrame()?.Save(Path.Combine(shots, "recording.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        window.FindControl<TextBox>("RecordingFolderBox")!.Text = "/videos";
        window.FindControl<ComboBox>("RecordingSizeBox")!.SelectedIndex = 2;
        Assert.True(Ui.PumpUntil(() => rig.Services.RecordingFolder == "/videos" && rig.Services.Settings.Read(settings => settings.RecordingLines) == 1080));

        Ui.Click(window, window.FindControl<Button>("RecordingKeyRemove")!);
        Assert.True(Ui.PumpUntil(() => rig.Services.Settings.Read(settings => settings.RecordingKey) is null));
        Assert.Equal("Choose a key", button.Content);
    });

    [Fact]
    public Task WhereGamesCannotBeRecordedThereIsNoTabForIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Services.FindRecorder = () => null;
        Assert.False(rig.OpenSettings().FindControl<TabItem>("RecordingTab")!.IsVisible);
    });

    /// <summary>Plays the one table there is, and gives what Visual Pinball was started with.</summary>
    private static IReadOnlyDictionary<string, string>? Play(int? key)
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        rig.Services.FindRecorder = () => "/somewhere";
        rig.Services.Settings.Update(settings => settings.RecordingKey = key);
        IReadOnlyDictionary<string, string>? given = null;
        var isStarted = false;
        var window = rig.OpenMain();
        rig.Services.PlayTable = (_, _, _, variables) =>
        {
            (given, isStarted) = (variables, true);
            return Task.FromResult(0);
        };
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => isStarted && detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
        return given;
    }

    [Fact]
    public Task VisualPinballIsLeftAloneUntilAKeyIsChosen() => Ui.Run(() =>
    {
        Assert.Null(Play(null));
        if (!OperatingSystem.IsWindows())
        {
            Assert.StartsWith("/somewhere", Play(66)!["VK_ADD_LAYER_PATH"]);
        }
    });

    [Theory]
    [InlineData(PhysicalKey.A, "A")]
    [InlineData(PhysicalKey.Z, "Z")]
    [InlineData(PhysicalKey.Digit0, "0")]
    [InlineData(PhysicalKey.Digit1, "1")]
    [InlineData(PhysicalKey.Digit9, "9")]
    [InlineData(PhysicalKey.F1, "F1")]
    [InlineData(PhysicalKey.F12, "F12")]
    [InlineData(PhysicalKey.NumPad0, "Keypad 0")]
    [InlineData(PhysicalKey.NumPad1, "Keypad 1")]
    [InlineData(PhysicalKey.NumPad9, "Keypad 9")]
    [InlineData(PhysicalKey.ArrowUp, "Up")]
    [InlineData(PhysicalKey.ScrollLock, "Scroll Lock")]
    [InlineData(PhysicalKey.ControlRight, "Right Ctrl")]
    public void AKeyHasTheNumberThatVisualPinballKnowsItBy(PhysicalKey key, string name) =>
        Assert.Equal(name, KeyNames.Of(RecordingSettingsViewModel.NumberOf(key)!.Value));
}
