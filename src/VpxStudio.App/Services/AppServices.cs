using VpxStudio.Core.Catalog;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Online;
using VpxStudio.Core.Play;
using VpxStudio.Core.Recording;
using VpxStudio.Core.Settings;
using VpxStudio.App.ViewModels;
using VpxStudio.Core.Sites;
using VpxStudio.Core.Updates;
using VpxStudio.Core.Vpx;

namespace VpxStudio.App.Services;

public enum SettingsTab
{
    Logins,
    VisualPinball,
    Achievements,
    Recording,
    App,
}

/// <summary>What the windows work with. Built once before the first window; tests build their own with stand-ins.</summary>
public sealed class AppServices
{
    private TableMatcher? _matcher;

    public AppServices(
        Func<CancellationToken, Task<GameCatalog>> loadCatalog,
        Thumbnails thumbnails,
        SettingsStore settings,
        SiteAccounts accounts,
        string workFolder,
        HttpClient http,
        Uri? releasesSource = null,
        string? pendingFile = null)
    {
        _pendingFile = pendingFile ?? Path.Combine(workFolder, "pending-downloads.json");
        var releases = new VpxReleases(http, releasesSource);
        LatestRelease = cancel => releases.LatestAsync(VpxReleases.ThisPlatform, cancel);
        InstallVpx = (release, folder, progress) => VpxInstaller.InstallAsync(http, release, folder, Path.Combine(workFolder, "visual-pinball"), progress);
        var updates = new AppReleases(http, Uri.TryCreate(Environment.GetEnvironmentVariable("VPXSTUDIO_UPDATE_API"), UriKind.Absolute, out var standIn) ? standIn : null);
        LatestApp = kind => updates.LatestAsync(kind);
        InstallApp = (release, install, progress) => AppUpdater.InstallAsync(http, release, install, Path.Combine(workFolder, "update"), progress);
        LatestVpmu = cancel => Vpmu.LatestAsync(http, VpxReleases.ThisPlatform, cancel: cancel);
        InstallVpmu = (release, program, settingsFile, progress) => Vpmu.InstallAsync(http, release, program, settingsFile, Path.Combine(workFolder, "vpmu"), progress);
        InstallScriptFix = (table, fix) => ScriptFixes.InstallAsync(http, table, fix);
        FindVpmuLibrary = () => InstalledVpmu() is null ? null : Vpmu.LibraryFor(settings.Read(current => current.VisualPinballPath), FindControlsFile());
        ReadVpmuVerdicts = () => Vpmu.VerdictsAsync(settings.Read(current => current.VisualPinballPath), FindControlsFile());
        MakeVpmuGame = (settingsFile, software, rom, folder) => Vpmu.MakeGameAsync(settingsFile, software, rom, folder, path => MoveToTrash(path));
        WorkFolder = workFolder;
        _http = http;
        LoadCatalog = loadCatalog;
        Thumbnails = thumbnails;
        Settings = settings;
        Accounts = accounts;
        ScreenScraper = new ScreenScraperAccount(new ScreenScraper(http), settings, accounts.Secrets);
        Online = new OnlineAccount(new OnlineServer(http), settings, accounts.Secrets);
        Art = new ArtFetcher(http, cancel => LoadMedia(cancel), ScreenScraper, PictureTurner.HalfTurn);
        ArtLog = new ArtLog(Path.Combine(Path.GetDirectoryName(_pendingFile)!, "pictures-asked.json"), () => Now());
        Backglasses = new BackglassQueue(this, Path.Combine(Path.GetDirectoryName(_pendingFile)!, "backglass-queue.json"));
        Loudness = new LoudnessLog(Path.Combine(Path.GetDirectoryName(_pendingFile)!, "loudness.json"));
        Plays = new PlayLog(Path.Combine(Path.GetDirectoryName(_pendingFile)!, "plays.jsonl"));
        Proofs = new ScoreProofs(Path.Combine(Path.GetDirectoryName(_pendingFile)!, "best-games"));
        Outbox = new ScoreOutbox(Online, settings, Proofs, Path.Combine(Path.GetDirectoryName(_pendingFile)!, "to-send.json"));
        UnlockLog = new UnlockLog(Path.Combine(Path.GetDirectoryName(_pendingFile)!, "achievements.jsonl"));
        Unlocks = new UnlockQueue(() => _ = Task.Run(() =>
        {
            if (!Settings.Read(current => current.MuteUnlocks))
            {
                PlayUnlockSound(Settings.Read(current => current.VisualPinballPath), Settings.Read(current => current.UnlockVolume));
            }
        }));
        Pictures = new ArtKeeper(this);
        Downloads = new DownloadService(accounts, settings, () => Volatile.Read(ref _matcher), workFolder, game => Roms.For(game, game.RomNames).Select(set => set.Id).ToList());
    }

    public Func<CancellationToken, Task<GameCatalog>> LoadCatalog { get; }
    public Thumbnails Thumbnails { get; }

    /// <summary>Where files are kept while something is being done with them. It is emptied at each start.</summary>
    public string WorkFolder { get; }
    public SettingsStore Settings { get; }
    public SiteAccounts Accounts { get; }
    public DownloadService Downloads { get; }

    /// <summary>Shows everything one table author made, in the grid.</summary>
    public Action<string> ShowAuthor { get; set; } = _ => { };

    /// <summary>Who made the tables in the list.</summary>
    public TableAuthors Authors { get; set; } = TableAuthors.Empty;

    /// <summary>Where the sites have the ROMs the table list has no link for.</summary>
    public RomPages RomPages { get; set; } = RomPages.BuiltIn;

    /// <summary>Gets the pictures and videos the tables don't have, by itself.</summary>
    public ArtKeeper Pictures { get; }

    /// <summary>Every game played from the app, with its score.</summary>
    public PlayLog Plays { get; }

    /// <summary>The recordings of the best games.</summary>
    public ScoreProofs Proofs { get; }

    /// <summary>Turns the sound set of a table on or off, and gives it as it is then. Call it from a worker.</summary>
    public SoundSet? SwitchSoundSet(LocalTable table)
    {
        if (IsVisualPinballRunning())
        {
            throw new InvalidOperationException("Visual Pinball is running. Close it first, then try again.");
        }

        try
        {
            if (SoundSet.Find(table) is not { } set)
            {
                return null;
            }

            var on = !set.IsOn;
            set = set.Turn(on);
            while (!on && SoundSet.Find(table) is { IsOn: true } other)
            {
                // Visual Pinball looks in a second place, and would play the one there instead.
                set = other.Turn(false);
            }

            return set;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The sound set could not be switched: {error.Message}");
        }
    }

    /// <summary>Turns the colors of a table's score display on or off, and gives them as they are then. Call it from a worker.</summary>
    public DisplayColors? SwitchDisplayColors(LocalTable table)
    {
        if (IsVisualPinballRunning())
        {
            throw new InvalidOperationException("Visual Pinball is running. Close it first, then try again.");
        }

        try
        {
            if (DisplayColors.Find(table) is { } colors)
            {
                colors.Turn(!colors.IsOn);
            }

            return DisplayColors.Find(table);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The display colors could not be switched: {error.Message}");
        }
    }

    /// <summary>
    /// Which entry of the table list a table is, or null when that can't be told. The boards are kept by it. For a table the
    /// app didn't install, the file's name has to say it.
    /// </summary>
    public string? ReleaseOf(LocalTable table) => table.InstalledFile?.Id ?? (Library.VersionOf(table.TablePath) is { IsNewer: false } known ? known.File.Id : null);

    /// <summary>Sends games to the server, once the player has turned that on.</summary>
    public ScoreOutbox Outbox { get; }

    /// <summary>The player's own scores on a table, the best one first. It touches the disk: call it from a worker.</summary>
    public IReadOnlyList<HighScore> ScoresOf(LocalTable table)
    {
        try
        {
            return HighScores.Of(Plays.Read(), table.TablePath, table.InstalledFile?.Id);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>What the player has reached on the game of a table. It touches the disk: call it from a worker.</summary>
    public Reached ReachedOn(LocalTable table, string? gameId)
    {
        try
        {
            var program = Settings.Read(settings => settings.VisualPinballPath);
            var plays = Plays.Read();
            var tables = gameId is null ? [table] : Library.For(gameId) is { Count: > 0 } all ? all : [table];
            return Reached.In(TableProgress.Read(program, tables, gameId, plays, UnlockLog.Read(), tables.Any(one => TableProgress.HasList(program, one, plays))));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    /// <summary>Every achievement unlocked so far.</summary>
    public UnlockLog UnlockLog { get; }

    /// <summary>Shows the achievements that were just unlocked, in whichever window is in front.</summary>
    public UnlockQueue Unlocks { get; }

    /// <summary>The scores to beat in the game that is being played.</summary>
    public ChaseBanner Chase { get; } = new();

    /// <summary>Plays the sound of an unlocked achievement with a Visual Pinball's library. Tests put a silent one here.</summary>
    public Action<string?, int> PlayUnlockSound { get; set; } = UnlockSound.Play;

    /// <summary>The tables ScreenScraper had nothing for.</summary>
    public ArtLog ArtLog { get; }

    /// <summary>Loads the list of pictures and videos that can be downloaded for tables.</summary>
    public Func<CancellationToken, Task<MediaIndex>> LoadMedia { get; set; } = _ => Task.FromResult(MediaIndex.Empty);

    private Task<MediaIndex>? _media;

    /// <summary>The list of pictures, loaded once. The next one to ask tries again when it can't be loaded.</summary>
    public Task<MediaIndex> MediaAsync()
    {
        if (_media is null or { IsFaulted: true } or { IsCanceled: true })
        {
            _media = Task.Run(() => LoadMedia(CancellationToken.None));
        }

        return _media;
    }

    /// <summary>Loads what is known about the real machines. It is only asked for once a table is opened.</summary>
    public Func<CancellationToken, Task<MachineFactsIndex>> LoadMachines { get; set; } = _ => Task.FromResult(MachineFactsIndex.Empty);

    private Task<MachineFactsIndex>? _machines;

    /// <summary>What is known about the real machines, loaded once. Nothing is known when it can't be loaded; the next table asks again.</summary>
    public Task<MachineFactsIndex> MachinesAsync()
    {
        if (_machines is null or { IsFaulted: true } or { IsCanceled: true })
        {
            _machines = Task.Run(() => LoadMachines(CancellationToken.None));
        }

        return _machines;
    }

    /// <summary>
    /// Loads the list of corrected scripts. On Windows every script runs as it is, so there it is empty.
    /// </summary>
    public Func<CancellationToken, Task<ScriptFixes>> LoadScriptFixes { get; set; } = _ => Task.FromResult(ScriptFixes.Empty);

    /// <summary>The corrected scripts, once their list is in.</summary>
    public ScriptFixes ScriptFixes { get; set; } = ScriptFixes.Empty;

    /// <summary>Downloads a corrected script and puts it beside its table.</summary>
    public Func<string, ScriptFix, Task> InstallScriptFix { get; }

    /// <summary>Asks which game each of these tables is. The main window sets it.</summary>
    public Func<IReadOnlyList<LocalTable>, Task> OpenMatch { get; set; } = _ => Task.CompletedTask;

    /// <summary>The player's online account.</summary>
    public OnlineAccount Online { get; }

    /// <summary>Called when the player has signed in or out, or has other initials. The main window's view model sets it.</summary>
    public Action OnlineChanged { get; set; } = () => { };

    /// <summary>Opens the window of the online account. The main window sets it.</summary>
    public Func<Task> OpenOnline { get; set; } = () => Task.CompletedTask;

    /// <summary>The user's ScreenScraper login, a second source of pictures.</summary>
    public ScreenScraperAccount ScreenScraper { get; set; }

    /// <summary>Downloads the pictures that tables don't have yet.</summary>
    public ArtFetcher Art { get; set; }

    private readonly HttpClient _http;
    private Manuals? _manuals;

    /// <summary>Downloads the manuals of real machines.</summary>
    public Manuals Manuals => _manuals ??= new Manuals(_http, ScreenScraper, Path.Combine(WorkFolder, "manuals"));

    /// <summary>Opens a file with the program the user has for it. The main window sets it.</summary>
    public Func<string, Task> OpenFile { get; set; } = _ => Task.CompletedTask;

    /// <summary>Opens the wheel view, on a table when one is given. The main window sets it.</summary>
    public Action<string?> OpenWheel { get; set; } = _ => { };

    /// <summary>Matches tables on disk to the loaded list; set once the list is in.</summary>
    public TableMatcher? Matcher
    {
        get => Volatile.Read(ref _matcher);
        set => Volatile.Write(ref _matcher, value);
    }

    private LocalLibrary _library = LocalLibrary.Empty;
    private int _playing;

    /// <summary>The tables on this computer, as last read.</summary>
    public LocalLibrary Library
    {
        get => Volatile.Read(ref _library);
        set => Volatile.Write(ref _library, value);
    }

    private RomCatalog _roms = RomCatalog.Empty;

    /// <summary>The emulator's own list of ROMs, read from the Visual Pinball install. Empty until read, or when the install has none.</summary>
    public RomCatalog Roms
    {
        get => Volatile.Read(ref _roms);
        set => Volatile.Write(ref _roms, value);
    }

    /// <summary>The program the ROM list was last read for, so it is read again only when the install changes.</summary>
    public string? RomsReadFor { get; set; }

    /// <summary>Reads the Tables folder. It touches the disk: call it from a worker. Tests put a slow one here.</summary>
    public Func<string?, TableMatcher, LocalLibrary> ScanTables { get; set; } = LocalLibrary.Scan;

    /// <summary>Where the tables are kept between two starts, so that they can be shown before the folder has been read.</summary>
    public string LibraryFile => Path.Combine(Path.GetDirectoryName(WorkFolder)!, "tables.json");

    /// <summary>Reads the Tables folder again and updates what the window shows. The main window's view model sets it.</summary>
    public Func<Task> RefreshLibrary { get; set; } = () => Task.CompletedTask;

    /// <summary>Starts Visual Pinball on a table and waits for it to close. Tests put a stand-in here.</summary>
    public Func<string, string, string?, IReadOnlyDictionary<string, string>?, Task<int>> PlayTable { get; set; } = (program, table, liveRequest, variables) => TableLauncher.PlayAsync(program, table, liveRequest, variables);

    /// <summary>The app's own copy of the plugin for Visual Pinball, or null when it came without one. Tests put one of their own here.</summary>
    public Func<string?> FindLivePlugin { get; set; } = () => LivePlugin.Source(AppContext.BaseDirectory);

    /// <summary>The folder with the app's own copy of what records a game, or null where games can't be recorded.</summary>
    public Func<string?> FindRecorder { get; set; } = () => GameRecorder.Source(AppContext.BaseDirectory);

    /// <summary>Tells the player that a recording has started or ended.</summary>
    public RecordingNotice Recording { get; } = new();

    /// <summary>The recorder of the game that is being played, if there is one.</summary>
    public GameRecorder? Recorder { get; set; }

    /// <summary>Where recordings go.</summary>
    public string RecordingFolder => Settings.Read(settings => settings.RecordingFolder) ?? DefaultRecordingFolder;

    /// <summary>What the recorder did during the last game.</summary>
    public string RecordingLog => Path.Combine(Path.GetDirectoryName(WorkFolder)!, "logs", "recording.log");

    public static string DefaultRecordingFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } videos ? videos : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "VPX Studio");

    /// <summary>
    /// True when achievements can be shown while a table is played but the user has not been asked yet. It touches the
    /// disk: call it from a worker.
    /// </summary>
    public bool ShouldOfferLive() => Settings.Read(settings => settings.ShowLive) is null && FindLivePlugin() is not null && FindControlsFile() is not null;

    /// <summary>
    /// Puts the plugin into Visual Pinball when the user wants it and it is not there, or not this version. Gives what went
    /// wrong, or null. It touches the disk: call it from a worker, and not while Visual Pinball runs.
    /// </summary>
    /// <param name="isNeeded">Whether the game needs the plugin for something other than achievements.</param>
    public string? PrepareLive(bool isNeeded = false)
    {
        var program = Settings.Read(settings => settings.VisualPinballPath);
        if ((!isNeeded && Settings.Read(settings => settings.ShowLive) != true) || program is null || FindLivePlugin() is not { } source)
        {
            return null;
        }

        if (FindControlsFile() is not { } file)
        {
            return "Start Visual Pinball once, so that it has a settings file, and try again.";
        }

        try
        {
            if (!LivePlugin.IsReady(program, source, file))
            {
                LivePlugin.Install(program, source, file);
            }

            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"The plugin could not be added to Visual Pinball: {error.Message}";
        }
    }

    /// <summary>
    /// Gets ready to hide the display that a table draws, when the player wants that. Gives the script the plugin is to run, or null.
    /// It touches the disk: call it from a worker, and not while Visual Pinball runs.
    /// </summary>
    public string? PrepareDisplay(string program, LocalTable table)
    {
        try
        {
            if (!TableDisplays.HidesTableDisplay(table) || !CanHideDisplays(program) || TableDisplays.OwnOf(table.TablePath) is not { Count: > 0 } own || PrepareLive(isNeeded: true) is not null)
            {
                return null;
            }

            Directory.CreateDirectory(WorkFolder);
            var script = Path.Combine(WorkFolder, "display.vbs");
            File.WriteAllText(script, TableDisplays.ScriptFor(own));
            return script;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The table shows both displays then, as it does without the app.
            return null;
        }
    }

    /// <summary>True when the plugin is there and Visual Pinball is new enough to let it hide a table's display.</summary>
    public bool CanHideDisplays(string? program) =>
        program is not null && FindLivePlugin() is not null && VpxVersion.FromProgram(program) is { Revision: >= TableDisplays.FirstRevision };

    /// <summary>Asks VPMU's release page for its newest version. Tests put their own answer here.</summary>
    public Func<CancellationToken, Task<VpmuRelease?>> LatestVpmu { get; set; }

    /// <summary>Installs a version of VPMU for a Visual Pinball program and its settings file.</summary>
    public Func<VpmuRelease, string, string, IProgress<VpxInstallStage>?, Task> InstallVpmu { get; set; }

    /// <summary>Why VPMU can't run on this computer, or null.</summary>
    public Func<string?> WhyNoVpmu { get; set; } = Vpmu.WhyNotHere;

    /// <summary>Makes a game file: the settings file, the maker's software, the name the table asks for and the table's folder.</summary>
    public Func<string, string, string, string, Task> MakeVpmuGame { get; set; } = (_, _, _, _) => Task.CompletedTask;

    /// <summary>Asks the user for the maker's software for a machine. The main window sets it.</summary>
    public Func<Task<string?>> PickGameSoftware { get; set; } = () => Task.FromResult<string?>(null);

    /// <summary>
    /// The library of the VPMU that Visual Pinball has, which runs its machines without a window too, or null. It touches
    /// the disk: call it from a worker. Tests put a stand-in here.
    /// </summary>
    public Func<string?> FindVpmuLibrary { get; set; }

    /// <summary>The VPMU that Visual Pinball has, or null. It touches the disk: call it from a worker.</summary>
    public Version? InstalledVpmu() => Vpmu.Installed(Settings.Read(settings => settings.VisualPinballPath), FindControlsFile());

    /// <summary>Installs the newest VPMU and gives its version. Not while Visual Pinball runs.</summary>
    public async Task<Version> InstallNewestVpmuAsync(IProgress<VpxInstallStage>? progress)
    {
        var (program, file) = PlacesForVpmu();
        if (WhyNoVpmu() is { } reason)
        {
            throw new VpxInstallException(reason);
        }

        VpmuRelease release;
        try
        {
            release = await LatestVpmu(CancellationToken.None).ConfigureAwait(false) ?? throw new VpxInstallException("VPMU has no version for this kind of computer.");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            throw new VpxInstallException("VPMU could not be downloaded. Check your internet connection.");
        }

        await InstallVpmu(release, program, file, progress).ConfigureAwait(false);
        return release.Version;
    }

    public Task RemoveVpmuAsync() => Vpmu.RemoveAsync(PlacesForVpmu().SettingsFile);

    /// <summary>
    /// Makes the game file a table asks for from a machine's SD card image and puts it in the table's folder. VPMU makes it,
    /// so VPMU is installed first when Visual Pinball does not have it yet. Not while Visual Pinball runs.
    /// </summary>
    /// <param name="software">The card image.</param>
    /// <param name="rom">The name the table asks for.</param>
    /// <param name="tableFolder">The table's folder.</param>
    /// <param name="progress">Told how the install of VPMU goes, when there is one.</param>
    /// <param name="making">Called when the making itself begins, after any install.</param>
    public async Task MakeGameFileAsync(string software, string rom, string tableFolder, IProgress<VpxInstallStage>? progress = null, Action? making = null)
    {
        var (_, file) = PlacesForVpmu();
        if (InstalledVpmu() is null)
        {
            await InstallNewestVpmuAsync(progress).ConfigureAwait(false);
            making?.Invoke();
        }

        await MakeVpmuGame(file, software, rom, tableFolder).ConfigureAwait(false);
    }

    private (string Program, string SettingsFile) PlacesForVpmu()
    {
        if (IsVisualPinballRunning())
        {
            throw new VpxInstallException("Visual Pinball is running. Close it, then try again.");
        }

        return Settings.Read(settings => settings.VisualPinballPath) is { Length: > 0 } program && FindControlsFile() is { } file
            ? (program, file) : throw new VpxInstallException("Start Visual Pinball once, so that it has a settings file, and try again.");
    }

    /// <summary>The time now. Tests set it, so that "2 days ago" means something.</summary>
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>True when removed tables can go to the system's trash. Read once, off the window's thread.</summary>
    public bool TrashAvailable { get; set; } = Trash.IsAvailable();

    /// <summary>Moves a file or folder to the trash; false when the system would not take it. Tests put a stand-in here.</summary>
    public Func<string, Task<bool>> MoveToTrash { get; set; } = Trash.MoveAsync;

    /// <summary>
    /// True while any Visual Pinball is open, also one this app did not start: it writes the machine's memory
    /// when it closes. Tests put a stand-in here.
    /// </summary>
    public Func<bool> IsVisualPinballRunning { get; set; } = TableLauncher.IsAnyRunning;

    /// <summary>Runs a machine's software for a moment, without a window or sound. Tests put a stand-in here.</summary>
    public MachineRunner RunMachine { get; set; } = MachineProcess.RunAsync;

    /// <summary>Asks the emulator whether ROMs are complete. Tests put a stand-in here.</summary>
    public RomAuditor AuditRoms { get; set; } = RomAudit.RunAsync;

    /// <summary>Corrects chips that are known to have a byte read wrong. Tests put one with made-up chips here.</summary>
    public RomRepair RomRepair { get; set; } = RomRepair.BuiltIn;

    /// <summary>
    /// What the emulator can do with a ROM that was put in a table's folder, once a chip that can be corrected has been,
    /// and whether there was one.
    /// </summary>
    public async Task<(RomState State, bool Corrected)> FinishRomAsync(string rom, string tableFolder)
    {
        var state = await StateOfRomAsync(rom, tableFolder).ConfigureAwait(false);
        var corrected = state == RomState.WontStart && CorrectRom(rom, tableFolder);
        return (corrected ? await StateOfRomAsync(rom, tableFolder).ConfigureAwait(false) : state, corrected);
    }

    /// <summary>
    /// Sets up the machine of a table whose ROM was just installed, when it is one that takes no coins before that.
    /// True when it was set up. A machine that could not be set up keeps the offer on its table.
    /// </summary>
    /// <param name="rom">The ROM that was installed.</param>
    /// <param name="tableFolder">The folder it went to.</param>
    /// <param name="starting">Told when a setup begins, which takes a while.</param>
    public async Task<bool> SetUpAfterRomAsync(string rom, string tableFolder, IProgress<bool>? starting = null)
    {
        var program = Settings.Read(settings => settings.VisualPinballPath);
        var vpmu = FindVpmuLibrary();
        var table = Library.Tables.FirstOrDefault(candidate => candidate.Folder.Equals(tableFolder, StringComparison.Ordinal)
            && rom.Equals(candidate.RequiredRom, StringComparison.OrdinalIgnoreCase) && FirstSetup.IsNeeded(program, candidate, vpmu));
        if (table is null || !TryBeginWork($"setting up the machine of \"{table.Name}\""))
        {
            return false;
        }

        SetupUnderway? setup = null;
        var (done, why) = (false, (string?)null);
        try
        {
            if (IsVisualPinballRunning())
            {
                return false;
            }

            setup = new SetupUnderway(table.TablePath, FirstSetup.KindOf(program, table, vpmu));
            Setup = setup;
            SetupStarted?.Invoke();
            starting?.Report(true);
            await FirstSetup.RunAsync(program, table, WorkFolder, Now(), RunMachine, setup.Token, vpmu).ConfigureAwait(false);
            done = true;
        }
        catch (OperationCanceledException)
        {
            // The player stopped it on the table's page, which offers it again.
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            why = error is InvalidOperationException ? error.Message : $"The table could not be set up: {error.Message}";
        }
        finally
        {
            Setup = null;
            EndPlaying();
            setup?.End(done, why);
        }

        return done;
    }

    /// <summary>The setup that is being done along with a ROM right now, or null.</summary>
    public SetupUnderway? Setup { get => Volatile.Read(ref _setup); private set => Volatile.Write(ref _setup, value); }

    private SetupUnderway? _setup;

    /// <summary>A setup that nobody pressed a button for has begun. Comes on any thread.</summary>
    public event Action? SetupStarted;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _didNotStart = new(StringComparer.Ordinal);
    private int _firstRuns;

    /// <summary>The tables whose machine did not start when it was run once without a window, since the app was opened.</summary>
    public IReadOnlySet<string> DidNotStart => _didNotStart.Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>What VPMU says of the game files in the player's tables. Tests put a stand-in here.</summary>
    public Func<Task<IReadOnlyDictionary<string, string>>> ReadVpmuVerdicts { get; set; }

    /// <summary>False where no machine is to be started for a first run. Tests that are about something else say so.</summary>
    public bool AllowsFirstRuns { get; set; } = true;

    /// <summary>
    /// Runs a table's machine once without a window or sound, when it has never run, and keeps what it leaves: its memory
    /// and its sound levels. It works on a copy and only adds what the table lacks, so it keeps nobody from playing. It
    /// is not started while a table plays, which needs the computer more.
    /// </summary>
    public async Task<FirstRunResult> FirstRunAsync(LocalTable table)
    {
        if (!AllowsFirstRuns || !FirstRun.IsNeeded(table) || _didNotStart.ContainsKey(table.TablePath) || Volatile.Read(ref _playing) != 0 || IsVisualPinballRunning())
        {
            return FirstRunResult.NotNeeded;
        }

        var result = await FirstRun.RunAsync(MachineProcess.LibraryFor(Settings.Read(settings => settings.VisualPinballPath)), table, WorkFolder, RunMachine).ConfigureAwait(false);
        if (result == FirstRunResult.DidNotStart)
        {
            _didNotStart[table.TablePath] = true;
        }

        return result;
    }

    /// <summary>
    /// Gives every table that was never played its first run, one after another. True when any of them ran, so that the
    /// tables are worth looking over again. A second call while one is under way does nothing.
    /// </summary>
    public async Task<bool> FirstRunsAsync(LocalLibrary library)
    {
        if (Interlocked.CompareExchange(ref _firstRuns, 1, 0) != 0)
        {
            return false;
        }

        try
        {
            FirstRun.ClearLeftovers(WorkFolder);
            var any = false;
            foreach (var table in library.Tables.Where(FirstRun.IsNeeded).ToList())
            {
                any |= await FirstRunAsync(table).ConfigureAwait(false) != FirstRunResult.NotNeeded;
            }

            return any;
        }
        finally
        {
            Volatile.Write(ref _firstRuns, 0);
        }
    }

    /// <summary>The emulator's own sound levels for a table's machine. A table that was never played gets its first run for them.</summary>
    public async Task<MachineMixer?> LevelsOfAsync(LocalTable table)
    {
        await FirstRunAsync(table).ConfigureAwait(false);
        return table.RequiredRom is { } rom ? MachineMixer.Read(MachineMixer.PathFor(table.Folder, rom)) : null;
    }

    /// <summary>
    /// Turns up the machine of a table whose ROM was just installed, when the emulator starts it soft and the table has no
    /// volume of its own yet. True when it was turned up.
    /// </summary>
    public async Task<bool> TurnUpAfterRomAsync(string rom, string tableFolder)
    {
        var table = Library.Tables.FirstOrDefault(candidate => candidate.Folder.Equals(tableFolder, StringComparison.Ordinal) && rom.Equals(candidate.RequiredRom, StringComparison.OrdinalIgnoreCase));
        try
        {
            if (table is null || await LevelsOfAsync(table).ConfigureAwait(false) is not { IsLeftSoft: true } || TableSound.Read(table).Machine is not null)
            {
                return false;
            }

            TableSound.TurnUp(table);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What is said of a ROM whose machine was turned up along with it.</summary>
    internal const string TurnedUpToo = " The emulator plays this machine's sound very softly, so VPX Studio turned it up. You can change that under Preferences, on the Volume page.";

    /// <summary>What is said of a ROM whose machine was set up along with it.</summary>
    internal const string SetUpToo = " This machine takes no coins until it has been set up, so VPX Studio did that too.";

    /// <summary>What is said before a game file is made that VPMU downloads something for.</summary>
    internal const string FetchesPlayer = " VPMU also downloads the player that the game runs on, unless it has it already. It is about 30 MB at most.";

    /// <summary>What is said of a game file whose machine had its own first setup saved along with it.</summary>
    internal const string OwnSetupToo = " A new machine opens its own setup and starts no game until that is saved, so VPX Studio saved it too.";

    /// <summary>Corrects the chips of a ROM in a table's folder. True when there were any to correct.</summary>
    public bool CorrectRom(string rom, string tableFolder) => RomRepair.Repair(tableFolder, [rom, .. Roms.ParentsOf(rom)]);

    /// <summary>A ROM that the emulator could not be asked about counts as complete.</summary>
    private async Task<RomState> StateOfRomAsync(string rom, string tableFolder) =>
        MachineProcess.LibraryFor(Settings.Read(settings => settings.VisualPinballPath)) is { } library
        && await AuditRoms(library, [new RomPlace(rom, Path.Combine(tableFolder, "pinmame"), rom)], CancellationToken.None).ConfigureAwait(false) is [var state] ? state : RomState.Complete;

    /// <summary>Where the backups of the tables' scores and settings are kept: with the app's own settings, not in a cache.</summary>
    public string BackupsFolder => Path.Combine(Path.GetDirectoryName(_pendingFile)!, "backups");

    /// <summary>How loud each machine has been in the player's own games.</summary>
    public LoudnessLog Loudness { get; }

    /// <summary>Fetches the backglasses the player's tables lack, a few a day.</summary>
    public BackglassQueue Backglasses { get; }

    /// <summary>Opens the window that puts right on all tables what takes one press on each. The main window sets it.</summary>
    public Func<Task> OpenFixAll { get; set; } = () => Task.CompletedTask;

    /// <summary>Opens a table's preferences: the settings of the machine it runs. The main window sets it.</summary>
    public Func<LocalTable, Task> OpenPreferences { get; set; } = _ => Task.CompletedTask;

    /// <summary>The file Visual Pinball keeps its controls in, or null when it has not made one yet. Tests put one of their own here.</summary>
    public Func<string?> FindControlsFile { get; set; } = () => VpxInstall.SettingsFile();

    /// <summary>Reads the controllers that are plugged in, or null when there is no Visual Pinball to read them with. Tests put a stand-in here.</summary>
    public Func<string?, IControllerSource?> OpenControllers { get; set; } = program => ControllerProcess.LibraryFor(program) is { } library ? new ControllerProcess(library) : null;

    /// <summary>
    /// Finds what plays videos with a Visual Pinball's libraries, given a file and the most dots its pictures are to be wide, or
    /// null when that Visual Pinball has none. Tests put a stand-in here.
    /// </summary>
    public Func<string?, Func<string, int, IVideoSource>?> FindVideoPlayer { get; set; } =
        program => VideoProcess.FolderFor(program) is { } folder ? (file, width) => new VideoProcess(folder, file, width) : null;

    /// <summary>Opens the window where buttons are given something to do. The main window sets it.</summary>
    public Func<Task> OpenControls { get; set; } = () => Task.CompletedTask;

    /// <summary>Only one table plays at a time. False when one already is.</summary>
    public bool TryBeginPlaying() => TryBegin(null);

    /// <summary>Keeps tables from being played while VPX Studio works on their files. False when a table plays or other work is under way.</summary>
    /// <param name="doing">What is being done, to follow the words "VPX Studio is".</param>
    public bool TryBeginWork(string doing) => TryBegin(doing);

    /// <summary>Why nothing can be started now: the work that is under way, or else the words for a table that is being played.</summary>
    public string WhyBusy(string playing) => Volatile.Read(ref _doing) is { } doing ? $"VPX Studio is {doing}. Try again when that's done." : playing;

    private string? _doing;

    private bool TryBegin(string? doing)
    {
        if (Interlocked.CompareExchange(ref _playing, 1, 0) != 0)
        {
            return false;
        }

        Volatile.Write(ref _doing, doing);
        PlayingChanged?.Invoke();
        return true;
    }

    public void EndPlaying()
    {
        Volatile.Write(ref _doing, null);
        Volatile.Write(ref _playing, 0);
        PlayingChanged?.Invoke();
    }

    public bool IsPlaying => Volatile.Read(ref _playing) != 0;

    /// <summary>Visual Pinball is about to start, or has ended. Comes on any thread.</summary>
    public event Action? PlayingChanged;

    private readonly string _pendingFile;
    private Arrivals? _arrivals;

    /// <summary>The downloads the browser fetches: awaited, arrived and left over. Made on the window's thread, on first use.</summary>
    public Arrivals Arrivals => _arrivals ??= new Arrivals(this, _pendingFile);

    /// <summary>The games the grid lists, once the list is in.</summary>
    public GameCatalog? Listed { get; set; }

    private VpxUpdateViewModel? _vpx;

    /// <summary>The newest Visual Pinball build for this computer, or null when there is none.</summary>
    public Func<CancellationToken, Task<VpxRelease?>> LatestRelease { get; set; }

    /// <summary>Downloads a build and installs it into a folder; returns the program's path.</summary>
    public Func<VpxRelease, string, IProgress<VpxInstallStage>, Task<string>> InstallVpx { get; set; }

    /// <summary>Which Visual Pinball is installed and which is the newest. Made on the window's thread, on first use.</summary>
    /// <summary>The version that is running.</summary>
    public Version AppVersion { get; set; } = typeof(AppServices).Assembly.GetName().Version ?? new Version(0, 0);

    /// <summary>How this copy was installed. It touches the disk: call it from a worker.</summary>
    public Func<AppInstall> FindInstall { get; set; } = AppInstall.Current;

    /// <summary>Asks for the newest VPX Studio, with the file for this kind of copy.</summary>
    public Func<InstallKind, Task<AppRelease?>> LatestApp { get; set; }

    /// <summary>Puts a new version in the place of this one, and gives what starts it.</summary>
    public Func<AppRelease, AppInstall, IProgress<double>, Task<System.Diagnostics.ProcessStartInfo>> InstallApp { get; set; }

    /// <summary>Starts the new version and closes this one. The app sets it.</summary>
    public Action<System.Diagnostics.ProcessStartInfo> Restart { get; set; } = _ => { };

    private AppUpdateViewModel? _update;

    /// <summary>The update of VPX Studio itself.</summary>
    public AppUpdateViewModel Update => _update ??= new AppUpdateViewModel(this);

    public VpxUpdateViewModel Vpx => _vpx ??= new VpxUpdateViewModel(this);

    /// <summary>Opens the first-run window. The main window sets it.</summary>
    public Func<Task> OpenSetup { get; set; } = () => Task.CompletedTask;

    /// <summary>Reads how Visual Pinball is set to show backglasses. Tests put a stand-in here.</summary>
    public Func<BackglassDisplay> ReadBackglassDisplay { get; set; } = () => VpxInstall.BackglassDisplay();

    /// <summary>What was found when the tables were last looked over, by table file.</summary>
    public IReadOnlyDictionary<string, VpxStudio.Core.Library.ReadyReport> Ready { get; set; } = new Dictionary<string, VpxStudio.Core.Library.ReadyReport>();

    /// <summary>How Visual Pinball is set to show backglasses, as last read.</summary>
    public BackglassDisplay BackglassDisplay { get; set; }

    /// <summary>The system's Downloads folder, wherever this system keeps it. Tests put a folder of their own here.</summary>
    public Func<string> DetectDownloadsFolder { get; set; } = () => BrowserHandoff.DownloadsFolder();

    /// <summary>The folder watched for files the browser fetches: the one chosen in the settings, else the system's.</summary>
    public string DownloadsFolder() =>
        Settings.Read(settings => settings.DownloadsFolder) is { Length: > 0 } chosen ? chosen : DetectDownloadsFolder();

    /// <summary>How long a file handed to the browser is waited for, and how often the folder is looked at.</summary>
    public TimeSpan HandoffPatience { get; set; } = TimeSpan.FromMinutes(20);

    public TimeSpan HandoffInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Opens a web page in the user's browser. The main window sets it.</summary>
    public Func<Uri, Task> OpenLink { get; set; } = _ => Task.CompletedTask;

    /// <summary>Shows a folder in the file manager. The main window sets it.</summary>
    public Func<string, Task> ShowFolder { get; set; } = _ => Task.CompletedTask;

    /// <summary>Opens the settings on a tab. The main window sets it.</summary>
    public Func<SettingsTab, Task> OpenSettings { get; set; } = _ => Task.CompletedTask;
}
