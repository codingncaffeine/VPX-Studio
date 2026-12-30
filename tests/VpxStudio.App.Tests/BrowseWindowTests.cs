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
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Media;
using VpxStudio.Core.Net;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;
using VpxStudio.Core.Vpx;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The app with stand-ins for everything outside it: the picture host, the member sites, the password store.</summary>
internal sealed class Rig : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-uitest-").FullName;

    public Rig(Func<CancellationToken, Task<GameCatalog>> load, bool withTablesFolder = true, bool withProgram = true, int? programRevision = null)
    {
        _load = load;
        Directory.CreateDirectory(Tables);
        Host = new PictureHost(Picture());
        Settings = SettingsStore.Load(Path.Combine(_root, "config", "settings.json"));
        if (withTablesFolder)
        {
            Settings.Update(settings => settings.TablesFolder = Tables);
        }

        // A stand-in for the Visual Pinball program: it only has to be a file the system would run.
        WriteProgram(Program, programRevision);
        if (withProgram)
        {
            Settings.Update(settings => settings.VisualPinballPath = Program);
        }

        Directory.CreateDirectory(Downloads);
        Services = Build();
    }

    private readonly Func<CancellationToken, Task<GameCatalog>> _load;

    /// <summary>Closes the app and starts it again on the same settings and folders, as after a restart.</summary>
    public MainWindow Reopen(Action<AppServices>? change = null)
    {
        Services.Arrivals.Stop();
        Settings = SettingsStore.Load(Path.Combine(_root, "config", "settings.json"));
        Services = Build();
        change?.Invoke(Services);
        return OpenMain();
    }

    /// <summary>A Visual Pinball settings file for the controls, when the test makes one.</summary>
    public string? ControlsFile { get; set; }

    /// <summary>The controllers a test plugs in. None of the computer's own is looked at.</summary>
    public StandInControllers Controllers { get; } = new();

    /// <summary>Whether the drive has room for pictures.</summary>
    public bool HasRoom { get; set; } = true;

    /// <summary>Whether the Visual Pinball here has what plays videos, and the videos that were opened with it.</summary>
    public bool PlaysVideos { get; set; } = true;
    public List<StandInVideo> Videos { get; } = [];

    /// <summary>How often the sound of an unlocked achievement was played. No test makes a sound.</summary>
    public int UnlockSounds => Volatile.Read(ref _unlockSounds);

    /// <summary>How loud the last of them was to be.</summary>
    public int UnlockVolume { get; private set; }
    private int _unlockSounds;

    private AppServices Build()
    {
        var services = new AppServices(
            _load,
            new Thumbnails(new ImageCache(new HttpClient(Host), Path.Combine(_root, "previews"))),
            Settings,
            new SiteAccounts(Settings, new InMemorySecretStore(), site => Sites[site.Id], Path.Combine(_root, "logs")),
            Path.Combine(_root, "work"),
            new HttpClient(Host),
            pendingFile: Path.Combine(_root, "config", "pending-downloads.json"));

        // A login of the test's own, so that a build with the real one and a build without it are tested alike.
        var http = new HttpClient(Host);
        services.ScreenScraper = new ScreenScraperAccount(new ScreenScraper(http, ("app", "word")), Settings, services.Accounts.Secrets);
        services.Art = new ArtFetcher(http, cancel => services.LoadMedia(cancel), services.ScreenScraper, PictureTurner.HalfTurn);

        // Visual Pinball's release page and its downloads are stood in for: nothing here reaches the internet.
        services.LatestRelease = _ => LatestFails ? Task.FromException<VpxRelease?>(new HttpRequestException("offline")) : Task.FromResult(Latest);
        services.InstallVpx = (release, folder, _) =>
        {
            InstalledInto.Add(folder);
            Directory.CreateDirectory(Path.Combine(folder, "Tables"));
            return Task.FromResult(WriteProgram(Path.Combine(folder, Path.GetFileName(Program)), release.Version.Revision));
        };
        services.Vpx.InstallFolder = Path.Combine(_root, "new install");
        services.DetectDownloadsFolder = () => Downloads;
        services.HandoffInterval = TimeSpan.FromMilliseconds(40);
        services.Now = () => Now;
        services.ReadBackglassDisplay = () => BackglassDisplay;
        services.FindControlsFile = () => ControlsFile;

        // No test starts a real emulator: one that needs a machine to run puts its own stand-in here.
        services.RunMachine = (_, _, _, _, _) => Task.FromResult<IReadOnlyList<int>?>(null);
        services.AllowsFirstRuns = false;

        // The app may have been built with its plugin or without it: a test says so itself.
        services.LatestVpmu = _ => Task.FromResult<VpmuRelease?>(null);
        services.WhyNoVpmu = () => null;
        services.FindLivePlugin = () => null;
        services.OpenControllers = _ => Controllers;
        services.Pictures.HasRoom = _ => HasRoom;
        services.FindVideoPlayer = _ => PlaysVideos ? (file, width) =>
        {
            var video = new StandInVideo(file, width);
            lock (Videos)
            {
                Videos.Add(video);
            }

            return video;
        } : null;
        services.IsVisualPinballRunning = () => VisualPinballRunning;
        services.PlayUnlockSound = (_, volume) =>
        {
            UnlockVolume = volume;
            Interlocked.Increment(ref _unlockSounds);
        };

        // A ROM's archive stands for a split one when it has a file called "no sound" in it, unless one with "sound.u1" is beside it.
        services.AuditRoms = (_, places, _) => Task.FromResult<IReadOnlyList<RomState>?>(places.Select(place =>
        {
            var roms = Path.Combine(place.Folder, "roms");
            var split = File.ReadAllBytes(Path.Combine(roms, place.Rom + ".zip")).AsSpan().IndexOf("no sound"u8) >= 0
                && !Directory.GetFiles(roms).Any(file => File.ReadAllBytes(file).AsSpan().IndexOf("sound.u1"u8) >= 0);

            // One with "misread.u5" in it does not start until the corrected chip is there too.
            var zip = File.ReadAllBytes(Path.Combine(roms, place.Rom + ".zip"));
            var misread = zip.AsSpan().IndexOf("misread.u5"u8) >= 0 && zip.AsSpan().IndexOf("corrected.u5"u8) < 0;
            return misread ? RomState.WontStart : split ? RomState.Silent : RomState.Complete;
        }).ToList());
        services.RomRepair = new RomRepair([StandInSite.SampleChip]);

        // The trash is a folder of the test's own: nothing here reaches the desktop's.
        services.TrashAvailable = true;
        services.MoveToTrash = path =>
        {
            if (TrashRefuses)
            {
                return Task.FromResult(false);
            }

            Directory.CreateDirectory(TrashFolder);
            var to = Path.Combine(TrashFolder, Path.GetFileName(path));
            if (Directory.Exists(path))
            {
                Directory.Move(path, to);
            }
            else
            {
                File.Move(path, to);
            }

            return Task.FromResult(true);
        };
        return services;
    }

    /// <summary>The build the release page offers, or null when it offers none.</summary>
    public VpxRelease? Latest { get; set; }

    public bool LatestFails { get; set; }

    /// <summary>The folders a Visual Pinball build was installed into.</summary>
    public List<string> InstalledInto { get; } = [];

    public int OpenedSetup { get; private set; }

    public static VpxRelease Release(int revision, string name) => new(
        new VpxVersion(new Version(10, 9, 0), revision), name, true, new Uri("https://files.example/release.tar.gz"), "release.tar.gz", 100, null);

    /// <summary>Writes a stand-in program that carries a version the way the real one does.</summary>
    public static string WriteProgram(string path, int? revision)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "#!/bin/sh\n" + (revision is { } build ? $"# v10.9.0 Beta (Rev. {build} (0123abcd), linux BGFX 64bits)\n" : ""));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    public string SettingsFile => Path.Combine(_root, "config", "settings.json");
    public string Tables => Path.Combine(_root, "Tables");

    /// <summary>How the stand-in Visual Pinball is set to show backglasses.</summary>
    public BackglassDisplay BackglassDisplay { get; set; } = BackglassDisplay.InPlayfield;

    /// <summary>Whether a Visual Pinball the app did not start is open.</summary>
    public bool VisualPinballRunning { get; set; }

    /// <summary>The moment the app believes it is.</summary>
    public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);

    /// <summary>Where "trashed" tables end up in a test.</summary>
    public string TrashFolder => Path.Combine(_root, "Trash");

    /// <summary>When set, the trash takes nothing.</summary>
    public bool TrashRefuses { get; set; }

    public IEnumerable<string> Trashed() => Directory.Exists(TrashFolder)
        ? Directory.EnumerateFiles(TrashFolder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(TrashFolder, path).Replace('\\', '/')).Order(StringComparer.Ordinal)
        : [];

    /// <summary>Stands in for the folder the user's browser saves to.</summary>
    public string Downloads => Path.Combine(_root, "Downloads");
    public string Program => Path.Combine(_root, "install", OperatingSystem.IsWindows() ? "VPinballX_BGFX.exe" : "VPinballX_BGFX");

    /// <summary>What the app asked Visual Pinball to play: the program and the table.</summary>
    public List<(string Program, string Table)> Played { get; } = [];

    /// <summary>Finish it to "close" the Visual Pinball the app started, with an exit code.</summary>
    public TaskCompletionSource<int> Playing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Writes the emulator's own ROM list into the stand-in Visual Pinball install, as the real install has it.</summary>
    public void AddEmulatorList(params (string Id, string Description, string Manufacturer, string? CloneOf)[] roms)
    {
        var drivers = roms.Select(rom => new Dictionary<string, object?>
        {
            ["id"] = rom.Id,
            ["description"] = rom.Description,
            ["manufacturer"] = rom.Manufacturer,
            ["year"] = "1973",
            ["clone_of"] = rom.CloneOf,
            ["root_driver"] = rom.CloneOf ?? rom.Id,
        });
        var path = VpxStudio.Core.Library.RomCatalog.PathFor(Program);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { format = "pinmame-driver-catalog", drivers }));
    }

    /// <summary>Puts a real table file in the Tables folder, with a script that asks for a ROM.</summary>
    public string AddTable(string folder, string fileName, string script)
    {
        var path = Path.Combine(Tables, folder, fileName);
        TableFile.Write(path, script);
        return path;
    }

    /// <summary>Puts a table file in the Tables folder, as if the user had installed it before.</summary>
    public string AddTable(string folder, string fileName)
    {
        var path = Path.Combine(Tables, folder, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }
    public PictureHost Host { get; }
    public SettingsStore Settings { get; private set; }
    public AppServices Services { get; private set; }
    public Dictionary<SiteId, StandInSite> Sites { get; } = KnownSites.All.ToDictionary(site => site.Id, site => new StandInSite(site));
    public List<Uri> OpenedLinks { get; } = [];

    /// <summary>The links opened so far, once there are as many as expected: a link is opened after what the app does first (noting what is in the Downloads folder, say).</summary>
    public List<Uri> LinksOnceOpened(int count = 1)
    {
        Assert.True(Ui.PumpUntil(() => OpenedLinks.Count >= count), $"{OpenedLinks.Count} links were opened, not {count}.");
        return OpenedLinks;
    }
    public List<string> ShownFolders { get; } = [];
    public List<SettingsTab> OpenedSettings { get; } = [];

    /// <summary>Opens the main window and starts loading the list; what the window would hand to the desktop is noted instead.</summary>
    public MainWindow OpenMain()
    {
        var viewModel = new MainViewModel(Services);
        var window = Ui.Show(new MainWindow { DataContext = viewModel, Width = 1360, Height = 860 });
        Services.OpenLink = uri =>
        {
            OpenedLinks.Add(uri);
            return Task.CompletedTask;
        };
        Services.ShowFolder = folder =>
        {
            ShownFolders.Add(folder);
            return Task.CompletedTask;
        };
        Services.PlayTable = (program, table, _, _) =>
        {
            lock (Played)
            {
                Played.Add((program, table));
            }

            return Playing.Task;
        };
        Services.OpenSetup = () =>
        {
            OpenedSetup++;
            return Task.CompletedTask;
        };
        Services.OpenSettings = tab =>
        {
            OpenedSettings.Add(tab);
            return Task.CompletedTask;
        };
        _ = viewModel.LoadAsync();
        return window;
    }

    public SetupWindow OpenSetupWindow() =>
        Ui.Show(new SetupWindow { DataContext = new SetupViewModel(Services) });

    public SettingsWindow OpenSettings(SettingsTab tab = SettingsTab.Logins) =>
        Ui.Show(new SettingsWindow { DataContext = new SettingsViewModel(Services, tab), Width = 620, Height = 640 });

    public void LogIn(SiteInfo site) =>
        Assert.True(Ui.Wait(Services.Accounts.SaveAndSignInAsync(site, StandInSite.Member, StandInSite.Password)).Ok);

    public IEnumerable<string> Installed() =>
        Directory.EnumerateFiles(Tables, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(Tables, path).Replace('\\', '/')).Order(StringComparer.Ordinal);

    public void Dispose()
    {
        Services.Arrivals.Stop();
        Services.Accounts.Dispose();

        // Work the app started on a worker may still be writing its last file: the folder is cleared once it is done.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>
    /// A made-up catalog: "Sample Table 0001" and so on, by two makers in turn with every tenth an original
    /// table, one a year from 1971. Each has a table on one member site, an older one on
    /// a site the app cannot sign in to, a backglass with no web link, and a ROM on another member site.
    /// </summary>
    public static GameCatalog Catalog(int games, bool twoRoms = false, bool withRoms = true, bool withBackglass = false, bool romsNeedLogin = false)
    {
        var json = new StringBuilder("[");
        for (var i = 1; i <= games; i++)
        {
            var picture = i == 2 ? "missing" : "table";
            json.Append(i > 1 ? "," : "").Append($$"""
                {
                  "id": "g{{i}}", "name": "Sample Table {{i:0000}}", "manufacturer": "{{(i % 10 == 0 ? "Original" : i % 2 == 0 ? "Northwind" : "Eastwick")}}",
                  "year": {{1970 + (i % 50)}}, "type": "SS", "players": 4, "designers": ["Ada Fields"], "updatedAt": 1,
                  "tableFiles": [
                    { "id": "t{{i}}", "version": "1.{{i}}", "tableFormat": "VPX", "authors": ["quillmaker"],
                      "updatedAt": 1767225600000, "features": ["VR"], "imgUrl": "https://pictures.example/{{picture}}/{{i}}.png",
                      "urls": [ { "url": "https://vpuniverse.com/files/file/{{i}}-sample/" } ] },
                    { "id": "u{{i}}", "version": "0.9", "tableFormat": "VPX", "updatedAt": 5,
                      "urls": [ { "url": "https://tables.example/files/{{i}}" } ] } ],
                  "b2sFiles": [ {{(withBackglass ? $"{{ \"id\": \"c{i}\", \"version\": \"3.0\", \"updatedAt\": 9, \"urls\": [ {{ \"url\": \"https://vpuniverse.com/files/file/{i + 2000}-sample/\" }} ] }}," : "")}}
                    { "id": "b{{i}}", "version": "2.0", "updatedAt": 1, "urls": [ { "url": "ftp://files.example/{{i}}" } ] } ],
                  "romFiles": {{(withRoms ? "" : "[], \"unused\": ")}}[ {{(twoRoms ? $"{{ \"id\": \"n{i}\", \"version\": \"sample_{i}_new\", \"updatedAt\": 9, \"urls\": [ {{ \"url\": \"https://www.vpforums.org/index.php?app=downloads&showfile={i + 1000}\" }} ] }}," : "")}}
                    { "id": "r{{i}}", "version": "sample_{{i}}", "updatedAt": 1,
                      "urls": [ { "url": "{{(romsNeedLogin ? $"https://pinballnirvana.com/forums/resources/sample.{i}/" : $"https://www.vpforums.org/index.php?app=downloads&showfile={i}")}}" } ] } ]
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

    /// <summary>A picture host: every address is the same small picture, except those with "missing" in them.</summary>
    public sealed class PictureHost(byte[] png) : HttpMessageHandler
    {
        public int Requests;

        /// <summary>What a test answers itself, or null for the usual picture.</summary>
        public Func<Uri, HttpResponseMessage?>? Answer { get; set; }

        /// <summary>The same for a test that has to see more of the request than its address.</summary>
        public Func<HttpRequestMessage, Task<HttpResponseMessage?>>? AnswerRequest { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Interlocked.Increment(ref Requests);
            if (AnswerRequest is { } answer && await answer(request) is { } seen)
            {
                return seen;
            }

            if (Answer?.Invoke(request.RequestUri!) is { } own)
            {
                return own;
            }

            return request.RequestUri!.AbsolutePath.Contains("missing", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) };
        }
    }
}

public sealed class BrowseWindowTests
{
    internal static List<Button> Cards(MainWindow window) => window.All<Button>("card").ToList();

    /// <summary>
    /// One card of the grid, once the grid has built that many: the cards come a moment after the count above them.
    /// A table's page that covers the grid is left first, the way a player would.
    /// </summary>
    internal static Button Card(MainWindow window, int index)
    {
        Back(window);
        Assert.True(Ui.PumpUntil(() => Cards(window).Count > index), $"The grid has {Cards(window).Count} cards, so there is no card {index}.");
        return Cards(window)[index];
    }

    /// <summary>Leaves a table's page, when one is open.</summary>
    internal static void Back(MainWindow window)
    {
        if (window.FindControl<Grid>("TablePage")!.IsVisible)
        {
            Ui.Click(window, window.FindControl<Button>("BackButton")!);
        }
    }

    private static string Text(MainWindow window, string name) => window.FindControl<TextBlock>(name)!.Text ?? "";

    [Fact]
    public Task TheGridShowsTheTablesWithTheirPicturesAndOnlyBuildsWhatIsOnScreen() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(600)));
        var window = rig.OpenMain();

        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0), "No cards appeared.");
        Assert.Equal("600 tables", Text(window, "ResultCount"));
        Assert.True(Ui.PumpUntil(() => !window.FindControl<TextBlock>("LoadingText")!.IsVisible), "The list still says that it is loading.");

        // 1360 wide, less the grid's padding, fits seven cards to a row.
        Assert.Equal(86, ((MainViewModel)window.DataContext!).Rows.Count);
        var cards = Cards(window);
        Assert.Equal("Sample Table 0001", cards[0].All<TextBlock>().First(text => text.FontSize == 13 && text.IsVisible).Text);
        Assert.InRange(cards.Count, 10, 40);

        // The cards on screen get their pictures; the hundreds below them are not fetched.
        Assert.True(Ui.PumpUntil(() => cards[0].All<Image>().Single().Source is not null), "The first card has no picture.");
        Assert.InRange(rig.Host.Requests, 10, 60);

        // The one game whose picture cannot be had shows its name in the picture's place.
        Assert.True(Ui.PumpUntil(() => cards[1].All<TextBlock>().First().IsVisible), "The card without a picture shows no name.");
        Assert.Null(cards[1].All<Image>().Single().Source);
    });

    [Fact]
    public Task TypingInTheSearchBoxNarrowsTheGrid() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(200)));
        var window = rig.OpenMain();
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
        Assert.True(Ui.PumpUntil(() => window.ShownTexts().Contains("No tables match your search")));
        Assert.Empty(Cards(window));
    });

    [Fact]
    public Task ClickingACardShowsItsPictureAndFilesAndALinkOpensItsPage() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0));
        Assert.False(window.FindControl<Grid>("TablePage")!.IsVisible);

        var card = Card(window, 2);
        Ui.Click(window, card);

        var title = window.FindControl<TextBlock>("DetailTitle")!;
        Assert.True(Ui.PumpUntil(() => title.IsEffectivelyVisible && title.Text == "Sample Table 0003"), title.Text);
        Assert.Contains("selected", card.Classes);
        Assert.True(Ui.PumpUntil(() => window.FindControl<Image>("DetailPreview")!.Source is not null), "The large picture did not load.");

        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        var texts = detail.ShownTexts();
        Assert.Contains("Eastwick · 1973 · Solid state · 4 players · Designed by Ada Fields", window.FindControl<Grid>("TablePage")!.ShownTexts());
        Assert.Contains("TABLES", texts);
        Assert.Contains("Version 1.3", texts);
        Assert.Contains("by quillmaker · updated Jan 2026 · VR", texts);
        Assert.Contains("BACKGLASSES", texts);
        Assert.Contains("ROMS", texts);
        Assert.Contains("sample_3.zip", texts);

        // The backglass's address is not a web page, so it is listed without a button. The ROM's page has nothing
        // to read, so its row has no link to it beside Download.
        Assert.Contains("No working link listed", texts);
        var links = detail.Shown<Button>("link");
        Assert.Equal(
            ["Open on vpuniverse.com", "Open on tables.example", "Look for it on VPUniverse"],
            links.Select(button => button.Content as string));

        // Only the files on member sites can be downloaded here.
        Assert.Equal(2, detail.Shown<Button>("accent").Count(button => button.Content as string == "Download"));

        Ui.Click(window, links[1]);
        Assert.Equal([new Uri("https://tables.example/files/3")], rig.LinksOnceOpened());
    });

    [Fact]
    public Task WhenTheListCannotBeDownloadedTheWindowSaysSoAndTryAgainLoadsIt() => Ui.Run(() =>
    {
        var attempts = 0;
        using var rig = new Rig(_ => ++attempts == 1
            ? Task.FromException<GameCatalog>(new HttpRequestException("offline"))
            : Task.FromResult(Rig.Catalog(12)));
        var window = rig.OpenMain();

        var error = window.FindControl<TextBlock>("ErrorText")!;
        Assert.True(Ui.PumpUntil(() => error.IsEffectivelyVisible), "No error is shown.");
        Assert.StartsWith("The table list could not be downloaded.", error.Text);
        Assert.Empty(Cards(window));

        Ui.Click(window, window.Shown<Button>("accent").Single());

        Assert.True(Ui.PumpUntil(() => Text(window, "ResultCount") == "12 tables" && Cards(window).Count >= 10), $"{Cards(window).Count} cards after trying again.");
        Assert.False(error.IsEffectivelyVisible);
    });

    [Fact]
    public Task TheSettingsButtonOpensTheSettings() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(3)));
        var window = rig.OpenMain();

        Ui.Click(window, window.FindControl<Button>("SettingsButton")!);

        Assert.Equal([SettingsTab.Logins], rig.OpenedSettings);
    });

    /// <summary>
    /// Draws the windows and saves the pictures, for looking at the design. Runs only when asked:
    /// VPXSTUDIO_SHOT is the folder to write to, VPXSTUDIO_SHOT_CATALOG a real copy of the list to read,
    /// VPXSTUDIO_SHOT_QUERY what to type into the search box (optional). Nothing is downloaded from a member site.
    /// </summary>
    [Fact]
    public Task SavesPicturesOfTheWindowsWhenAsked() => Ui.Run(() =>
    {
        var shots = Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT");
        var catalog = Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_CATALOG");
        if (string.IsNullOrEmpty(shots) || string.IsNullOrEmpty(catalog))
        {
            return;
        }

        Directory.CreateDirectory(shots);
        var root = Directory.CreateTempSubdirectory("vpxstudio-shot-").FullName;
        try
        {
            var settings = SettingsStore.Load(Path.Combine(root, "settings.json"));
            settings.Update(current => current.TablesFolder = root);
            using var accounts = new SiteAccounts(settings, new InMemorySecretStore(), site => new StandInSite(site));
            var services = new AppServices(
                cancel => GameCatalog.LoadAsync(catalog, cancel),
                new Thumbnails(new ImageCache(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, Path.Combine(root, "previews"))),
                settings,
                accounts,
                Path.Combine(root, "work"),
                new HttpClient(new StandInSite(KnownSites.VpUniverse)));
            services.LatestRelease = _ => Task.FromResult<VpxRelease?>(Rig.Release(7482, "Visual Pinball X 10.9.0 Release Candidate 4"));

            // The picture never looks at the real Downloads folder or the real trash: both are folders of its own.
            var downloads = Directory.CreateDirectory(Path.Combine(root, "Downloads")).FullName;
            services.DetectDownloadsFolder = () => downloads;
            services.HandoffInterval = TimeSpan.FromMilliseconds(60);
            services.TrashAvailable = false;
            services.MoveToTrash = _ => Task.FromResult(false);
            settings.Update(current => current.VisualPinballPath = Rig.WriteProgram(Path.Combine(root, "install", "VPinballX_BGFX"), 7328));
            var viewModel = new MainViewModel(services);
            var window = Ui.Show(new MainWindow { DataContext = viewModel, Width = 1360, Height = 860 });
            services.OpenSettings = _ => Task.CompletedTask;
            services.OpenSetup = () => Task.CompletedTask;
            _ = viewModel.LoadAsync();
            Assert.True(Ui.PumpUntil(() => Cards(window).Count > 0, 20));

            if (Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_QUERY") is { Length: > 0 } query)
            {
                window.KeyTextInput(query);
                Ui.Pump(0.5);
            }

            if (Cards(window).Count > 0)
            {
                // The first table shown is made one of the user's own, so its play button is in the picture.
                var first = viewModel.Rows[0].Cards[0].Game;
                var folder = Directory.CreateDirectory(Path.Combine(root, VpxStudio.Core.Install.TableFolders.StandardName(first))).FullName;
                File.WriteAllBytes(Path.Combine(folder, VpxStudio.Core.Install.TableFolders.StandardName(first) + ".vpx"), []);
                Ui.Wait(viewModel.RefreshLibraryAsync());

                // A download of the second table shown lies in the Downloads folder, so the strip has an offer in it.
                if (viewModel.Rows[0].Cards.Count > 1)
                {
                    var second = VpxStudio.Core.Install.TableFolders.StandardName(viewModel.Rows[0].Cards[1].Game);
                    File.WriteAllBytes(Path.Combine(downloads, second + " v2.0.vpx.zip"), StandInSite.Zip((second + " v2.0.vpx", StandInSite.Bytes("table"))));
                    Ui.PumpUntil(() => viewModel.Arrivals.HasItems, 5);
                }

                Ui.Click(window, Card(window, 0));
            }

            Ui.PumpUntil(() => Cards(window).Take(10).All(card => card.All<Image>().Single().Source is not null)
                && viewModel.Selected is null or { IsLoadingPreview: false }, 30);
            Ui.Pump(1);
            foreach (var (name, width, height) in new[] { ("table-small", window.MinWidth, window.MinHeight), ("table-large", 1920, 1080), ("table", 1360, 860) })
            {
                (window.Width, window.Height) = (width, height);
                Ui.Pump(0.4);
                Save(window, Path.Combine(shots, name + ".png"));
            }

            Ui.Click(window, window.FindControl<Button>("PictureButton")!);
            Save(window, Path.Combine(shots, "picture.png"));
            viewModel.BackCommand.Execute(null);
            Back(window);
            Save(window, Path.Combine(shots, "browse.png"));
            viewModel.IsViewing = true;
            Ui.Pump(0.2);

            // The tips about the machine's own software, when the table shown has any.
            if (window.FindControl<StackPanel>("TipsPanel") is { IsEffectivelyVisible: true })
            {
                var pane = window.FindControl<ScrollViewer>("DetailScroll")!;
                pane.Offset = new Avalonia.Vector(0, 440);
                Ui.Pump(0.3);
                Save(window, Path.Combine(shots, "tips.png"));
                pane.Offset = default;
                Ui.Pump(0.2);
            }

            // The question a table's row asks before it is removed.
            if (window.FindControl<ScrollViewer>("DetailScroll")!.Shown<Button>("link").FirstOrDefault(button => button.Content as string == "Remove") is { } remove)
            {
                Ui.Click(window, remove);
                Ui.PumpUntil(() => window.FindControl<ScrollViewer>("DetailScroll")!.Shown<Button>("accent").Any(button => button.Content as string == "Remove it"));
                Save(window, Path.Combine(shots, "remove.png"));
                Ui.Click(window, window.FindControl<ScrollViewer>("DetailScroll")!.Shown<Button>("link").First(button => button.Content as string == "Keep it"));
            }

            // A download with no login saved: the stand-in site is never reached, the row says what is missing.
            var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
            if (detail.Shown<Button>("accent").FirstOrDefault() is { } download)
            {
                Ui.Click(window, download);
                Ui.PumpUntil(() => detail.Shown<Button>("link").Any(button => (button.Content as string)?.StartsWith("Add your", StringComparison.Ordinal) == true));
                detail.Shown<Button>("link").First(button => (button.Content as string)?.StartsWith("Add your", StringComparison.Ordinal) == true).BringIntoView();
                Save(window, Path.Combine(shots, "download.png"));
            }

            Ui.Wait(accounts.SaveAndSignInAsync(KnownSites.VpUniverse, StandInSite.Member, StandInSite.Password));
            var logins = Ui.Show(new SettingsWindow { DataContext = new SettingsViewModel(services), Width = 620, Height = 700 });
            Save(logins, Path.Combine(shots, "settings-logins.png"));
            logins.Close();
            var visualPinball = Ui.Show(new SettingsWindow { DataContext = new SettingsViewModel(services, SettingsTab.VisualPinball), Width = 620, Height = 700 });
            Save(visualPinball, Path.Combine(shots, "settings-visual-pinball.png"));
            visualPinball.Close();
            settings.Update(current => current.VisualPinballPath = null);
            Ui.Wait(services.Vpx.CheckAsync());
            Save(Ui.Show(new SetupWindow { DataContext = new SetupViewModel(services) }), Path.Combine(shots, "setup.png"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    });

    internal static void Save(Window window, string path)
    {
        Ui.Pump(0.4);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(path, new PngBitmapEncoderOptions());
    }
}
