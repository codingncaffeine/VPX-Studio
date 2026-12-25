using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SkiaSharp;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>Going from one table's page to the next, who made it, and the user's own video on it.</summary>
public sealed class TablePageWindowTests
{
    private static string? Title(MainWindow window) => window.FindControl<TextBlock>("DetailTitle")!.Text;

    private static string? PlaceText(MainWindow window) => window.FindControl<TextBlock>("PlaceText")!.Text;

    private static string NameOf(Button card) => ((GameCard)card.DataContext!).Name;

    private static void Press(MainWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Ui.Pump(0.1);
    }

    private static MainWindow Open(Rig rig, int cards = 1)
    {
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count >= cards));
        return window;
    }

    [Fact]
    public Task ThePageStepsThroughTheGridAndGoingBackFindsTheTableThatWasOpen() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(200)));
        var window = Open(rig);
        var names = ((MainViewModel)window.DataContext!).Rows.SelectMany(row => row.Cards).Select(card => card.Name).ToList();
        var (previous, next) = (window.FindControl<Button>("PreviousTable")!, window.FindControl<Button>("NextTable")!);

        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Assert.Equal((names[0], "1 of 200"), (Title(window), PlaceText(window)));
        Assert.False(previous.IsEffectivelyEnabled);
        Press(window, PhysicalKey.ArrowLeft);
        Assert.Equal(names[0], Title(window));

        // The next page begins at its top, and the button is still under the pointer.
        var scroll = window.FindControl<ScrollViewer>("DetailScroll")!;
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.2);
        scroll.Offset = new Vector(0, 60);
        Ui.Pump(0.1);
        Assert.True(scroll.Offset.Y > 0);
        var place = next.TranslatePoint(default, window);
        Ui.Click(window, next);
        Assert.Equal((names[1], "2 of 200"), (Title(window), PlaceText(window)));
        Assert.Equal(0, scroll.Offset.Y);
        Assert.Equal(place, next.TranslatePoint(default, window));
        Assert.True(previous.IsEffectivelyEnabled);

        for (var step = 0; step < 88; step++)
        {
            Press(window, PhysicalKey.ArrowRight);
        }

        Press(window, PhysicalKey.ArrowLeft);
        Assert.Equal((names[88], "89 of 200"), (Title(window), PlaceText(window)));

        Press(window, PhysicalKey.Escape);
        Ui.Pump(0.2);
        var focused = Assert.IsType<Button>(window.FocusManager!.GetFocusedElement());
        Assert.Equal(names[88], NameOf(focused));
        Assert.InRange(focused.TranslatePoint(default, window)!.Value.Y, 0, window.Bounds.Height);
    });

    [Fact]
    public Task AnAuthorsNameLeadsToEverythingTheyMade() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Authored()));
        var window = Open(rig, 3);
        window.FindControl<TextBox>("SearchBox")!.Text = "Coral";
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));
        Ui.Click(window, BrowseWindowTests.Card(window, 0));

        // The page names who made the newest version.
        var authors = window.FindControl<ItemsControl>("AuthorNames")!;
        Assert.Equal(["quillmaker", "Ashby"], authors.Shown<Button>("author").Select(button => button.Content));

        Ui.Click(window, authors.Shown<Button>("author")[0]);
        Assert.False(window.FindControl<Grid>("TablePage")!.IsVisible);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Select(NameOf).SequenceEqual(["Blue Sample", "Coral Sample"])));
        Assert.Equal("Quillmaker1", window.FindControl<AutoCompleteBox>("AuthorBox")!.Text);
        Assert.True(string.IsNullOrEmpty(window.FindControl<TextBox>("SearchBox")!.Text));
    });

    [Fact]
    public Task TheUsersOwnVideoPlaysOnThePageWhileItIsLookedAt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Authored()));
        var table = rig.AddTable("coral", "Coral Sample (Eastwick 1980).vpx", StandInMachine.Script());
        var media = Path.Combine(Path.GetDirectoryName(table)!, "medias");
        Directory.CreateDirectory(media);
        File.WriteAllBytes(Path.Combine(media, "(Playfield) Coral Sample (Eastwick 1980).mp4"), StandInVideo.Clip);
        var window = Open(rig, 3);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Any(card => card.Shown<Border>("badge").Count == 1)));
        var caption = window.FindControl<TextBlock>("PictureCaption")!;
        StandInVideo Playing(int count)
        {
            Assert.True(Ui.PumpUntil(() => rig.Videos.Count == count && rig.Videos[^1].Started), $"{rig.Videos.Count} videos, not {count}");
            return rig.Videos[^1];
        }

        Ui.Click(window, BrowseWindowTests.Cards(window).Single(card => NameOf(card) == "Coral Sample"));
        var video = Playing(1);
        Assert.StartsWith("Table 2.0", caption.Text);

        // It takes the place of the picture once it has begun, standing upright.
        video.Show(20, 60, 210);
        Ui.Pump(0.2);
        Assert.Equal("Video of your table", caption.Text);
        Assert.False(window.FindControl<Image>("DetailPreview")!.IsEffectivelyVisible);
        var button = window.FindControl<Button>("PictureButton")!;
        Assert.True(button.Bounds.Height > button.Bounds.Width, button.Bounds.ToString());
        Assert.Equal(new SKColor(20, 60, 210), Middle(window, button));
        video.Show(200, 30, 40);
        Ui.Pump(0.2);
        Assert.Equal(new SKColor(200, 30, 40), Middle(window, button));

        // In the smallest window it is still whole and in the middle.
        var size = (window.Width, window.Height);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.3);
        var turner = window.FindControl<LayoutTransformControl>("ClipTurner")!;
        var (corner, whole) = (turner.TranslatePoint(default, button)!.Value, button.Bounds.Size);
        Assert.Equal(whole.Width / 2, corner.X + (turner.Bounds.Width / 2), 2.0);
        Assert.True(corner.Y >= -1 && corner.Y + turner.Bounds.Height <= whole.Height + 1, $"{corner} {turner.Bounds} {whole}");
        Assert.Equal(64.0 / 36, turner.Bounds.Height / turner.Bounds.Width, 0.05);
        (window.Width, window.Height) = size;
        Ui.Pump(0.2);

        // Another picture ends it, and so do the next table, a game that starts, and going back.
        Ui.Click(window, window.FindControl<Grid>("TablePage")!.Shown<Button>("thumb")[1]);
        Assert.True(Ui.PumpUntil(() => video.Disposed));
        Assert.Equal("Table 1.0", caption.Text);
        Ui.Click(window, window.FindControl<Grid>("TablePage")!.Shown<Button>("thumb")[0]);
        video = Playing(2);

        Assert.True(rig.Services.TryBeginPlaying());
        Assert.True(Ui.PumpUntil(() => video.Disposed));
        Ui.Pump(0.3);
        Assert.Equal(2, rig.Videos.Count);
        rig.Services.EndPlaying();
        video = Playing(3);

        Press(window, PhysicalKey.ArrowLeft);
        Assert.Equal("Blue Sample", Title(window));
        Assert.True(Ui.PumpUntil(() => video.Disposed));
        Press(window, PhysicalKey.ArrowRight);
        video = Playing(4);
        Press(window, PhysicalKey.Escape);
        Assert.True(Ui.PumpUntil(() => video.Disposed));
        Ui.Pump(0.3);
        Assert.Equal(4, rig.Videos.Count);
    });

    private static SKColor Middle(MainWindow window, Control part)
    {
        var at = part.TranslatePoint(new Point(part.Bounds.Width / 2, part.Bounds.Height / 2), window)!.Value;
        using var shown = window.CaptureRenderedFrame()!;
        using var pixels = shown.Lock();
        var dot = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(pixels.Address + ((int)at.Y * pixels.RowBytes) + ((int)at.X * 4), dot, 0, 4);
        return pixels.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? new SKColor(dot[2], dot[1], dot[0]) : new SKColor(dot[0], dot[1], dot[2]);
    }

    private static GameCatalog Authored()
    {
        static string Table(string id, string version, int updated, string authors) =>
            $$"""{ "id": "{{id}}", "version": "{{version}}", "tableFormat": "VPX", "updatedAt": {{updated}}, "imgUrl": "https://pictures.example/{{id}}.png", "authors": [{{authors}}] }""";
        static string Game(string id, string name, params string[] tables) =>
            $$"""{ "id": "{{id}}", "name": "{{name}}", "manufacturer": "Eastwick", "year": 1980, "updatedAt": 1, "tableFiles": [{{string.Join(",", tables)}}] }""";
        var json = "[" + string.Join(
            ",",
            Game("a", "Amber Sample", Table("a1", "1.0", 1, "\"tidewater\"")),
            Game("b", "Blue Sample", Table("b1", "1.0", 1, "\"Quillmaker1\"")),
            Game("c", "Coral Sample", Table("c1", "1.0", 1, ""), Table("c2", "2.0", 2, "\"quillmaker\", \"Ashby\""))) + "]";
        return GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json))).GetAwaiter().GetResult();
    }
}
