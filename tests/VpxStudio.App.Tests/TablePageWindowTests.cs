using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SkiaSharp;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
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
        // A button is drawn a little smaller for a moment after it is pressed.
        Assert.True(Ui.PumpUntil(() => next.TranslatePoint(default, window) == place), $"{place} {next.TranslatePoint(default, window)}");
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

    [Fact]
    public Task TheBackglassIsBehindTheTitleWhereverItsPictureIsFrom() => Ui.Run(() =>
    {
        static byte[] Painted(SKColor color)
        {
            using var bitmap = new SKBitmap(160, 90);
            bitmap.Erase(color);
            return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        }

        var (own, listed, other) = (SKColors.White, new SKColor(200, 30, 40), new SKColor(30, 170, 60));
        using var rig = new Rig(_ => GameCatalog.LoadAsync(new MemoryStream("""
            [
              { "id": "a", "name": "Amber Sample", "manufacturer": "Eastwick", "year": 1980, "type": "SS", "players": 4, "updatedAt": 1, "tableFiles": [ { "id": "a1", "tableFormat": "VPX", "updatedAt": 1, "authors": ["tidewater"] } ],
                "b2sFiles": [ { "id": "ab1", "updatedAt": 1, "imgUrl": "https://pictures.example/older.png" }, { "id": "ab2", "updatedAt": 2, "imgUrl": "https://pictures.example/listed.png" } ] },
              { "id": "b", "name": "Blue Sample", "manufacturer": "Eastwick", "year": 1981, "updatedAt": 1, "tableFiles": [ { "id": "b1", "tableFormat": "VPX", "updatedAt": 1 } ],
                "b2sFiles": [ { "id": "bb1", "updatedAt": 1, "imgUrl": "https://pictures.example/missing.png" } ] },
              { "id": "c", "name": "Coral Sample", "manufacturer": "Eastwick", "year": 1982, "updatedAt": 1, "tableFiles": [ { "id": "c1", "tableFormat": "VPX", "updatedAt": 1, "authors": ["Ashby"] } ],
                "b2sFiles": [ { "id": "cb1", "updatedAt": 1, "imgUrl": "https://pictures.example/missing.png" } ] }
            ]
            """u8.ToArray())));
        rig.Host.Answer = uri => uri.AbsolutePath switch
        {
            "/listed.png" => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Painted(listed)) },
            "/other.png" => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Painted(other)) },
            _ => null,
        };
        rig.Services.LoadMedia = cancel => MediaIndex.LoadAsync(new MemoryStream("""{ "b": { "1k": { "bg": "https://pictures.example/other.png" } } }"""u8.ToArray()), cancel);
        var window = Open(rig, 3);
        var (place, title) = (window.FindControl<Border>("BackglassPlace")!, window.FindControl<TextBlock>("DetailTitle")!);
        double Top(Control part) => part.TranslatePoint(default, window)!.Value.Y;
        SKColor Art() => Dot(window, place.TranslatePoint(new Point(place.Bounds.Width / 2, 12), window)!.Value);

        // The table list's newest one: behind the title, what the machine is, and who made the table, in that order.
        Ui.Click(window, BrowseWindowTests.Cards(window).Single(card => NameOf(card) == "Amber Sample"));
        Assert.True(place.IsVisible);
        Ui.Pump(0.05);
        var before = Top(title);
        Assert.True(Ui.PumpUntil(() => Art() == listed));
        Assert.Equal(before, Top(title), 1.0);
        var facts = window.FindControl<TextBlock>("FactsText")!;
        Assert.StartsWith("Eastwick · 1980", facts.Text);
        Assert.InRange(Top(title), Top(place) + 40, Top(place) + place.Bounds.Height);
        Assert.True(Top(title) < Top(facts) && Top(facts) < Top(window.FindControl<ItemsControl>("AuthorNames")!));

        // The user's own picture goes before the list's, as soon as there is one.
        var table = rig.AddTable("amber", "Amber Sample (Eastwick 1980).vpx", "Sub Table_Init\r\nEnd Sub\r\n");
        var media = Path.Combine(Path.GetDirectoryName(table)!, "medias");
        Directory.CreateDirectory(media);
        File.WriteAllBytes(Path.Combine(media, "(Backglass) Amber Sample (Eastwick 1980).png"), Painted(own));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => Art() == own));

        // The words can be read on the brightest picture, in the smallest window too, and all of them are on it.
        var size = (window.Width, window.Height);
        foreach (var (width, height) in new[] { size, (window.MinWidth, window.MinHeight) })
        {
            (window.Width, window.Height) = (width, height);
            Ui.Pump(0.3);
            foreach (var words in new Control[] { title, facts, window.FindControl<ItemsControl>("AuthorNames")! })
            {
                var behind = Dot(window, words.TranslatePoint(new Point(-4, 1), window)!.Value);
                Assert.True(behind.Red < 120, $"{words.Name} at {width}: {behind}");
                Assert.True(Top(words) + words.Bounds.Height <= Top(place) + place.Bounds.Height);
            }

            Assert.True(place.TranslatePoint(new Point(place.Bounds.Width, 0), window)!.Value.X <= window.Bounds.Width);
        }

        (window.Width, window.Height) = size;
        Ui.Pump(0.2);

        // The picture list steps in when the table list's can't be had. With neither, the page is as it was without one.
        Press(window, PhysicalKey.ArrowRight);
        Assert.Equal("Blue Sample", Title(window));
        Assert.True(Ui.PumpUntil(() => Art() == other));
        Press(window, PhysicalKey.ArrowRight);
        Assert.Equal("Coral Sample", Title(window));
        Assert.True(Ui.PumpUntil(() => !place.IsVisible));
        Ui.Pump(0.2);
        Assert.True(Top(title) < 120, $"{Top(title)}");
    });

    [Fact]
    public Task AnotherTableOfAGameCanBeMadeThePrimaryOne() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Authored()));
        foreach (var (version, author) in new[] { ("1.0", "tidewater"), ("2.0", "quillmaker") })
        {
            var table = rig.AddTable("coral", $"Coral Sample (Eastwick 1980) {version}.vpx", StandInMachine.Script());
            var media = Path.Combine(Path.GetDirectoryName(table)!, "medias");
            Directory.CreateDirectory(media);
            File.WriteAllBytes(Path.Combine(media, $"(Playfield) Coral Sample (Eastwick 1980) {version}.mp4"), StandInVideo.Clip);
            TableInfoFile.SetInstalled(table, new CatalogGame { Id = "c", Name = "Coral Sample" }, new CatalogFile { Id = "c" + version[..1], Version = version });
        }

        var window = Open(rig, 3);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Any(card => card.Shown<Border>("badge").Count == 1)));
        Ui.Click(window, BrowseWindowTests.Cards(window).Single(card => NameOf(card) == "Coral Sample"));
        var page = window.FindControl<Grid>("TablePage")!;
        List<string> Order() => ((MainViewModel)window.DataContext!).Selected!.Installed.Select(row => row.Name[^3..]).ToList();
        Assert.Equal(["1.0", "2.0"], Order());
        Assert.True(Ui.PumpUntil(() => rig.Videos.Count == 1));
        Assert.Contains(" 1.0.mp4", rig.Videos[0].File);

        // The second one can take the first one's place, from its card or from the list of tables.
        Assert.Single(page.Shown<Border>("primary"));
        Assert.Single(page.Shown<Button>("makeprimary"));
        Ui.Click(window, page.Shown<Button>("makeprimary")[0]);
        Assert.True(Ui.PumpUntil(() => Order() is ["2.0", "1.0"]));
        Assert.True(Ui.PumpUntil(() => rig.Videos.Count == 2 && rig.Videos[0].Disposed), $"{rig.Videos.Count}");
        Assert.Contains(" 2.0.mp4", rig.Videos[1].File);
        Assert.Equal(["quillmaker", "Ashby"], window.FindControl<ItemsControl>("AuthorNames")!.Shown<Button>("author").Select(button => button.Content));

        var back = Assert.Single(page.Shown<Button>("listprimary"));
        rig.Now = rig.Now.AddMinutes(1);
        back.BringIntoView();
        Ui.Pump(0.2);
        Ui.Click(window, back);
        Assert.True(Ui.PumpUntil(() => Order() is ["1.0", "2.0"]));
        Assert.True(Ui.PumpUntil(() => rig.Videos.Count == 3));
        Assert.Contains(" 1.0.mp4", rig.Videos[2].File);
    });

    private static SKColor Middle(MainWindow window, Control part) =>
        Dot(window, part.TranslatePoint(new Point(part.Bounds.Width / 2, part.Bounds.Height / 2), window)!.Value);

    private static SKColor Dot(MainWindow window, Point at)
    {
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
