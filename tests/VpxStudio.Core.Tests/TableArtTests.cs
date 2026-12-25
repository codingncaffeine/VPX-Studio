using System.Net;
using System.Security.Cryptography;
using System.Text;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class TableArtTests : IDisposable
{
    private static readonly byte[] Png = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] OtherPng = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 9, 9, 9, 9];

    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-art-").FullName;
    private readonly List<string> _asked = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private LocalTable Table(string folder = "Sample Folder", string name = "Sample Table (Eastwick 1973)")
    {
        var path = Path.Combine(_root, folder, name + ".vpx");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return new LocalTable(path, [], false, false);
    }

    private static CatalogGame Game(string name = "Sample Table", string maker = "Eastwick", int year = 1973) =>
        GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes($$"""[ { "id": "g1", "name": "{{name}}", "manufacturer": "{{maker}}", "year": {{year}} } ]"""))).GetAwaiter().GetResult().Games.Single();

    private static string Sum(byte[] bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));

    private sealed class Host(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request.RequestUri!));
    }

    private HttpClient Client(Func<Uri, HttpResponseMessage> answer) => new(new Host(uri =>
    {
        lock (_asked)
        {
            _asked.Add(uri.AbsoluteUri);
        }

        return answer(uri);
    }));

    private static HttpResponseMessage Give(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private static HttpResponseMessage Say(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };

    private static Task<MediaIndex> Index(string json, CancellationToken cancel) => MediaIndex.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), cancel);

    private ScreenScraperAccount Scraper(HttpClient http, bool withKey = true) =>
        new(new ScreenScraper(http, withKey ? ("app", "app word") : ("", "")), SettingsStore.Load(Path.Combine(_root, "settings.json")), new InMemorySecretStore());

    private static string Found(string name = "Sample Table", string maker = "Eastwick", string year = "1973", string more = "") => $$"""
        { "response": { "jeux": [ { "noms": [ { "region": "wor", "text": "{{name}}" } ], "editeur": { "text": "{{maker}}" }, "dates": [ { "text": "{{year}}" } ], "medias": [
          { "type": "wheel", "url": "https://pictures.example/plain.png" },
          { "type": "wheel-tarcisios", "url": "https://pictures.example/round.png", "md5": "{{Sum(Png)}}" },
          { "type": "ssfronton1-1", "url": "https://pictures.example/back.png" },
          { "type": "sstable", "url": "https://pictures.example/side.png" } ] } {{more}} ] } }
        """;

    private static string Media(LocalTable table, string file) => Path.Combine(table.Folder, "medias", file);

    [Fact]
    public async Task PicturesArePutBesideTheTableUnderTheNamesFrontEndsLookFor()
    {
        var table = Table();
        var http = Client(uri => Give(uri.AbsolutePath.EndsWith("wheel.png", StringComparison.Ordinal) ? Png : OtherPng));
        var index = $$"""{ "g1": { "1k": { "table": "https://pictures.example/table.png", "bg": "https://pictures.example/bg.png" }, "wheel": "https://pictures.example/wheel.png", "wheel_md5": "{{Sum(Png)}}" } }""";

        var result = await new ArtFetcher(http, cancel => Index(index, cancel)).FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);

        Assert.Equal(new ArtResult(1, 0, 0, null), result);
        Assert.Equal(Png, File.ReadAllBytes(Media(table, "(Wheel) Sample Table (Eastwick 1973).png")));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(table.Folder, "medias")).Length);
        Assert.Empty(TableArt.Missing(table));
    }

    [Fact]
    public async Task APictureThatIsThereIsNeverReplaced()
    {
        var table = Table();
        Directory.CreateDirectory(Path.Combine(table.Folder, "medias"));

        // One named after the table, in another format, and one named after its folder.
        File.WriteAllText(Media(table, "(wheel) sample table (eastwick 1973).JPG"), "mine");
        File.WriteAllText(Media(table, "(Backglass) Sample Folder.png"), "mine");
        var index = """{ "g1": { "1k": { "table": "https://pictures.example/table.png", "bg": "https://pictures.example/bg.png" }, "wheel": "https://pictures.example/wheel.png" } }""";

        await new ArtFetcher(Client(_ => Give(Png)), cancel => Index(index, cancel)).FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);

        Assert.Equal(["https://pictures.example/table.png"], _asked);
        Assert.Equal("mine", File.ReadAllText(Media(table, "(wheel) sample table (eastwick 1973).JPG")));
        Assert.Equal("mine", File.ReadAllText(Media(table, "(Backglass) Sample Folder.png")));
    }

    [Fact]
    public async Task ATableThatWasRemovedMeanwhileDoesNotComeBack()
    {
        var table = Table();
        var http = Client(_ =>
        {
            Directory.Delete(table.Folder, recursive: true);
            return Give(Png);
        });

        await new ArtFetcher(http, cancel => Index("""{ "g1": { "wheel": "https://pictures.example/wheel.png" } }""", cancel)).FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);

        Assert.Single(_asked);
        Assert.False(Directory.Exists(table.Folder));
    }

    [Fact]
    public async Task ScreenScraperIsNotAskedAgainAtEveryStartForWhatItDoesNotHave()
    {
        var (table, now) = (Table(), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var http = Client(uri => uri.AbsolutePath.EndsWith("ssuserInfos.php", StringComparison.Ordinal) ? Say("""{ "response": { "ssuser": { "id": "ada" } } }""") : Say(Found(name: "Other Machine")));
        var scraper = Scraper(http);
        Assert.True((await scraper.SaveAndSignInAsync("ada", "pass")).Ok);
        async Task<int> StartAsync()
        {
            _asked.Clear();
            var log = new ArtLog(Path.Combine(_root, "config", "asked.json"), () => now);
            await new ArtFetcher(http, cancel => Index("{}", cancel), scraper).FetchAsync([(table, Game())], log: log, cancel: TestContext.Current.CancellationToken);
            return _asked.Count(address => address.Contains("jeuRecherche", StringComparison.Ordinal));
        }

        Assert.True(await StartAsync() > 0);
        Assert.Equal(0, await StartAsync());
        Assert.Empty(_asked);
        now += TimeSpan.FromDays(31);
        Assert.True(await StartAsync() > 0);

        // A damaged list is one that says nothing.
        File.WriteAllText(Path.Combine(_root, "config", "asked.json"), "{ no");
        Assert.True(await StartAsync() > 0);
    }

    [Fact]
    public async Task AVideoIsPutBesideTheTableOnlyWhenItIsAskedForAndIsOne()
    {
        var (table, other) = (Table(), Table("Other Folder"));
        Directory.CreateDirectory(Path.Combine(other.Folder, "medias"));
        File.WriteAllText(Media(other, "(Playfield) Other Folder.f4v"), "mine");
        var answer = "<html>"u8.ToArray();
        var index = """{ "g1": { "1k": { "table_video": "https://pictures.example/table.mp4" } } }""";
        var fetcher = new ArtFetcher(Client(_ => Give(answer)), cancel => Index(index, cancel));
        var cancel = TestContext.Current.CancellationToken;
        (LocalTable, CatalogGame)[] both = [(table, Game()), (other, Game())];
        Assert.Equal([table.TablePath], await fetcher.LackingVideoAsync(both, cancel));

        await fetcher.FetchAsync(both, cancel: cancel);
        Assert.Empty(_asked);

        // A page that says something went wrong is no video.
        Assert.Equal(new ArtResult(0, 2, 1, null), await fetcher.FetchAsync(both, videos: true, cancel: cancel));
        Assert.Null(TableArt.FindVideo(table, TableArt.Playfield));

        answer = StandInVideo.Clip;
        Assert.Equal(new ArtResult(1, 2, 0, null, 1), await fetcher.FetchAsync(both, videos: true, cancel: cancel));
        Assert.Equal(StandInVideo.Clip, File.ReadAllBytes(Media(table, "(Playfield) Sample Table (Eastwick 1973).mp4")));
        Assert.Equal(["https://pictures.example/table.mp4", "https://pictures.example/table.mp4"], _asked);
        Assert.Equal("mine", File.ReadAllText(Media(other, "(Playfield) Other Folder.f4v")));
        Assert.Empty(await fetcher.LackingVideoAsync(both, cancel));

        // A video is no picture: that is still missing.
        Assert.Null(TableArt.Find(table, TableArt.Playfield));
        Assert.Contains(TableArt.Playfield, TableArt.Missing(table));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADamagedDownloadIsNotKept(bool wrongSum)
    {
        var table = Table();
        var http = Client(_ => Give(wrongSum ? OtherPng : "<html>"u8.ToArray()));
        var index = $$"""{ "g1": { "wheel": "https://pictures.example/wheel.png" {{(wrongSum ? $", \"wheel_md5\": \"{Sum(Png)}\"" : "")}} } }""";

        var result = await new ArtFetcher(http, cancel => Index(index, cancel)).FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Failed);
        Assert.False(Directory.Exists(Path.Combine(table.Folder, "medias")));
    }

    [Fact]
    public async Task ScreenScraperFillsInWhatTheFirstSourceDoesNotHave()
    {
        var table = Table();
        var http = Client(uri => uri.AbsolutePath.EndsWith("ssuserInfos.php", StringComparison.Ordinal) ? Say("""{ "response": { "ssuser": { "id": "ada" } } }""")
            : uri.AbsolutePath.EndsWith("jeuRecherche.php", StringComparison.Ordinal) ? Say(Found())
            : Give(uri.AbsolutePath.EndsWith("side.png", StringComparison.Ordinal) ? OtherPng : Png));
        var scraper = Scraper(http);
        var index = """{ "g1": { "1k": { "bg": "https://pictures.example/bg.png" } } }""";
        var turned = new List<byte[]>();
        var fetcher = new ArtFetcher(http, cancel => Index(index, cancel), scraper, picture =>
        {
            turned.Add(picture);
            return [.. picture, 7];
        });

        // Without a login it is not asked at all.
        var result = await fetcher.FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);
        Assert.Equal(new ArtResult(1, 1, 0, null), result);
        Assert.Equal(["https://pictures.example/bg.png"], _asked);

        Assert.True((await scraper.SaveAndSignInAsync(" ada ", "p&ss")).Ok);
        Assert.Equal("ada", scraper.Username);
        _asked.Clear();
        result = await fetcher.FetchAsync([(table, Game())], cancel: TestContext.Current.CancellationToken);

        Assert.Equal(new ArtResult(1, 0, 0, null), result);
        Assert.Contains("ssuserInfos.php", _asked[0], StringComparison.Ordinal);
        _asked.RemoveAt(0);
        Assert.Contains("ssid=ada&sspassword=p%26ss", _asked[0], StringComparison.Ordinal);
        Assert.Contains("devid=app&devpassword=app%20word", _asked[0], StringComparison.Ordinal);
        Assert.Contains("recherche=Sample%20Table", _asked[0], StringComparison.Ordinal);
        Assert.Equal(["https://pictures.example/round.png", "https://pictures.example/side.png"], _asked.Skip(1));

        // Its playfields lie the other way round: only they are turned.
        Assert.Equal([OtherPng], turned);
        Assert.Equal([.. OtherPng, 7], File.ReadAllBytes(TableArt.Find(table, TableArt.Playfield)!));
        Assert.Equal(Png, File.ReadAllBytes(TableArt.Find(table, TableArt.Wheel)!));
    }

    [Theory]
    [InlineData("Sample Table", "Eastwick", "1973", true)]
    [InlineData("Sample Table", "Eastwick", "1974", true)]
    [InlineData("Sample Table", "Original", "2021", false)]
    [InlineData("Other Machine", "Eastwick", "1973", false)]
    public async Task OnlyTheSameGameIsTaken(string name, string maker, string year, bool taken)
    {
        var found = await new ScreenScraper(Client(_ => Say(Found(name, maker, year))), ("app", "word")).FindAsync(Game(), "ada", "pass", TestContext.Current.CancellationToken);

        Assert.Equal(taken, found.Count > 0);
    }

    [Theory]
    [InlineData("Sample Table (Limited Edition)", "Sample Table")]
    [InlineData("Bo's Sample Table Pro", "Sample Table")]
    [InlineData("The Sample - A Long Story", "Sample")]
    [InlineData("Sample Inc.", "Sample")]
    [InlineData("Sample's Table", "Sample's Table")]
    [InlineData("LE", "LE")]
    public async Task AnEditionOrASubtitleIsLeftOutOfTheSecondTry(string name, string plain)
    {
        Assert.Equal(plain, ScreenScraper.PlainName(name));
        var http = Client(uri => Say(uri.AbsoluteUri.EndsWith("=" + Uri.EscapeDataString(plain), StringComparison.Ordinal) ? Found(plain) : """{ "response": { "jeux": [ {} ] } }"""));

        Assert.NotEmpty(await new ScreenScraper(http, ("app", "word")).FindAsync(Game(name), "ada", "pass", TestContext.Current.CancellationToken));
        Assert.Equal(name == plain ? 1 : 2, _asked.Count);
    }

    [Theory]
    [InlineData("""{ "response": { "jeux": [ {} ] } }""", HttpStatusCode.OK)]
    [InlineData("Erreur", HttpStatusCode.NotFound)]
    public async Task AGameItDoesNotKnowHasNoPictures(string answer, HttpStatusCode status)
    {
        Assert.Empty(await new ScreenScraper(Client(_ => Say(answer, status)), ("app", "word")).FindAsync(Game(), "ada", "pass", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(403, "Erreur de login : Verifier les identifiants utilisateurs !", true, "did not accept that member name")]
    [InlineData(403, "Erreur de login : Verifier vos identifiants développeur !", false, "nothing wrong with your login")]
    [InlineData(430, "Votre quota de scrape est dépassé", false, "tomorrow")]
    [InlineData(200, "not json", false, "doesn't understand")]
    public async Task ARefusalSaysWhoseFaultItIsAndNeverShowsAPassword(int status, string answer, bool refused, string says)
    {
        var scraper = Scraper(Client(_ => Say(answer, (HttpStatusCode)status)));

        var result = await scraper.SaveAndSignInAsync("ada", "secretword");

        Assert.Equal(refused ? SignInOutcome.Refused : SignInOutcome.Failed, result.Outcome);
        Assert.Contains(says, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secretword", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("app word", result.Message, StringComparison.Ordinal);
        Assert.Null(scraper.Username);
    }

    [Fact]
    public async Task ABuildWithoutItsOwnLoginSaysSoAndAsksNothing()
    {
        var scraper = Scraper(Client(_ => Say("{}")), withKey: false);

        var result = await scraper.SaveAndSignInAsync("ada", "pass");

        Assert.False(scraper.IsAvailable);
        Assert.Contains("nothing wrong with your login", result.Message, StringComparison.Ordinal);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task AProblemWithScreenScraperIsAskedAboutOnceAndDoesNotStopTheRest()
    {
        var tables = Enumerable.Range(1, 6).Select(n => (Table($"Folder {n}", $"Sample Table {n}"), Game())).ToList();
        var asked = 0;
        var http = Client(uri => uri.AbsolutePath.EndsWith("ssuserInfos.php", StringComparison.Ordinal) ? Say("""{ "response": { "ssuser": { "id": "ada" } } }""")
            : uri.Host == "pictures.example" ? Give(Png)
            : Interlocked.Increment(ref asked) > 0 ? Say("quota", (HttpStatusCode)430) : throw new InvalidOperationException());
        var scraper = Scraper(http);
        Assert.True((await scraper.SaveAndSignInAsync("ada", "pass")).Ok);

        var result = await new ArtFetcher(http, cancel => Index("""{ "g1": { "wheel": "https://pictures.example/wheel.png" } }""", cancel), scraper)
            .FetchAsync(tables, cancel: TestContext.Current.CancellationToken);

        Assert.Equal(6, result.Added);
        Assert.Contains("tomorrow", result.Problem, StringComparison.Ordinal);
        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData("\"maxthreads\": \"6\"", 6)]
    [InlineData("\"maxthreads\": \"1\"", 1)]
    [InlineData("\"id\": \"ada\"", 1)]
    public async Task AsManyRequestsRunAtOnceAsTheAccountMayHaveAndNeverMore(string says, int allowed)
    {
        var tables = Enumerable.Range(1, 24).Select(n => (Table($"Folder {n}", $"Sample Table {n}"), Game())).ToList();
        int running = 0, most = 0;
        var http = new HttpClient(new SlowHost(async uri =>
        {
            if (uri.AbsolutePath.EndsWith("ssuserInfos.php", StringComparison.Ordinal))
            {
                return Say($$"""{ "response": { "ssuser": { {{says}} } } }""");
            }

            // A search and a picture each count as one request.
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            await Task.Delay(15);
            Interlocked.Decrement(ref running);
            return uri.AbsolutePath.EndsWith("jeuRecherche.php", StringComparison.Ordinal) ? Say(Found()) : Give(Png);
        }));
        var scraper = Scraper(http);
        var signedIn = await scraper.SaveAndSignInAsync("ada", "pass");
        Assert.Equal(allowed > 1, signedIn.Message is not null);

        var result = await new ArtFetcher(http, cancel => Index("{}", cancel), scraper, picture => picture).FetchAsync(tables, cancel: TestContext.Current.CancellationToken);

        Assert.Equal(new ArtResult(24, 0, 0, null), result);
        Assert.Equal(allowed, most);
    }

    private static void InterlockedMax(ref int most, int now)
    {
        int seen;
        while ((seen = Volatile.Read(ref most)) < now && Interlocked.CompareExchange(ref most, now, seen) != seen)
        {
        }
    }

    private sealed class SlowHost(Func<Uri, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request.RequestUri!);
    }

    [Fact]
    public async Task WhenAnotherProgramUsesTheAccountTheRequestIsMadeAgain()
    {
        PatientGet.FirstWait = TimeSpan.FromMilliseconds(5);
        var refusals = 2;
        var scraper = new ScreenScraper(Client(_ => refusals-- > 0 ? Say("busy", HttpStatusCode.TooManyRequests) : Say(Found())), ("app", "word"));

        Assert.NotEmpty(await scraper.FindAsync(Game(), "ada", "pass", TestContext.Current.CancellationToken));
        Assert.Equal(3, _asked.Count);
    }

    private static MenuInput Input(ControlSettings? settings, params Controller[] controllers)
    {
        var input = new MenuInput(settings);
        input.SetControllers(controllers);
        return input;
    }

    [Theory]
    [InlineData(0, MenuAction.Accept)]
    [InlineData(1, MenuAction.Back)]
    [InlineData(4, MenuAction.PageLeft)]
    [InlineData(0x100, MenuAction.Left)]
    [InlineData(0x101, MenuAction.Right)]
    [InlineData(0x202, MenuAction.Left)]
    [InlineData(0x205, MenuAction.Right)]
    public void AGamepadsButtonsDoTheUsualThings(int number, MenuAction action)
    {
        var input = Input(null, StandInPad.Gamepad());

        // A trigger rests at the end of its way.
        Assert.Empty(input.Take(new ControllerInput(StandInPad.Id, number, number > 0x1FF ? -1 : 0)));
        Assert.Equal([new MenuPress(action, true)], input.Take(new ControllerInput(StandInPad.Id, number, 1)));
        Assert.Empty(input.Take(new ControllerInput(StandInPad.Id, number, 0.98f)));
        Assert.Equal([new MenuPress(action, false)], input.Take(new ControllerInput(StandInPad.Id, number, 0)));
    }

    [Fact]
    public void AStickThatSwingsAcrossEndsOnePressAndBeginsTheOther()
    {
        var input = Input(null, StandInPad.Gamepad());

        Assert.Empty(input.Take(new ControllerInput(StandInPad.Id, 0x200, -0.45f)));
        Assert.Equal([new MenuPress(MenuAction.Left, true)], input.Take(new ControllerInput(StandInPad.Id, 0x200, -0.9f)));
        Assert.Empty(input.Take(new ControllerInput(StandInPad.Id, 0x200, -0.45f)));
        Assert.Equal([new MenuPress(MenuAction.Left, false), new MenuPress(MenuAction.Right, true)], input.Take(new ControllerInput(StandInPad.Id, 0x200, 0.9f)));
    }

    [Fact]
    public void AnyOtherControllerUsesItsButtonsFromTheGame()
    {
        var file = Path.Combine(_root, "VPinballX.ini");
        File.WriteAllText(file, "[Input]\n");
        var settings = ControlSettings.Load(file);
        settings.Add("RightFlipper", new ControlPart(StandInPad.PlainId, 1));
        settings.Add("Start", new ControlPart(StandInPad.PlainId, 0));
        var input = Input(settings, StandInPad.Plain());

        Assert.Equal([new MenuPress(MenuAction.Right, true)], input.Take(new ControllerInput(StandInPad.PlainId, 1, 1)));
        Assert.Equal([new MenuPress(MenuAction.Accept, true)], input.Take(new ControllerInput(StandInPad.PlainId, 0, 1)));
        Assert.Empty(Input(null, StandInPad.Plain()).Take(new ControllerInput(StandInPad.PlainId, 1, 1)));
    }
}
