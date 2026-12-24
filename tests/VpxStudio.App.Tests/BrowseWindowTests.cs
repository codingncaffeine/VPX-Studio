using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Net;

namespace VpxStudio.App.Tests;

public sealed class BrowseWindowTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-uitest-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A picture host: every address is the same small picture, except those with "missing" in them.</summary>
    private sealed class PictureHost(byte[] png) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(request.RequestUri!.AbsolutePath.Contains("missing", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) });
        }
    }

    /// <summary>A made-up catalog: "Sample Table 0001" and so on, each with one table file and one ROM.</summary>
    private static GameCatalog Catalog(int games)
    {
        var json = new StringBuilder("[");
        for (var i = 1; i <= games; i++)
        {
            var picture = i == 2 ? "missing" : "table";
            json.Append(i > 1 ? "," : "").Append($$"""
                {
                  "id": "g{{i}}", "name": "Sample Table {{i:0000}}", "manufacturer": "{{(i % 2 == 0 ? "Northwind" : "Eastwick")}}",
                  "year": {{1970 + (i % 50)}}, "type": "SS", "players": 4, "designers": ["Ada Fields"], "updatedAt": 1,
                  "tableFiles": [ { "id": "t{{i}}", "version": "1.{{i}}", "tableFormat": "VPX", "authors": ["quillmaker"],
                    "updatedAt": 1767225600000, "features": ["VR"], "imgUrl": "https://pictures.example/{{picture}}/{{i}}.png",
                    "urls": [ { "url": "https://tables.example/files/{{i}}" } ] } ],
                  "romFiles": [ { "id": "r{{i}}", "version": "sample_{{i}}", "updatedAt": 1, "urls": [ { "url": "ftp://roms.example/{{i}}" } ] } ]
                }
                """);
        }

        json.Append(']');
        return GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json.ToString()))).GetAwaiter().GetResult();
    }

    private static byte[] Picture()
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(90, 160));
        using (var context = bitmap.CreateDrawingContext())
        {
            context.FillRectangle(Brushes.SteelBlue, new Rect(0, 0, 90, 160));
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }

    private (MainWindow Window, MainViewModel ViewModel, PictureHost Host, List<Uri> OpenedLinks) Open(
        Func<CancellationToken, Task<GameCatalog>> load)
    {
        var host = new PictureHost(Picture());
        var thumbnails = new Thumbnails(new ImageCache(new HttpClient(host), Path.Combine(_root, "previews")));
        var viewModel = new MainViewModel(load, thumbnails);
        var window = Ui.Show(new MainWindow { DataContext = viewModel, Width = 1360, Height = 860 });
        var opened = new List<Uri>();
        viewModel.OpenLink = uri =>
        {
            opened.Add(uri);
            return Task.CompletedTask;
        };
        _ = viewModel.LoadAsync();
        return (window, viewModel, host, opened);
    }

    private static List<Button> Cards(MainWindow window) => window.All<Button>("card").ToList();

    private static string Text(MainWindow window, string name) => window.FindControl<TextBlock>(name)!.Text ?? "";

    [Fact]
    public Task TheGridShowsTheTablesWithTheirPicturesAndOnlyBuildsWhatIsOnScreen() => Ui.Run(() =>
    {
        var (window, viewModel, host, _) = Open(_ => Task.FromResult(Catalog(600)));

        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0), "No cards appeared.");
        Assert.Equal("600 tables", Text(window, "ResultCount"));
        Assert.False(window.FindControl<TextBlock>("LoadingText")!.IsVisible);

        // 1360 wide, less the 400 wide detail pane and the grid's padding, fits five cards to a row.
        Assert.Equal(120, viewModel.Rows.Count);
        var cards = Cards(window);
        Assert.Equal("Sample Table 0001", cards[0].All<TextBlock>().First(text => text.FontSize == 13 && text.IsVisible).Text);
        Assert.InRange(cards.Count, 10, 40);

        // The cards on screen get their pictures; the hundreds below them are not fetched.
        Assert.True(Ui.PumpUntil(() => cards[0].All<Image>().Single().Source is not null), "The first card has no picture.");
        Assert.InRange(host.Requests, 10, 60);

        // The one game whose picture cannot be had shows its name in the picture's place.
        Assert.True(Ui.PumpUntil(() => cards[1].All<TextBlock>().First().IsVisible), "The card without a picture shows no name.");
        Assert.Null(cards[1].All<Image>().Single().Source);
    });

    [Fact]
    public Task TypingInTheSearchBoxNarrowsTheGrid() => Ui.Run(() =>
    {
        var (window, _, _, _) = Open(_ => Task.FromResult(Catalog(200)));
        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0));

        var search = window.FindControl<TextBox>("SearchBox")!;
        Assert.True(search.IsFocused, "The search box is not focused when the window opens.");

        window.KeyTextInput("table 0042");
        Assert.True(Ui.PumpUntil(() => Text(window, "ResultCount") == "1 table"), Text(window, "ResultCount"));
        Assert.True(Ui.PumpUntil(() => Cards(window).Count == 1));

        search.Text = "northwind 1972";
        Assert.True(Ui.PumpUntil(() => Text(window, "ResultCount") == "4 tables"), Text(window, "ResultCount"));

        search.Text = "zebra";
        Assert.True(Ui.PumpUntil(() => Text(window, "ResultCount") == "0 tables"));
        Assert.True(Ui.PumpUntil(() => window.All<TextBlock>().Any(text => text.Text == "No tables match your search" && text.IsEffectivelyVisible)));
        Assert.Empty(Cards(window));
    });

    [Fact]
    public Task ClickingACardShowsItsPictureAndFilesAndALinkOpensItsPage() => Ui.Run(() =>
    {
        var (window, _, _, opened) = Open(_ => Task.FromResult(Catalog(30)));
        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0));
        Assert.Contains(window.All<TextBlock>(), text => text.Text == "Pick a table" && text.IsEffectivelyVisible);

        var card = Cards(window)[2];
        Ui.Click(window, card);

        var title = window.FindControl<TextBlock>("DetailTitle")!;
        Assert.True(Ui.PumpUntil(() => title.IsEffectivelyVisible && title.Text == "Sample Table 0003"), title.Text);
        Assert.Contains("selected", card.Classes);
        Assert.True(Ui.PumpUntil(() => window.FindControl<Image>("DetailPreview")!.Source is not null), "The large picture did not load.");

        var texts = window.FindControl<ScrollViewer>("DetailScroll")!.All<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text).ToList();
        Assert.Contains("Eastwick · 1973 · Solid state · 4 players", texts);
        Assert.Contains("Designed by Ada Fields", texts);
        Assert.Contains("TABLES", texts);
        Assert.Contains("Version 1.3", texts);
        Assert.Contains("by quillmaker · updated Jan 2026 · VR", texts);
        Assert.Contains("ROMS", texts);
        Assert.Contains("sample_3", texts);

        // The ROM's address is not a web page, so it is listed without a button.
        var links = window.All<Button>("link").Where(button => button.IsEffectivelyVisible).ToList();
        Assert.Equal(["Open on tables.example"], links.Select(button => button.Content as string));
        Assert.Contains("No working link listed", texts);

        Ui.Click(window, links[0]);
        Assert.Equal([new Uri("https://tables.example/files/3")], opened);
    });

    [Fact]
    public Task WhenTheListCannotBeDownloadedTheWindowSaysSoAndTryAgainLoadsIt() => Ui.Run(() =>
    {
        var attempts = 0;
        var (window, _, _, _) = Open(_ => ++attempts == 1
            ? Task.FromException<GameCatalog>(new HttpRequestException("offline"))
            : Task.FromResult(Catalog(12)));

        var error = window.FindControl<TextBlock>("ErrorText")!;
        Assert.True(Ui.PumpUntil(() => error.IsEffectivelyVisible), "No error is shown.");
        Assert.StartsWith("The table list could not be downloaded.", error.Text);
        Assert.Empty(Cards(window));

        Ui.Click(window, window.All<Button>("accent").Single(button => button.IsEffectivelyVisible));

        Assert.True(Ui.PumpUntil(() => Cards(window).Count == 12), $"{Cards(window).Count} cards after trying again.");
        Assert.False(error.IsEffectivelyVisible);
    });

    /// <summary>
    /// Draws the window from a real copy of the table list and saves the picture, for looking at the design.
    /// Runs only when asked: VPXSTUDIO_SHOT is the picture to write, VPXSTUDIO_SHOT_CATALOG the list to read,
    /// VPXSTUDIO_SHOT_QUERY what to type into the search box (optional).
    /// </summary>
    [Fact]
    public Task SavesAPictureOfTheWindowWhenAsked() => Ui.Run(() =>
    {
        var shot = Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT");
        var catalog = Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_CATALOG");
        if (string.IsNullOrEmpty(shot) || string.IsNullOrEmpty(catalog))
        {
            return;
        }

        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var viewModel = new MainViewModel(cancel => GameCatalog.LoadAsync(catalog, cancel), new Thumbnails(new ImageCache(http, Path.Combine(_root, "previews"))));
        var window = Ui.Show(new MainWindow { DataContext = viewModel, Width = 1360, Height = 860 });
        _ = viewModel.LoadAsync();
        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0, 20));

        if (Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_QUERY") is { Length: > 0 } query)
        {
            window.KeyTextInput(query);
            Ui.Pump(0.5);
        }

        if (Cards(window).Count > 0)
        {
            Ui.Click(window, Cards(window)[0]);
        }

        Ui.PumpUntil(() => Cards(window).Take(10).All(card => card.All<Image>().Single().Source is not null)
            && window.FindControl<Image>("DetailPreview")!.Source is not null, 30);
        Ui.Pump(0.4);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(shot, new PngBitmapEncoderOptions());
    });
}
