using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Vpx;

namespace VpxStudio.App.ViewModels;

public enum ArrivalState
{
    /// <summary>The user was sent to their browser; the file has not landed yet.</summary>
    Waiting,

    /// <summary>A file is in the Downloads folder and can be installed.</summary>
    Offered,

    /// <summary>A file in the Downloads folder is installed already; only the download is left over.</summary>
    Leftover,
    Working,
    Done,
    Failed,
}

/// <summary>One line of the strip at the bottom of the window: a download awaited, arrived, left over or just installed.</summary>
public sealed partial class Arrival : ObservableObject
{
    public Arrival(CatalogGame game, InstallKind kind, string? romName)
    {
        Game = game;
        Kind = kind;
        RomName = romName;
        PrimaryCommand = new AsyncRelayCommand(() => Primary?.Invoke() ?? Task.CompletedTask);
        SecondaryCommand = new AsyncRelayCommand(() => Secondary?.Invoke() ?? Task.CompletedTask);
    }

    public CatalogGame Game { get; set; }
    public InstallKind Kind { get; set; }
    public string? RomName { get; set; }

    /// <summary>The wait this line belongs to, for a download the user asked for with the button.</summary>
    public PendingRecord? Wait { get; set; }

    /// <summary>The file in the Downloads folder, once there is one.</summary>
    public string? File { get; set; }

    [ObservableProperty]
    public partial ArrivalState State { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrimary))]
    public partial string? PrimaryText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecondary))]
    public partial string? SecondaryText { get; set; }

    public bool HasPrimary => !string.IsNullOrEmpty(PrimaryText);
    public bool HasSecondary => !string.IsNullOrEmpty(SecondaryText);
    public bool IsProblem => State == ArrivalState.Failed;

    /// <summary>What the two buttons do now. The line changes what they do as it goes from waiting to arrived to done.</summary>
    public Func<Task>? Primary { get; set; }

    public Func<Task>? Secondary { get; set; }

    // The buttons hold on to these two for the line's whole life, so they are made once and look up what to do when pressed.
    public IAsyncRelayCommand PrimaryCommand { get; }
    public IAsyncRelayCommand SecondaryCommand { get; }

    partial void OnStateChanged(ArrivalState value) => OnPropertyChanged(nameof(IsProblem));
}

/// <summary>
/// Looks after the files the user's browser fetches. It remembers what the user was sent to fetch, so that
/// closing the app in between loses nothing, and it looks at the Downloads folder itself: a table, ROM or
/// backglass found there is offered for installing, and one that is installed already is offered for
/// clearing away. Nothing is installed or removed without a press of a button.
/// </summary>
public sealed partial class Arrivals : ObservableObject
{
    /// <summary>A file that nobody asked for with the button is only noticed if it is this recent.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromDays(7);

    private readonly AppServices _services;
    private readonly string _storePath;
    private readonly Dictionary<string, long> _sizes = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private PendingState _state = new();

    /// <summary>Done once what the last run left waiting has been read. A new wait is added after that, never under it.</summary>
    private Task _ready = Task.CompletedTask;
    private GameCatalog? _catalog;
    private LocalLibrary? _judgedWith;
    private bool _started;

    public Arrivals(AppServices services, string storePath)
    {
        _services = services;
        _storePath = storePath;
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasItems));
    }

    public ObservableCollection<Arrival> Items { get; } = [];
    public bool HasItems => Items.Count > 0;

    /// <summary>Picks up where the last run stopped and starts looking at the Downloads folder. Called once the table list is in.</summary>
    public Task StartAsync(GameCatalog catalog)
    {
        _catalog = catalog;
        if (!_started)
        {
            _started = true;
            _ready = ResumeAsync(catalog);
        }

        return _ready;
    }

    private async Task ResumeAsync(GameCatalog catalog)
    {
        _state = await Task.Run(() => PendingStore.Load(_storePath, DateTimeOffset.UtcNow));
        foreach (var record in _state.Waits.ToList())
        {
            if (catalog.Find(record.GameId) is { } game)
            {
                Items.Add(Waiting(new Arrival(game, record.Kind, record.RomName) { Wait = record }));
            }
            else
            {
                _state.Waits.Remove(record);
            }
        }

        _ = RunAsync();
    }

    public void Stop() => _stop.Cancel();

    /// <summary>Remembers that the user was sent to their browser for a file, and waits for it to land.</summary>
    public async Task WatchAsync(CatalogGame game, Uri page, InstallKind kind, string? romName)
    {
        await _ready;
        var folder = _services.DownloadsFolder();
        var record = new PendingRecord
        {
            GameId = game.Id,
            Page = page.AbsoluteUri,
            Kind = kind,
            RomName = romName,
            Started = DateTimeOffset.UtcNow,
            Seen = await Task.Run(() => BrowserHandoff.Names(folder)),
        };

        // Asking twice for the same file is one wait, not two.
        foreach (var same in Items.Where(item => item.Wait is { } wait && wait.Page == record.Page && item.State == ArrivalState.Waiting).ToList())
        {
            _state.Waits.Remove(same.Wait!);
            Items.Remove(same);
        }

        _state.Waits.Add(record);
        Items.Insert(0, Waiting(new Arrival(game, kind, romName) { Wait = record }));
        await SaveAsync();
    }

    /// <summary>Looks at the Downloads folder once. The loop calls it; a test can too.</summary>
    public async Task LookAsync()
    {
        if (_catalog is not { } catalog || _services.Matcher is not { } matcher)
        {
            return;
        }

        await _ready;
        var folder = _services.DownloadsFolder();
        var library = _services.Library;
        var known = Items.Where(item => item.File is not null).Select(item => item.File!).ToHashSet(StringComparer.Ordinal);
        var dismissed = _state.Dismissed.ToHashSet(StringComparer.Ordinal);
        var waits = Items.Where(item => item.State == ArrivalState.Waiting && item.Wait is not null).ToList();
        var judgeAgain = !ReferenceEquals(library, _judgedWith);
        _judgedWith = library;
        var unasked = Items.Where(item => item.Wait is null && item.File is not null && item.State is ArrivalState.Offered or ArrivalState.Leftover).ToList();

        var (gone, found, rejudged) = await Task.Run(() =>
        {
            var arrived = BrowserHandoff.Arrived(folder, [], _sizes);
            var missing = known.Where(file => !File.Exists(file)).ToList();
            var fresh = new List<(string File, Arrival? Wait, InboxItem? Item)>();
            foreach (var file in arrived.Where(file => !known.Contains(file) && !dismissed.Contains(Key(file))))
            {
                var name = Path.GetFileName(file);
                var candidates = waits.Where(item => !item.Wait!.Seen.Contains(name) && !item.Wait.Rejected.Contains(name)
                    && !fresh.Any(taken => ReferenceEquals(taken.Wait, item))).ToList();
                var best = candidates.MaxBy(item => BrowserHandoff.Fit(file, item.Kind, item.Game.Name, item.RomName));
                var item = Inbox.Recognize(file, catalog, matcher, library);

                // A file that fits what is waited for is that file. One that fits nothing known is taken for
                // the only thing waited for; anything else is judged by what it is.
                var awaited = item is null ? null : candidates.FirstOrDefault(wait => wait.Kind == item.Kind && wait.Game.Id == item.Game.Id
                    && string.Equals(wait.RomName, item.RomName, StringComparison.OrdinalIgnoreCase));
                if (best is not null && (BrowserHandoff.Fit(file, best.Kind, best.Game.Name, best.RomName) >= 0.5 || (candidates.Count == 1 && item is null)))
                {
                    fresh.Add((file, best, null));
                }
                else if (awaited is not null)
                {
                    fresh.Add((file, awaited, null));
                }
                else if (item is not null && IsRecent(file))
                {
                    fresh.Add((file, null, item));
                }
            }

            // A table the user installed by hand in the meantime is not offered for installing anymore.
            var again = judgeAgain
                ? unasked.Select(arrival => (Arrival: arrival, Item: Inbox.Recognize(arrival.File!, catalog, matcher, library))).ToList()
                : [];
            return (missing, fresh, again);
        });

        foreach (var item in Items.Where(item => item.File is not null && gone.Contains(item.File) && item.State is ArrivalState.Offered or ArrivalState.Leftover or ArrivalState.Failed).ToList())
        {
            if (item.Wait is not null)
            {
                item.File = null;
                Waiting(item);
            }
            else
            {
                Items.Remove(item);
            }
        }

        foreach (var (arrival, item) in rejudged)
        {
            if (item is null)
            {
                Items.Remove(arrival);
            }
            else if (Items.Contains(arrival))
            {
                Show(arrival, item);
            }
        }

        foreach (var (file, wait, item) in found)
        {
            if (wait is not null)
            {
                wait.File = file;
                Offered(wait);
            }
            else if (item is not null && !Items.Any(existing => existing.File == file))
            {
                Items.Add(Show(new Arrival(item.Game, item.Kind, item.RomName) { File = file }, item));
            }
        }
    }

    private async Task RunAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await LookAsync();
                await Task.Delay(_services.HandoffInterval, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Arrival Show(Arrival arrival, InboxItem item)
    {
        arrival.Game = item.Game;
        arrival.Kind = item.Kind;
        arrival.RomName = item.RomName;
        return item.AlreadyInstalled ? Leftover(arrival) : Offered(arrival);
    }

    private Arrival Waiting(Arrival arrival)
    {
        arrival.State = ArrivalState.Waiting;
        arrival.Text = $"Waiting for your browser to download {The(arrival)} for {arrival.Game.Name}.";
        arrival.PrimaryText = null;
        arrival.SecondaryText = "Forget it";
        arrival.Secondary = () => ForgetAsync(arrival);
        return arrival;
    }

    private Arrival Offered(Arrival arrival)
    {
        arrival.State = ArrivalState.Offered;

        // A machine's SD card image and a maker's update are not installed as they are: the game file is made from them.
        var card = arrival is { Kind: InstallKind.Rom, RomName: not null } && (Vpmu.IsMakerUpdateName(arrival.File!) || Vpmu.IsCardImageName(Path.GetFileNameWithoutExtension(arrival.File!)));
        arrival.Text = card
            ? $"\"{Path.GetFileName(arrival.File)}\" is in your Downloads folder. Make {arrival.RomName}.zip for {arrival.Game.Name} from it?" + (Vpmu.UpdateFor(arrival.RomName!)?.FetchesPlayer == true ? AppServices.FetchesPlayer : "")
            : $"\"{Path.GetFileName(arrival.File)}\" is in your Downloads folder. Install it as {A(arrival)} for {arrival.Game.Name}?";
        arrival.PrimaryText = card ? "Make it" : "Install it";
        arrival.Primary = () => InstallAsync(arrival);
        arrival.SecondaryText = arrival.Wait is null ? "Not now" : "Not this one";
        arrival.Secondary = () => arrival.Wait is null ? DismissAsync(arrival) : RejectAsync(arrival);
        return arrival;
    }

    private Arrival Leftover(Arrival arrival)
    {
        arrival.State = ArrivalState.Leftover;
        arrival.Text = $"\"{Path.GetFileName(arrival.File)}\" in your Downloads folder is already installed for {arrival.Game.Name}.";
        arrival.PrimaryText = "Remove the download";
        arrival.Primary = async () =>
        {
            var file = arrival.File!;
            if (await RemoveDownloadAsync(file) is null)
            {
                arrival.State = ArrivalState.Failed;
                arrival.Text = $"\"{Path.GetFileName(file)}\" could not be removed from your Downloads folder.";
                arrival.PrimaryText = null;
                return;
            }

            Items.Remove(arrival);
        };
        arrival.SecondaryText = "Keep it";
        arrival.Secondary = () => DismissAsync(arrival);
        return arrival;
    }

    private async Task InstallAsync(Arrival arrival)
    {
        if (arrival.File is not { } file)
        {
            return;
        }

        var name = Path.GetFileName(file);
        arrival.State = ArrivalState.Working;
        arrival.PrimaryText = null;
        arrival.SecondaryText = null;
        if (arrival is { Kind: InstallKind.Rom, RomName: { } wanted } && await Task.Run(() => Vpmu.CanMakeFrom(file) && AsksForVpmu(arrival.Game, wanted)))
        {
            await MakeGameFileAsync(arrival, file, wanted);
            return;
        }

        arrival.Text = $"Installing \"{name}\"…";
        try
        {
            var report = await Task.Run(() => _services.Downloads.InstallFileAsync(arrival.Game, arrival.Kind, arrival.RomName, file, page: arrival.Wait is { } from ? new Uri(from.Page) : null));

            // The download is only cleared away once what it held is seen to be in place.
            var confirmed = report.Installed.Count > 0 && await Task.Run(() => report.Installed.All(File.Exists));
            var removed = confirmed && !_services.Settings.Read(settings => settings.KeepDownloads) ? await RemoveDownloadAsync(file) : null;
            if (arrival.Wait is { } wait)
            {
                _state.Waits.Remove(wait);
                arrival.Wait = null;
                await SaveAsync();
            }

            var (state, corrected) = arrival is { Kind: InstallKind.Rom, RomName: { } rom } ? await Task.Run(() => _services.FinishRomAsync(rom, report.Folder)) : (RomState.Complete, false);
            await _services.RefreshLibrary();
            var (setUp, turnedUp) = (false, false);
            if (state == RomState.Complete && arrival is { Kind: InstallKind.Rom, RomName: { } placed })
            {
                var starting = new Progress<bool>(_ => arrival.Text = $"Setting up the machine of {arrival.Game.Name}…");
                setUp = await Task.Run(() => _services.SetUpAfterRomAsync(placed, report.Folder, starting));
                turnedUp = await Task.Run(() => _services.TurnUpAfterRomAsync(placed, report.Folder));
                if (setUp || turnedUp)
                {
                    await _services.RefreshLibrary();
                }
            }

            arrival.State = ArrivalState.Done;
            arrival.Text = $"{(report.HasNoTable ? "Saved" : "Installed")} \"{name}\" for {arrival.Game.Name} in \"{Path.GetFileName(report.Folder)}\"."
                + (report.Remark is { } remark ? " " + remark : "")
                + (corrected ? FileRow.Corrected : "")
                + (setUp ? AppServices.SetUpToo : "")
                + (turnedUp ? AppServices.TurnedUpToo : "")
                + state switch
                {
                    RomState.Silent => " This copy is missing sound files, so the game will be silent. Another site may have a complete one.",
                    RomState.WontStart => " This copy has missing files or wrong versions of them, so the machine won't start. Another site may have a complete one.",
                    _ => "",
                }
                + (removed ?? " The download is still in your Downloads folder.");
            arrival.SecondaryText = "OK";
            arrival.Secondary = () =>
            {
                Items.Remove(arrival);
                return Task.CompletedTask;
            };
        }
        catch (DownloadException error)
        {
            arrival.State = ArrivalState.Failed;
            arrival.Text = $"\"{name}\" was not installed: {error.Message}";
            arrival.PrimaryText = "Try again";
            arrival.Primary = () => InstallAsync(arrival);
            arrival.SecondaryText = arrival.Wait is null ? "Not now" : "Not this one";
            arrival.Secondary = () => arrival.Wait is null ? DismissAsync(arrival) : RejectAsync(arrival);
        }
    }

    /// <summary>True when the table of a game that a ROM is for runs on VPMU, which takes game files made from a card image.</summary>
    private bool AsksForVpmu(CatalogGame game, string rom) =>
        _services.Library.For(game.Id).Any(table => Vpmu.Is(table.Emulator) && rom.Equals(table.RequiredRom, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A machine's SD card image is not installed as it is: the game file the table asks for is made from it, straight
    /// from the Downloads folder.
    /// </summary>
    private async Task MakeGameFileAsync(Arrival arrival, string file, string rom)
    {
        var name = Path.GetFileName(file);
        var making = $"Making {rom}.zip for {arrival.Game.Name} from \"{name}\". This can take a few minutes…";
        arrival.Text = making;
        void Failed(string why)
        {
            arrival.State = ArrivalState.Failed;
            arrival.Text = $"No game file was made from \"{name}\": {why}";
            arrival.PrimaryText = "Try again";
            arrival.Primary = () => InstallAsync(arrival);
            arrival.SecondaryText = arrival.Wait is null ? "Not now" : "Not this one";
            arrival.Secondary = () => arrival.Wait is null ? DismissAsync(arrival) : RejectAsync(arrival);
        }

        if (!_services.TryBeginWork($"making the game file of {arrival.Game.Name}"))
        {
            Failed(_services.WhyBusy("A table is running. Close it first."));
            return;
        }

        var holds = true;

        try
        {
            var progress = new Progress<VpxInstallStage>(stage => arrival.Text = arrival.State == ArrivalState.Working ? VpmuViewModel.Describe(stage) : arrival.Text);
            var say = new Progress<string>(text => arrival.Text = arrival.State == ArrivalState.Working ? text : arrival.Text);
            var made = await Task.Run(async () =>
            {
                var folder = _services.Library.For(arrival.Game.Id).FirstOrDefault(table => Vpmu.Is(table.Emulator) && rom.Equals(table.RequiredRom, StringComparison.OrdinalIgnoreCase))?.Folder
                    ?? _services.Downloads.FolderFor(arrival.Game, rom);
                await _services.MakeGameFileAsync(file, rom, folder, progress, () => ((IProgress<string>)say).Report(making));
                return Path.Combine(folder, "pinmame", "roms", rom + ".zip");
            });

            // The download is only cleared away once the game file is seen to be in place.
            var removed = await Task.Run(() => File.Exists(made)) && !_services.Settings.Read(settings => settings.KeepDownloads) ? await RemoveDownloadAsync(file) : null;
            if (arrival.Wait is { } wait)
            {
                _state.Waits.Remove(wait);
                arrival.Wait = null;
                await SaveAsync();
            }

            await _services.RefreshLibrary();

            // The setup takes its own hold, and by the time it ends somebody else may have one: this one is let go only once.
            _services.EndPlaying();
            holds = false;
            var starting = new Progress<bool>(_ => arrival.Text = $"Saving the first-time setup of {arrival.Game.Name}'s machine. This takes about a minute…");
            var saved = await Task.Run(() => _services.SetUpAfterRomAsync(rom, Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(made)))!, starting));
            if (saved)
            {
                await _services.RefreshLibrary();
            }

            arrival.State = ArrivalState.Done;
            arrival.Text = $"Made {rom}.zip for {arrival.Game.Name} from \"{name}\"; it is in \"{Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(made))))}\"."
                + (saved ? AppServices.OwnSetupToo : "")
                + (removed ?? " The download is still in your Downloads folder.");
            arrival.SecondaryText = "OK";
            arrival.Secondary = () =>
            {
                Items.Remove(arrival);
                return Task.CompletedTask;
            };
        }
        catch (Exception error) when (error is VpxInstallException or DownloadException)
        {
            Failed(error.Message);
        }
        finally
        {
            if (holds)
            {
                _services.EndPlaying();
            }
        }
    }

    /// <summary>Takes a file out of the Downloads folder: to the trash where there is one. Returns what to tell the user, or null when it could not be done.</summary>
    private async Task<string?> RemoveDownloadAsync(string file)
    {
        // Only a file that sits directly in the folder that is watched is ever removed.
        var folder = Path.GetFullPath(_services.DownloadsFolder()).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), folder, StringComparison.Ordinal))
        {
            return null;
        }

        if (_services.TrashAvailable && await Task.Run(() => _services.MoveToTrash(file)))
        {
            return " The download was moved to the trash.";
        }

        return !_services.TrashAvailable && await TableRemoval.DeleteForGoodAsync(file) ? " The download was deleted." : null;
    }

    private async Task RejectAsync(Arrival arrival)
    {
        if (arrival.Wait is { } wait && arrival.File is { } file)
        {
            wait.Rejected.Add(Path.GetFileName(file));
            arrival.File = null;
            Waiting(arrival);
            await SaveAsync();
        }
    }

    private async Task DismissAsync(Arrival arrival)
    {
        if (arrival.File is { } file)
        {
            _state.Dismissed.Add(await Task.Run(() => Key(file)));
        }

        Items.Remove(arrival);
        await SaveAsync();
    }

    private async Task ForgetAsync(Arrival arrival)
    {
        if (arrival.Wait is { } wait)
        {
            _state.Waits.Remove(wait);
        }

        Items.Remove(arrival);
        await SaveAsync();
    }

    private Task SaveAsync()
    {
        var copy = new PendingState { Waits = [.. _state.Waits], Dismissed = [.. _state.Dismissed] };
        return Task.Run(() => PendingStore.Save(_storePath, copy));
    }

    private static string Key(string file) => $"{Path.GetFileName(file)}|{(File.Exists(file) ? new FileInfo(file).Length : 0)}";

    private static bool IsRecent(string file)
    {
        var info = new FileInfo(file);
        var newest = info.CreationTimeUtc > info.LastWriteTimeUtc ? info.CreationTimeUtc : info.LastWriteTimeUtc;
        return DateTime.UtcNow - newest < Recent;
    }

    private static string The(Arrival arrival) => arrival.Kind switch
    {
        InstallKind.Rom => arrival.RomName is { } rom ? $"the ROM {rom}.zip" : "the ROM",
        InstallKind.Backglass => "the backglass",
        InstallKind.Colors => "the display colors",
        InstallKind.Sounds => "the sound set",
        InstallKind.Videos => "the video pack",
        _ => "the table",
    };

    private static string A(Arrival arrival) => arrival.Kind switch
    {
        InstallKind.Rom => "the ROM",
        InstallKind.Backglass => "a backglass",
        InstallKind.Colors => "display colors",
        InstallKind.Sounds => "a sound set",
        InstallKind.Videos => "a video pack",
        _ => "a table",
    };
}
