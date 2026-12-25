using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>What a table's page knows about the game and the user's own table, and what follows from it.</summary>
public sealed class RichTableWindowTests
{
    private const string Folder = "Sample Table (Eastwick 1984)";
    private const string FileName = "Sample Table (Eastwick 1984) quillmaker 1.2.vpx";

    private static GameCatalog Games()
    {
        const string json = """
            [ { "id": "g1", "name": "Sample Table", "manufacturer": "Eastwick", "year": 1984, "type": "SS", "players": 4, "theme": ["Lighthouses", "Weather"],
                "designers": ["Ada Fields"], "ipdbUrl": "https://machines.example/machine.cgi?id=77", "updatedAt": 3,
                "tableFiles": [
                  { "id": "a", "version": "1.4", "tableFormat": "VPX", "authors": ["quillmaker"], "updatedAt": 3, "imgUrl": "https://pictures.example/a.png", "urls": [ { "url": "https://vpuniverse.com/files/file/3-sample/" } ] },
                  { "id": "b", "version": "7.0", "tableFormat": "VPX", "authors": ["brasswork"], "updatedAt": 2, "urls": [ { "url": "https://tables.example/7" } ] } ],
                "romFiles": [ { "id": "r", "version": "smpl_100", "updatedAt": 1, "urls": [ { "url": "https://roms.example/1" } ] } ],
                "altColorFiles": [ { "id": "c", "version": "2.0", "type": "serum", "folder": "smpl_100", "updatedAt": 1, "urls": [ { "url": "https://vpuniverse.com/files/file/9-colors/" } ] } ],
                "tutorialFiles": [ { "id": "u", "title": "How to light the lamp", "youtubeId": "abc123", "updatedAt": 1 } ],
                "ruleFiles": [ { "id": "v", "authors": ["tidewater"], "updatedAt": 1, "urls": [ { "url": "https://rules.example/card" } ] } ] },
              { "id": "g2", "name": "Windy Harbor", "manufacturer": "Original", "year": 2020, "theme": ["Night"], "updatedAt": 2,
                "tableFiles": [ { "id": "h", "version": "1.0", "tableFormat": "VPX", "authors": ["tidewater"], "updatedAt": 2, "urls": [ { "url": "https://tables.example/2" } ] } ] } ]
            """;
        return GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json))).GetAwaiter().GetResult();
    }

    private static string AddTable(Rig rig, string folder = Folder, string file = FileName)
    {
        var path = Path.Combine(rig.Tables, folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, TableFile.Bytes(TableFile.ScriptFor("smpl_100"), details:
            [("AuthorName", "quillmaker"), ("TableSaveDate", "Thu Jun 11 22:09:31 2026"), ("TableBlurb", "A lamp to light."), ("TableRules", "Hit the lamp three times.\r\nThen hold the ball.")]));
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "pinmame", "roms")).FullName, "smpl_100.zip"), []);
        return path;
    }

    private static ScrollViewer Detail(MainWindow window) => window.FindControl<ScrollViewer>("DetailScroll")!;

    private static string Said(MainWindow window) => string.Join(" | ", Detail(window).ShownTexts());

    private static MainWindow Open(Rig rig, int installed = 1)
    {
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 2 && rig.Services.Library.Tables.Count() + rig.Services.Library.Unmatched.Count == installed));
        return window;
    }

    private static void Choose(MainWindow window, string choice)
    {
        window.FindControl<ComboBox>("ShowBox")!.SelectedItem = choice;
        Ui.Pump(0.05);
    }

    private static string Badge(MainWindow window) =>
        string.Concat(BrowseWindowTests.Card(window, 0).Shown<Border>("badge").SelectMany(badge => badge.ShownTexts()));

    [Fact]
    public Task ThePageTellsWhatIsKnownAboutTheGameAndTheUsersOwnTable() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        rig.Services.LoadMachines = cancel => MachineFactsIndex.LoadAsync(new MemoryStream("""
            { "entries": [ { "entryType": "machine", "ipdbId": 77, "manufactureDate": "1984-05-01", "display": "alphanumeric", "features": ["Two levels", "Magnet"],
              "people": [ { "name": "Ada Fields", "role": "design", "index": 0 }, { "name": "Bo Marsh", "role": "art", "index": 1 } ], "pinballRulesUrl": "https://rules.example/sample" } ] }
            """u8.ToArray()), cancel);
        AddTable(rig);
        var window = Open(rig);
        Ui.Click(window, BrowseWindowTests.Card(window, 0));

        Assert.True(Ui.PumpUntil(() => Detail(window).ShownTexts().Contains("Bo Marsh") && Detail(window).ShownTexts().Contains("A lamp to light.")), Said(window));
        var texts = Detail(window).ShownTexts();
        Assert.Contains("Lighthouses, Weather", texts);
        Assert.Contains("Two levels, Magnet", texts);
        Assert.Contains("May 1984", texts);
        Assert.Contains(FileName, texts);
        Assert.Contains("quillmaker", texts);
        Assert.Single(texts, text => text == "Design");

        // The author's own rules are opened on request.
        Assert.DoesNotContain(texts, text => text!.Contains("Hit the lamp", StringComparison.Ordinal));
        Ui.Click(window, Detail(window).Shown<Button>("notes").Single());
        Assert.True(Ui.PumpUntil(() => Detail(window).ShownTexts().Any(text => text!.Contains("Hit the lamp", StringComparison.Ordinal))), Said(window));
        MachineSettingsWindowTests.Picture(window, "facts");

        Button Link(string title) => Detail(window).Shown<Button>("link").Single(button => button.ShownTexts().Contains(title) || button.Content as string == title);
        Ui.Click(window, Link("How to light the lamp"));
        Assert.Equal(new Uri("https://www.youtube.com/watch?v=abc123"), rig.LinksOnceOpened().Single());
        Assert.NotNull(Link("Rule card by tidewater"));
        Assert.NotNull(Link("Its rules"));

        // A table nobody built has facts too, and no manual to look for.
        BrowseWindowTests.Back(window);
        Ui.Click(window, BrowseWindowTests.Card(window, 1));
        Assert.True(Ui.PumpUntil(() => Detail(window).ShownTexts().Contains("Night")), Said(window));
        Assert.False(window.FindControl<Button>("ManualButton")!.IsEffectivelyVisible);
        MachineSettingsWindowTests.Picture(window, "facts-original");
    });

    [Fact]
    public Task TheMachinesManualIsDownloadedOnceAndOpened() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        AddTable(rig);
        var pdf = "%PDF-1.4 a sample"u8.ToArray();
        var asked = 0;
        var medias = $$"""{ "type": "manuel", "region": "sp", "url": "https://manuals.example/other.pdf" }, { "type": "manuel", "region": "us", "url": "https://manuals.example/right.pdf", "md5": "{{Convert.ToHexStringLower(MD5.HashData(pdf))}}" }""";
        rig.Host.Answer = uri =>
        {
            if (uri.Host == "manuals.example")
            {
                Interlocked.Increment(ref asked);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(uri.AbsolutePath == "/right.pdf" ? pdf : [1, 2, 3]) };
            }

            return uri.Host != "www.screenscraper.fr" ? null : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(uri.AbsolutePath.EndsWith("ssuserInfos.php", StringComparison.Ordinal)
                    ? """{ "response": { "ssuser": { "maxthreads": "1" } } }"""
                    : $$"""{ "response": { "jeux": [ { "noms": [ { "text": "Sample Table" } ], "editeur": { "text": "Eastwick" }, "dates": [ { "text": "1984" } ], "medias": [ {{medias}} ] } ] } }"""),
            };
        };
        var window = Open(rig);
        var files = new List<string>();
        rig.Services.OpenFile = file =>
        {
            files.Add(file);
            return Task.CompletedTask;
        };
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        var button = window.FindControl<Button>("ManualButton")!;
        var status = window.FindControl<TextBlock>("ManualStatus")!;

        // Without a login there is nobody to ask, and the place to add one opens.
        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => rig.OpenedSettings.Count == 1));
        Assert.Contains("ScreenScraper login", status.Text!, StringComparison.Ordinal);
        Assert.True(Ui.Wait(rig.Services.ScreenScraper.SaveAndSignInAsync("ann", "secret")).Ok);

        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => files.Count == 1), status.Text);
        var kept = Path.Combine(rig.Tables, Folder, "medias", $"(Manual) {Path.GetFileNameWithoutExtension(FileName)}.pdf");
        Assert.Equal([kept], files);
        Assert.Equal(pdf, File.ReadAllBytes(kept));
        Assert.False(status.IsVisible);

        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => files.Count == 2));
        Assert.Equal(1, asked);

        // One that is not what was announced is not kept.
        File.Delete(kept);
        medias = """{ "type": "manuel", "url": "https://manuals.example/other.pdf" }""";
        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => status.Text?.Contains("not the manual", StringComparison.Ordinal) == true), status.Text);
        Assert.False(File.Exists(kept));

        medias = "";
        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => status.Text == "ScreenScraper has no manual for this machine."), status.Text);
        Assert.Equal(2, files.Count);
    });

    [Fact]
    public Task ANewerVersionIsPointedOutAndTheChoiceIsRememberedForTheNextStart() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        AddTable(rig);
        var window = Open(rig);
        Assert.True(Ui.PumpUntil(() => Badge(window) == "Newer version"), Badge(window));
        Choose(window, "Newer version out");
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));
        MachineSettingsWindowTests.Picture(window, "newer");
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Assert.True(Ui.PumpUntil(() => Detail(window).ShownTexts().Contains("A newer version is out: 1.4 by quillmaker. You have 1.2.")), Said(window));
        Assert.Contains("This is newer than the one you have (1.2).", Detail(window).ShownTexts());

        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.GridShow) == 5));
        window.Close();
        window = rig.Reopen();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));
        Assert.Equal("Newer version out", window.FindControl<ComboBox>("ShowBox")!.SelectedItem as string);
    });

    [Fact]
    public Task AFavoriteIsMarkedOnItsCardAndKeptBesideTheTable() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        var table = AddTable(rig, file: "Sample Table (Eastwick 1984) quillmaker 1.4.vpx");
        var window = Open(rig);
        Assert.True(Ui.PumpUntil(() => Badge(window) == "Installed"), Badge(window));
        Choose(window, "Favorites");
        Assert.True(Ui.PumpUntil(() => window.ShownTexts().Any(text => text!.StartsWith("You have no favorites yet", StringComparison.Ordinal))));
        Choose(window, "All tables");

        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Ui.Click(window, Detail(window).Shown<Button>("favorite").Single());
        Assert.True(Ui.PumpUntil(() => Detail(window).Shown<Button>("favorite").Single().Content as string == "★ Favorite"));
        Assert.True(TableInfoFile.IsFavorite(table));
        Assert.True(Ui.PumpUntil(() => Badge(window) == "★ Installed"), Badge(window));
        Choose(window, "Favorites");
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 1));

        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Ui.Click(window, Detail(window).Shown<Button>("favorite").Single());
        Assert.True(Ui.PumpUntil(() => !TableInfoFile.IsFavorite(table)));
    });

    [Fact]
    public Task ATableThatWasNotRecognizedIsMatchedByHand() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        var table = AddTable(rig, "misc", "zzqx.vpx");
        var before = File.ReadAllBytes(table);
        var window = Open(rig);
        var button = window.FindControl<Button>("Unmatched")!;
        Assert.True(Ui.PumpUntil(() => button.IsEffectivelyVisible && button.Content as string == "1 table isn't matched to a game"));
        MatchWindow? asked = null;
        rig.Services.OpenMatch = tables =>
        {
            asked = Ui.Show(new MatchWindow { DataContext = new MatchViewModel(rig.Services, tables) });
            return Task.CompletedTask;
        };
        Ui.Click(window, button);
        Assert.True(Ui.PumpUntil(() => asked is not null));
        var dialog = asked!;
        Assert.Equal("zzqx.vpx", dialog.FindControl<TextBlock>("TableName")!.Text);

        dialog.FindControl<TextBox>("MatchSearch")!.Text = "nothing like it";
        Assert.True(Ui.PumpUntil(() => dialog.FindControl<TextBlock>("NoMatch")!.IsVisible));
        dialog.FindControl<TextBox>("MatchSearch")!.Text = "harbor";
        Assert.True(Ui.PumpUntil(() => dialog.Shown<Button>("match").Count == 1));
        MachineSettingsWindowTests.Picture(dialog, "match");
        Ui.Click(dialog, dialog.Shown<Button>("match").Single());

        Assert.True(Ui.PumpUntil(() => !dialog.IsVisible && !button.IsEffectivelyVisible));
        Assert.Equal("g2", TableInfoFile.ReadGameId(table));
        Assert.Equal(before, File.ReadAllBytes(table));
        Assert.Single(rig.Services.Library.For("g2"));
    });

    [Fact]
    public Task ACorrectedScriptIsPutBesideTheTableInOneClick() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        var table = AddTable(rig);
        var script = TableFile.ScriptFor("smpl_100");
        var better = Encoding.UTF8.GetBytes(script + "' corrected\r\n");
        rig.Host.Answer = uri => uri.Host == ScriptFixes.Source.Host ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(better) } : null;
        rig.Services.LoadScriptFixes = cancel => ScriptFixes.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes($$"""
            [ { "sha256": "{{Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(script)))}}", "patched": { "sha256": "{{Convert.ToHexStringLower(SHA256.HashData(better))}}", "url": "https://{{ScriptFixes.Source.Host}}/sample.vbs" } } ]
            """)), cancel);
        var window = Open(rig);
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Button? Fix() => Detail(window).Shown<Button>("fix").FirstOrDefault(button => button.ShownTexts().Any(text => text!.Contains("script", StringComparison.OrdinalIgnoreCase)));
        Assert.True(Ui.PumpUntil(() => Fix() is not null), Said(window));
        MachineSettingsWindowTests.Picture(window, "script-fix");

        Ui.Click(window, Fix()!);

        Assert.True(Ui.PumpUntil(() => File.Exists(Path.ChangeExtension(table, ".vbs")) && Fix() is null), Said(window));
        Assert.Contains("' corrected", File.ReadAllText(Path.ChangeExtension(table, ".vbs")), StringComparison.Ordinal);
    });

    [Fact]
    public Task ColorsAreInstalledForTheTablesOwnRom() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Games()));
        rig.Sites[SiteId.VpUniverse].Files[9] = [("colors.zip", StandInSite.Zip(("Pack/some.cROMc", StandInSite.Bytes("colors"))))];
        rig.LogIn(KnownSites.VpUniverse);
        AddTable(rig);
        var window = Open(rig);
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        var detail = Detail(window);
        Assert.Contains("COLORS FOR THE SCORE DISPLAY", detail.Shown<TextBlock>("section").Select(section => section.Text));
        var heading = detail.Shown<TextBlock>("section").Single(section => section.Text == "COLORS FOR THE SCORE DISPLAY").TranslatePoint(default, window)!.Value.Y;

        Ui.Click(window, detail.Shown<Button>("accent").Where(button => button.Content as string == "Download").First(button => button.TranslatePoint(default, window)!.Value.Y > heading));

        Assert.True(Ui.PumpUntil(() => rig.Installed().Contains($"{Folder}/serum/smpl_100/smpl_100.cROMc")), Said(window) + string.Join(" ", rig.Installed()));
    });
}
