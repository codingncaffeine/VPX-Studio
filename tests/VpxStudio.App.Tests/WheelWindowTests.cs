using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SkiaSharp;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class WheelWindowTests
{
    private static string Name(int number) => $"Sample Table {number:0000} ({(number % 2 == 0 ? "Northwind" : "Eastwick")} {1970 + number})";

    /// <summary>A picture of one color with a stripe at its left end, so that a turned one can be told.</summary>
    private static byte[] Paint(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
            using var stripe = new SKPaint { Color = SKColors.Gold };
            canvas.DrawRect(0, 0, width / 8f, height, stripe);
        }

        return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static WheelWindow Open(Rig rig, int tables)
    {
        for (var number = 1; number <= tables; number++)
        {
            if (number % 10 != 0)
            {
                rig.AddTable($"table {number}", Name(number) + ".vpx", "Sub Table_Init\r\nEnd Sub\r\n");
            }
        }

        var main = rig.OpenMain();
        WheelWindow? opened = null;
        rig.Services.OpenWheel = startAt => opened = Ui.Show(new WheelWindow { DataContext = new WheelViewModel(rig.Services, startAt) { Settling = TimeSpan.Zero }, Width = 1600, Height = 900 });
        Assert.True(Ui.PumpUntil(() => rig.Services.Library.GameCount > 0 && ((MainViewModel)main.DataContext!).Rows.Count > 0));
        Ui.Click(main, main.FindControl<Button>("WheelButton")!);
        Assert.True(Ui.PumpUntil(() => opened is not null));
        Ui.Pump(0.3);
        return opened!;
    }

    private static string? Title(WheelWindow window) => window.FindControl<TextBlock>("WheelTitle")!.Text;

    private static void Key(WheelWindow window, Avalonia.Input.Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        if (window.IsVisible)
        {
            window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        }

        Ui.Pump(0.05);
    }

    [Fact]
    public Task TheKeyboardTurnsTheWheelAndPlaysTheTableInTheMiddle() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, 24);
        var model = (WheelViewModel)window.DataContext!;
        Assert.Equal(22, model.Items.Count);
        Assert.Equal("Sample Table 0001", Title(window));
        MachineSettingsWindowTests.Picture(window, "wheel-plain");

        Key(window, Avalonia.Input.Key.Right);
        Key(window, Avalonia.Input.Key.RightShift);
        Assert.Equal("Sample Table 0003", Title(window));

        // It goes round at the ends, and only the tables in sight exist.
        Key(window, Avalonia.Input.Key.Home);
        Key(window, Avalonia.Input.Key.Left);
        Assert.Equal("Sample Table 0024", Title(window));
        Ui.Pump(0.4);
        Assert.Equal(11, window.All<Border>("nameplate").Count());

        Key(window, Avalonia.Input.Key.Enter);
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.EndsWith(Name(24) + ".vpx", rig.Played[0].Table, StringComparison.Ordinal);
        Assert.True(window.FindControl<Border>("PlayingCover")!.IsVisible);

        // Nothing moves while the game has the keyboard.
        Key(window, Avalonia.Input.Key.Right);
        Assert.Equal("Sample Table 0024", Title(window));
        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => !window.FindControl<Border>("PlayingCover")!.IsVisible));

        var closed = false;
        window.Closed += (_, _) => closed = true;
        Key(window, Avalonia.Input.Key.Escape);
        Assert.True(closed);
    });

    [Fact]
    public Task AControllerTurnsTheWheelAndGoesToTheGameWhileOneRuns() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Controllers.Plugged.Add(StandInPad.Gamepad());
        var window = Open(rig, 24);
        var model = (WheelViewModel)window.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.ControllerName == "Sample Pad"));
        Assert.Equal(["D-pad", "A", "Y", "B"], window.All<Border>("key").Select(key => ((TextBlock)key.Child!).Text));

        rig.Controllers.Press(StandInPad.Id, 0x101);
        Ui.Pump(0.1);
        Assert.Equal(1, model.SelectedIndex);

        // Held down, it keeps turning until it is let go.
        rig.Controllers.Move(StandInPad.Id, 0x101, 1);
        Assert.True(Ui.PumpUntil(() => model.SelectedIndex >= 4));
        rig.Controllers.Move(StandInPad.Id, 0x101, 0);
        Ui.Pump(0.1);
        var stopped = model.SelectedIndex;
        Ui.Pump(0.6);
        Assert.Equal(stopped, model.SelectedIndex);

        rig.Controllers.Press(StandInPad.Id, 0);
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        Assert.True(rig.Controllers.Disposed);
        rig.Controllers.Press(StandInPad.Id, 0x101);
        Ui.Pump(0.1);
        Assert.Equal(stopped, model.SelectedIndex);

        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => !model.IsPlaying));
        Ui.Pump(0.2);
        rig.Controllers.Press(StandInPad.Id, 0x100);
        Assert.True(Ui.PumpUntil(() => model.SelectedIndex == stopped - 1));

        var closed = false;
        window.Closed += (_, _) => closed = true;
        rig.Controllers.Press(StandInPad.Id, 1);
        Assert.True(Ui.PumpUntil(() => closed));
    });

    [Fact]
    public Task TheMouseTurnsToAWheelAndPlaysTheMiddleOne() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, 24);
        var model = (WheelViewModel)window.DataContext!;
        Border Plate(string name) => window.Shown<Border>("nameplate").Single(plate => ((TextBlock)plate.Child!).Text == name);

        Ui.Click(window, Plate("Sample Table 0002"));
        Assert.True(Ui.PumpUntil(() => model.SelectedIndex == 1));
        Assert.Empty(rig.Played);
        Ui.Pump(0.4);
        Ui.Click(window, Plate("Sample Table 0002"));
        Assert.True(Ui.PumpUntil(() => rig.Played.Count == 1));
        rig.Playing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => !model.IsPlaying));
    });

    [Fact]
    public Task PicturesAreDownloadedWhenAskedForAndShown() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var wheel = Paint(300, 300, SKColors.SteelBlue);
        var side = Paint(640, 360, SKColors.SeaGreen);
        rig.Host.Answer = uri => uri.Host != "art.example" ? null
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(uri.AbsolutePath.Contains("wheel", StringComparison.Ordinal) ? wheel : side) };
        var index = new StringBuilder("{");
        for (var number = 1; number <= 23; number++)
        {
            index.Append(number > 1 ? "," : "").Append($$""" "g{{number}}": { "1k": { "table": "https://art.example/{{number}}/table.png", "bg": "https://art.example/{{number}}/bg.png" }, "wheel": "https://art.example/{{number}}/wheel.png" } """);
        }

        index.Append('}');
        rig.Services.LoadMedia = cancel => MediaIndex.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(index.ToString())), cancel);
        var window = Open(rig, 24);
        var model = (WheelViewModel)window.DataContext!;
        Assert.True(Ui.PumpUntil(() => window.ShownTexts().Contains("Get pictures for 22 tables")));

        // Nothing is written beside the tables before it is asked for.
        Assert.DoesNotContain(rig.Installed(), file => file.Contains("medias", StringComparison.Ordinal));
        Key(window, Avalonia.Input.Key.F5);

        Assert.True(Ui.PumpUntil(() => model.Status == "21 tables have new pictures. 1 table has no wheel to download.", 20), model.Status);
        Assert.Contains($"table 1/medias/(Wheel) {Name(1)}.png", rig.Installed());
        Assert.Equal(63, rig.Installed().Count(file => file.Contains("medias", StringComparison.Ordinal)));
        Assert.True(Ui.PumpUntil(() => model is { Selected.Wheel: not null, Backglass: not null, Playfield: not null }));

        // The one no source has a wheel for is not offered again.
        Assert.True(Ui.PumpUntil(() => !window.FindControl<Button>("PicturesHint")!.IsVisible));
        Ui.Pump(0.3);

        // A playfield lies on its side in the file and stands upright here.
        Assert.Equal(90, model.PlayfieldAngle);
        var shown = window.FindControl<LayoutTransformControl>("PlayfieldTurner")!.Bounds;
        Assert.True(shown.Height > shown.Width && shown.Height > 300, shown.ToString());
        MachineSettingsWindowTests.Picture(window, "wheel-art");

        // On every shape of screen the table stands in the middle, all of it to be seen but for the edge behind the wheel.
        foreach (var (width, height, name) in new[] { (1600, 900, "usual"), (1280, 720, "small"), (2580, 1080, "wide"), (1080, 1920, "tall") })
        {
            (window.Width, window.Height) = (width, height);
            Ui.Pump(0.3);
            MachineSettingsWindowTests.Picture(window, "wheel-" + name);
            Rect PlaceOf(Control control) =>
                new(control.TranslatePoint(default, window)!.Value, control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), window)!.Value);
            var place = PlaceOf(window.FindControl<LayoutTransformControl>("PlayfieldTurner")!);
            Assert.InRange(place.Center.X, (width / 2) - 3, (width / 2) + 3);
            Assert.True(place.Top >= 0 && place.Height > height * 0.35, $"{name}: {place}");
            var words = PlaceOf(window.FindControl<TextBlock>("WheelTitle")!);
            Assert.False(words.Intersects(place), $"{name}: {words} {place}");
            Assert.True(words.Left >= 0 && words.Right <= width, $"{name}: {words}");
        }
    });

    [Fact]
    public Task WithoutTablesTheViewSaysSo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)));
        var window = Ui.Show(new WheelWindow { DataContext = new WheelViewModel(rig.Services), Width = 1280, Height = 720 });
        Assert.Contains("There are no tables on this computer yet", window.ShownTexts());
        foreach (var key in new[] { Avalonia.Input.Key.Right, Avalonia.Input.Key.Enter, Avalonia.Input.Key.S, Avalonia.Input.Key.End })
        {
            Key(window, key);
        }

        Assert.Empty(rig.Played);
    });

    [Fact]
    public void APictureOnItsSideIsTurnedByHalfATurnAndAnUprightOneIsNot()
    {
        using var turned = SKBitmap.Decode(PictureTurner.HalfTurn(Paint(640, 360, SKColors.SeaGreen)));
        Assert.Equal((640, 360), (turned.Width, turned.Height));
        Assert.Equal((SKColors.SeaGreen, SKColors.Gold), (turned.GetPixel(5, 100), turned.GetPixel(634, 100)));

        var upright = Paint(360, 640, SKColors.SeaGreen);
        Assert.Same(upright, PictureTurner.HalfTurn(upright));
        Assert.Null(PictureTurner.HalfTurn([1, 2, 3]));
    }
}
