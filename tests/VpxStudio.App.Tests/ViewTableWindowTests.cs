using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The page that gives the whole window to one table.</summary>
public sealed class ViewTableWindowTests
{
    private static Grid Page(MainWindow window) => window.FindControl<Grid>("TablePage")!;

    private static Panel Large(MainWindow window) => window.FindControl<Panel>("PictureView")!;

    private static Rect Place(MainWindow window, Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    private static void Press(MainWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Ui.Pump(0.1);
    }

    [Fact]
    public Task TheTableHasTheWholeWindowAndGoingBackFindsTheListAsItWas() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(200)));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0));
        var grid = window.FindControl<ScrollViewer>("GridScroll")!;
        grid.Offset = new Vector(0, 1900);
        Ui.Pump(0.2);
        var place = grid.Offset;
        Assert.True(place.Y > 1500);
        var card = BrowseWindowTests.Cards(window).Where(card => Place(window, card).Center.Y is > 250 and < 700).ElementAt(2);
        var name = ((GameCard)card.DataContext!).Name;

        Ui.Click(window, card);
        Assert.True(Page(window).IsVisible);
        Assert.Equal(window.Bounds.Size, Page(window).Bounds.Size);
        Assert.Equal(name, window.FindControl<TextBlock>("DetailTitle")!.Text);

        // Every way back ends at the same place, with the keyboard on the table that was looked at.
        Action[] ways =
        [
            () => Ui.Click(window, window.FindControl<Button>("BackButton")!),
            () => Press(window, PhysicalKey.Escape),
            () => Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt),
            () =>
            {
                window.MouseDown(new Point(900, 500), MouseButton.XButton1);
                window.MouseUp(new Point(900, 500), MouseButton.XButton1);
                Ui.Pump(0.1);
            },
        ];
        foreach (var way in ways)
        {
            ((MainViewModel)window.DataContext!).IsViewing = true;
            Ui.Pump(0.05);
            Assert.True(window.FindControl<Button>("BackButton")!.IsFocused);
            way();
            Assert.False(Page(window).IsVisible);
            Assert.Equal(place, grid.Offset);
            Assert.True(card.IsFocused);
        }

        // Enter opens the table the keyboard is on, and Tab stays on the page.
        Press(window, PhysicalKey.Enter);
        Assert.True(Page(window).IsVisible);
        for (var step = 0; step < 12; step++)
        {
            Press(window, PhysicalKey.Tab);
            Assert.False(grid.IsKeyboardFocusWithin || window.FindControl<TextBox>("SearchBox")!.IsFocused, $"Tab {step + 1} left the page.");
        }
    });

    [Fact]
    public Task ThePictureFillsTheHeightAndCanHaveTheWholeWindow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Pictured()));
        var window = rig.OpenMain();
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        var picture = window.FindControl<Image>("DetailPreview")!;
        Assert.True(Ui.PumpUntil(() => picture.Source is not null && picture.Bounds.Height > 500), $"The picture is {picture.Bounds.Height} high.");
        Assert.Equal(90.0 / 160, picture.Bounds.Width / picture.Bounds.Height, 2);
        Assert.InRange(Place(window, picture).Bottom, 600, window.Bounds.Height);

        // Both versions of the table and its backglass, in that order.
        var caption = window.FindControl<TextBlock>("PictureCaption")!;
        Assert.Equal("Table 2.0 by quillmaker", caption.Text);
        var small = Page(window).Shown<Button>("thumb");
        Assert.Equal(3, small.Count);
        Ui.Click(window, small[2]);
        Assert.Equal("Backglass 1.0", caption.Text);
        Assert.Equal([false, false, true], small.Select(button => button.Classes.Contains("current")));

        Ui.Click(window, window.FindControl<Button>("PictureButton")!);
        Assert.True(Large(window).IsVisible);
        Assert.True(Ui.PumpUntil(() => window.FindControl<Image>("LargePicture")!.Bounds.Height > 780));
        Press(window, PhysicalKey.ArrowRight);
        Assert.Equal("Table 2.0 by quillmaker", caption.Text);
        Press(window, PhysicalKey.ArrowLeft);
        Press(window, PhysicalKey.ArrowLeft);
        Assert.Equal("Table 1.0", caption.Text);
        Ui.Click(window, window.FindControl<Button>("NextPicture")!);
        Assert.Equal("Backglass 1.0", caption.Text);
        Assert.True(Large(window).IsVisible);

        // Escape goes back one step at a time; a click beside the picture puts it away as well.
        Press(window, PhysicalKey.Escape);
        Assert.False(Large(window).IsVisible);
        Assert.True(Page(window).IsVisible);
        Ui.Click(window, window.FindControl<Button>("PictureButton")!);
        window.MouseDown(new Point(300, 120), MouseButton.Left);
        window.MouseUp(new Point(300, 120), MouseButton.Left);
        Ui.Pump(0.1);
        Assert.False(Large(window).IsVisible);
        Assert.True(Page(window).IsVisible);
    });

    [Fact]
    public Task TheColumnsStandSideBySideWhenThereIsRoom() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", StandInMachine.Script());
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Any(card => card.Shown<Border>("badge").Count == 1)));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        TextBlock Heading(string text) => detail.Shown<TextBlock>("section").Single(heading => heading.Text == text);

        // The player's own table comes first and has the whole width. What is known and what can be had are side by side under it.
        Assert.True(Place(window, Heading("ABOUT THIS GAME")).Y > Place(window, Heading("ON THIS COMPUTER")).Bottom);
        Assert.Equal(Place(window, Heading("ABOUT THIS GAME")).Y, Place(window, Heading("TABLES")).Y, 1.0);
        Assert.True(Place(window, Heading("TABLES")).X > Place(window, Heading("ABOUT THIS GAME")).Right);

        // At the smallest size the window can have, they are below each other and nothing is cut off.
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.3);
        Assert.Equal(Place(window, Heading("ABOUT THIS GAME")).X, Place(window, Heading("TABLES")).X, 1.0);
        Assert.True(Place(window, Heading("TABLES")).Y > Place(window, Heading("ABOUT THIS GAME")).Y);
        Assert.All(detail.Shown<Button>("link"), button => Assert.InRange(Place(window, button).Right, 0, window.Bounds.Width));

        // A table the player doesn't have leaves no empty column.
        (window.Width, window.Height) = (1360, 860);
        Ui.Pump(0.2);
        Ui.Click(window, BrowseWindowTests.Card(window, 4));
        Assert.Equal(Place(window, detail).X + 28, Place(window, Heading("TABLES")).X, 1.0);
    });

    private static GameCatalog Pictured()
    {
        const string json = """
            [ { "id": "p1", "name": "Pictured Table", "manufacturer": "Eastwick", "year": 1984, "type": "SS", "updatedAt": 1,
                "tableFiles": [
                  { "id": "a", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "imgUrl": "https://pictures.example/a.png" },
                  { "id": "b", "version": "2.0", "tableFormat": "VPX", "authors": ["quillmaker"], "updatedAt": 2, "imgUrl": "https://pictures.example/b.png" } ],
                "b2sFiles": [ { "id": "c", "version": "1.0", "updatedAt": 1, "imgUrl": "https://pictures.example/c.png" }, { "id": "d", "updatedAt": 1, "imgUrl": "https://pictures.example/a.png" } ] } ]
            """;
        return GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json))).GetAwaiter().GetResult();
    }
}
