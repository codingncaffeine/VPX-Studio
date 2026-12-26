using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class LastGameWindowTests
{
    private const string TableName = "Sample Table 0003 (Eastwick 1973)";

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>A table with a machine's memory beside it. Each play leaves the next of these behind.</summary>
    private static void AddMachine(Rig rig, params byte[][] left)
    {
        var table = rig.AddTable("third", TableName + ".vpx", StandInMachine.Script());
        StandInMachine.WriteMaps(rig.Program);
        var memory = Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "nvram", StandInMachine.Rom + ".nv");
        Directory.CreateDirectory(Path.GetDirectoryName(memory)!);
        File.WriteAllBytes(memory, StandInMachine.Memory());
        var plays = new Queue<byte[]>(left);
        rig.Services.PlayTable = (_, _) =>
        {
            File.WriteAllBytes(memory, plays.Dequeue());
            return Task.FromResult(0);
        };
    }

    [Fact]
    public Task ThePageShowsTheScoreAfterAGameAndTheNextOneIsHeldAgainstIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig, StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(234567, 2, lanes: 5, over: false));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Empty(detail.Shown<Border>("lastgame"));

        void Play()
        {
            Ui.Click(window, detail.Shown<Button>("launch").Single());
            Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
            Ui.Pump(0.1);
        }

        Play();
        var texts = detail.ShownTexts();
        Assert.Contains(Number(1234560), texts);
        Assert.Contains("This is your first score on this table.", texts);
        Assert.Contains("Wozzle lanes: 3", texts);

        // The table was only opened this time, so there is nothing to show.
        Play();
        Assert.Empty(detail.Shown<Border>("lastgame"));

        Play();
        texts = detail.ShownTexts();
        Assert.Contains(Number(2345670), texts);
        Assert.Contains($"New personal best! It was {Number(1234560)}.", texts);
        Assert.Contains("You left before the game was over.", texts);
        MachineSettingsWindowTests.Picture(window, "last-game-page");

        Ui.Click(window, detail.Shown<Button>("putaway").Single());
        Ui.Pump(0.1);
        Assert.Empty(detail.Shown<Border>("lastgame"));
    });

    [Fact]
    public Task TheWheelShowsTheScoreUntilTheNextButton() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var main = rig.OpenMain();
        AddMachine(rig, StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(200000, 3));
        rig.AddTable("fourth", "Sample Table 0004 (Eastwick 1974).vpx");
        Ui.Wait(((MainViewModel)main.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => rig.Services.Library.GameCount == 2));
        var model = new WheelViewModel(rig.Services) { Settling = TimeSpan.Zero };
        var wheel = Ui.Show(new WheelWindow { DataContext = model, Width = 1600, Height = 900 });
        var card = wheel.FindControl<Border>("WheelLastGame")!;
        void Press(Key key)
        {
            wheel.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Ui.Pump(0.1);
        }

        Press(Key.Home);
        Assert.False(card.IsVisible);
        Press(Key.Enter);
        Assert.True(Ui.PumpUntil(() => card.IsEffectivelyVisible));
        Assert.Contains(Number(1234560), wheel.ShownTexts());
        MachineSettingsWindowTests.Picture(wheel, "last-game-wheel");

        // The first press of the close button puts the card away, and the wheel stays.
        Press(Key.Escape);
        Assert.False(card.IsVisible);
        Assert.True(wheel.IsVisible);

        Press(Key.Enter);
        Assert.True(Ui.PumpUntil(() => card.IsEffectivelyVisible));
        Assert.Contains("You played 2 games. The machine only keeps the score of the last one.", wheel.ShownTexts());
        Press(Key.Right);
        Assert.False(card.IsVisible);
        Press(Key.Escape);
        Assert.False(wheel.IsVisible);
    });
}
