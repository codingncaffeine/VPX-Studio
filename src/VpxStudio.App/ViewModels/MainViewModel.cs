using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>The browse window: the searchable grid of tables, and the page of the game that was opened from it.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The card's width and the gap to the next one, as the window draws them.</summary>
    public const double CardWidth = 168;
    public const double CardGap = 16;
    public const double GridPadding = 24;

    private const string AllMakers = "All makers";
    private const string OriginalTables = "Original tables";
    private const string RealMachines = "Real machines";
    private const string AnyYear = "Any year";

    /// <summary>The place of "Table author" among the ways to sort.</summary>
    private const int AuthorSort = 6;

    private readonly AppServices _services;

    private readonly Dictionary<string, GameCard> _cards = new(StringComparer.Ordinal);
    private CatalogSearch? _search;
    private IReadOnlyList<CatalogGame> _results = [];
    private GameCard? _selectedCard;
    private int _columns = 5;
    private bool _byAuthor;
    private int _searchVersion;
    private bool _noticeDismissed;
    private bool _shown;
    private IReadOnlyList<string> _makers = [AllMakers];
    private IReadOnlyList<string> _years = [AnyYear];

    public MainViewModel(AppServices services)
    {
        _services = services;
        RetryCommand = new AsyncRelayCommand(LoadAsync);
        SettingsCommand = new AsyncRelayCommand(() => _services.OpenSettings(SettingsTab.Logins));
        FixAllCommand = new AsyncRelayCommand(() => _services.OpenFixAll());
        ControlsCommand = new AsyncRelayCommand(() => _services.OpenControls());
        OnlineCommand = new AsyncRelayCommand(() => _services.OpenOnline());
        _services.OnlineChanged = () =>
        {
            OnPropertyChanged(nameof(OnlineText));
            OnPropertyChanged(nameof(OnlineAvatar));
            OnPropertyChanged(nameof(HasOnlineAvatar));
            LoadFriends();
            _ = Task.Run(_services.Outbox.FlushAsync);
        };
        WheelCommand = new RelayCommand(() => _services.OpenWheel(Selected?.Installed.FirstOrDefault()?.TablePath));
        OpenPictureCommand = new RelayCommand(() => IsPictureOpen = Selected is { HasNoPicture: false });
        BackCommand = new RelayCommand(Back);
        PreviousTableCommand = new RelayCommand(() => Step(-1), () => PreviousTable is not null);
        NextTableCommand = new RelayCommand(() => Step(1), () => NextTable is not null);
        _services.ShowAuthor = ShowAuthor;
        _services.PlayingChanged += () => Dispatcher.UIThread.Post(LetClipPlay);
        _services.SetupStarted += () => Dispatcher.UIThread.Post(() =>
        {
            foreach (var row in Selected?.Installed ?? [])
            {
                row.Setup.FollowUnderway();
            }
        });
        _services.RefreshLibrary = RefreshLibraryAsync;
        MatchCommand = new AsyncRelayCommand(() => _services.OpenMatch(_services.Library.Unmatched));
        ClearChoicesCommand = new RelayCommand(() =>
        {
            Show = 0;
            Maker = AllMakers;
            Years = AnyYear;
            Author = null;
        });
        NoticeCommand = new AsyncRelayCommand(() => _offersLive ? AddLiveAsync() : ShowsUpdate ? _services.Update.ActCommand.ExecuteAsync(null) : _services.Vpx.HasProgram ? _services.OpenSettings(SettingsTab.VisualPinball) : _services.OpenSetup());
        DismissNoticeCommand = new RelayCommand(() =>
        {
            if (_offersLive)
            {
                // It stays in the settings for whoever wants it later.
                _offersLive = false;
                _ = Task.Run(() => _services.Settings.Update(settings => settings.ShowLive = false));
            }
            else if (ShowsUpdate)
            {
                _updateDismissed = true;
            }
            else
            {
                _noticeDismissed = true;
            }

            ShowNotice();
        });
        _services.Update.PropertyChanged += (_, _) => ShowNotice();
        _services.Vpx.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(VpxUpdateViewModel.UpdateAvailable) or nameof(VpxUpdateViewModel.HasProgram) or nameof(VpxUpdateViewModel.LatestText))
            {
                ShowNotice();
            }
        };
    }

    public AppServices Services => _services;

    public IAsyncRelayCommand SettingsCommand { get; }

    /// <summary>Opens the window that puts right on all tables what takes one press on each.</summary>
    public IAsyncRelayCommand FixAllCommand { get; }

    /// <summary>How many things the app could put right on the player's tables without asking anything.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFixes), nameof(FixAllText))]
    public partial int FixCount { get; set; }

    public bool HasFixes => FixCount > 0;
    public string FixAllText => FixCount == 0 ? "Maintenance" : FixCount == 1 ? "Fix 1 thing" : $"Fix {FixCount} things";
    public IAsyncRelayCommand ControlsCommand { get; }
    public IAsyncRelayCommand OnlineCommand { get; }

    /// <summary>The player's initials, or the way to get some.</summary>
    public string OnlineText => _services.Online switch
    {
        { IsSignedIn: false } => "Sign in",
        { Initials: { } initials } => initials,
        _ => "Profile",
    };

    /// <summary>The player's picture, shown beside the initials once one was picked.</summary>
    public int? OnlineAvatar => _services.Online is { IsSignedIn: true, Avatar: { } avatar } ? avatar : null;

    public bool HasOnlineAvatar => OnlineAvatar is not null;

    /// <summary>Opens the wheel view, on the table that is chosen when it is one of the user's.</summary>
    public IRelayCommand WheelCommand { get; }

    /// <summary>The downloads the browser fetches, shown in a strip at the bottom of the window.</summary>
    public Arrivals Arrivals => _services.Arrivals;
    public IAsyncRelayCommand NoticeCommand { get; }
    public IRelayCommand DismissNoticeCommand { get; }

    /// <summary>What the bar at the bottom of the window says, when there is something to say about Visual Pinball itself.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    public partial string NoticeActionText { get; set; } = "";

    /// <summary>False while there is nothing to press, as during a download.</summary>
    [ObservableProperty]
    public partial bool HasNoticeAction { get; set; } = true;

    private bool _updateDismissed;

    private bool ShowsUpdate => !_updateDismissed && _services.Update.HasUpdate;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    /// <summary>Looks for a newer Visual Pinball and, on a first run without one, offers to set it up.</summary>
    public async Task CheckVisualPinballAsync()
    {
        var vpx = _services.Vpx;
        await vpx.CheckAsync();
        _offersLive = vpx.HasProgram && await Task.Run(_services.ShouldOfferLive);
        ShowNotice();
        if (!vpx.HasProgram && !_services.Settings.Read(settings => settings.SetupDismissed))
        {
            var before = _services.Settings.Read(settings => (settings.TablesFolder, settings.VisualPinballPath));
            await _services.OpenSetup();
            await vpx.CheckAsync();

            // The tables are read again only when the setup changed where they or the program are.
            if (_services.Settings.Read(settings => (settings.TablesFolder, settings.VisualPinballPath)) != before)
            {
                await RefreshLibraryAsync();
            }
        }
    }

    private async Task AddLiveAsync()
    {
        var problem = await Task.Run(() =>
        {
            if (_services.IsVisualPinballRunning())
            {
                return "Close Visual Pinball first, and then try again.";
            }

            _services.Settings.Update(settings => settings.ShowLive = true);
            var wrong = _services.PrepareLive();
            if (wrong is not null)
            {
                _services.Settings.Update(settings => settings.ShowLive = null);
            }

            return wrong;
        });
        _offersLive = problem is not null;
        ShowNotice();
        Notice = problem ?? Notice;
    }

    private bool _offersLive;

    private void ShowNotice()
    {
        var vpx = _services.Vpx;
        HasNoticeAction = true;
        if (_offersLive && vpx.HasProgram)
        {
            Notice = "VPX Studio can show your achievements while you play. That takes a small plugin for Visual Pinball.";
            NoticeActionText = "Add it";
        }
        else if (ShowsUpdate)
        {
            var update = _services.Update;
            (Notice, NoticeActionText, HasNoticeAction) = (update.Status, update.ActionText, !update.IsBusy);
        }
        else if (_noticeDismissed)
        {
            Notice = null;
        }
        else if (!vpx.HasProgram)
        {
            Notice = "Visual Pinball is not set up yet, so tables cannot be played from here.";
            NoticeActionText = "Set it up";
        }
        else if (vpx.UpdateAvailable && vpx.Latest is { } latest && vpx.InstalledVersion is { } installed)
        {
            Notice = $"{latest.Name} is out. You have {installed.Display}.";
            NoticeActionText = "Update in Settings";
        }
        else
        {
            Notice = null;
        }
    }

    public IAsyncRelayCommand RetryCommand { get; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CardRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    /// <summary>The ways the grid can be narrowed and ordered. The choices are lists the window shows as they are.</summary>
    public IReadOnlyList<string> ShowChoices { get; } = ["All tables", "Installed", "Not installed", "Needs a look", "Favorites", "Newer version out", "No achievements yet", "Some achievements", "All achievements"];

    public IReadOnlyList<string> SortChoices { get; } = ["Name", "Newest first", "Oldest first", "Maker", "Last played", "Recently updated", "Table author", "Achievements"];

    /// <summary>"All makers", the original tables, the real machines, then every maker in the list.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> MakerChoices { get; set; } = [AllMakers];

    /// <summary>Everyone who made a table in the list, those with the most first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TableAuthor> AuthorChoices { get; set; } = [];

    /// <summary>The person whose tables the grid shows, or null for everyone's.</summary>
    [ObservableProperty]
    public partial TableAuthor? Author { get; set; }

    /// <summary>"Any year", then each decade the list has a table from, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> YearChoices { get; set; } = [AnyYear];

    [ObservableProperty]
    public partial int Show { get; set; }

    [ObservableProperty]
    public partial int Sort { get; set; }

    [ObservableProperty]
    public partial string Maker { get; set; } = AllMakers;

    [ObservableProperty]
    public partial string Years { get; set; } = AnyYear;

    /// <summary>True when any of the choices narrows the grid, so there is something to clear.</summary>
    [ObservableProperty]
    public partial bool IsNarrowed { get; set; }

    public IRelayCommand ClearChoicesCommand { get; private set; } = null!;

    /// <summary>Says that some of the user's tables were not recognized, when there are any.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnmatched))]
    public partial string? UnmatchedText { get; set; }

    public bool HasUnmatched => UnmatchedText is not null;

    /// <summary>Asks which games the tables that were not recognized are.</summary>
    public IAsyncRelayCommand MatchCommand { get; }

    private bool _restored;
    private Task _saving = Task.CompletedTask;

    /// <summary>Narrows and orders the grid the way it was when the app was closed.</summary>
    private void RestoreChoices()
    {
        if (_restored)
        {
            return;
        }

        var (show, sort, maker, years, author) = _services.Settings.Read(settings => (settings.GridShow, settings.GridSort, settings.GridMaker, settings.GridYears, settings.GridAuthor));
        Show = show > 0 && show < ShowChoices.Count ? show : 0;
        Sort = sort > 0 && sort < SortChoices.Count ? sort : 0;
        Maker = maker is not null && MakerChoices.Contains(maker) ? maker : AllMakers;
        Years = years is not null && YearChoices.Contains(years) ? years : AnyYear;
        Author = author is null ? null : _services.Authors.Find(author);
        _restored = true;
    }

    private void SaveChoices()
    {
        if (!_restored)
        {
            return;
        }

        // One write after the other, so that the last choice is the one that stays.
        var (show, sort, maker, years, author) = (Show, Sort, Maker == AllMakers ? null : Maker, Years == AnyYear ? null : Years, Author?.Name);
        _saving = _saving.ContinueWith(_ =>
        {
            try
            {
                if (_services.Settings.Read(settings => (settings.GridShow, settings.GridSort, settings.GridMaker, settings.GridYears, settings.GridAuthor)) != (show, sort, maker, years, author))
                {
                    _services.Settings.Update(settings => (settings.GridShow, settings.GridSort, settings.GridMaker, settings.GridYears, settings.GridAuthor) = (show, sort, maker, years, author));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // They are choices for the next start, and nothing to bother the user with.
            }
        }, TaskScheduler.Default);
    }

    /// <summary>Loads the list of corrected scripts and looks the tables over again when there are any.</summary>
    private async Task LoadScriptFixesAsync()
    {
        try
        {
            _services.ScriptFixes = await Task.Run(() => _services.LoadScriptFixes(CancellationToken.None));
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            return;
        }

        if (_services.ScriptFixes.Count > 0)
        {
            await CheckReadyAsync(_services.Library, _services.Settings.Read(settings => settings.VisualPinballPath));
        }
    }

    /// <summary>When set, the grid only shows the games the user has a table of.</summary>
    [ObservableProperty]
    public partial bool OnlyMine { get; set; }

    [ObservableProperty]
    public partial string MineText { get; set; } = "My tables";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>What the window is busy with while it has nothing to show yet.</summary>
    [ObservableProperty]
    public partial string LoadingText { get; set; } = "Loading the table list…";

    [ObservableProperty]
    public partial bool NothingFound { get; set; }

    [ObservableProperty]
    public partial string NothingFoundText { get; set; } = "No tables match your search";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial GameDetail? Selected { get; set; }

    public bool HasError => Error is not null;
    public bool HasSelection => Selected is not null;

    /// <summary>Downloads the table list when it has changed, then shows it. Parsing and indexing run on a worker.</summary>
    public async Task LoadAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        LoadingText = "Loading the table list…";
        Error = null;
        try
        {
            _search = await Task.Run(async () =>
            {
                var all = await _services.LoadCatalog(CancellationToken.None).ConfigureAwait(false);

                // Only games that have a table for Visual Pinball X are listed.
                var listed = new GameCatalog(all.Games.Where(game => game.VpxTables().Count > 0).ToList());
                _services.Matcher = new TableMatcher(listed);
                _services.Listed = listed;
                _services.Authors = new TableAuthors(listed.Games);
                _makers =
                [
                    AllMakers, OriginalTables, RealMachines,
                    .. listed.Games.Select(game => game.Manufacturer.Trim())
                        .Where(maker => maker.Length > 0 && !IsOriginal(maker))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Order(StringComparer.OrdinalIgnoreCase),
                ];
                _years =
                [
                    AnyYear,
                    .. listed.Games.Where(game => game.Year > 0).Select(game => game.Year / 10 * 10).Distinct().OrderDescending().Select(decade => $"{decade}s"),
                ];
                return new CatalogSearch(listed);
            });
            MakerChoices = _makers;
            YearChoices = _years;
            AuthorChoices = _services.Authors.All;
            RestoreChoices();
            await ShowRememberedAsync();
            await RefreshLibraryAsync();
            _ = LoadScriptFixesAsync();

            // The list is on screen. What follows (the downloads handed to the browser, the update check) goes on behind it.
            IsLoading = false;
            if (_services.Listed is { } listedGames)
            {
                await _services.Arrivals.StartAsync(listedGames);
                _ = Task.Run(_services.Outbox.FlushAsync);
            }

            _ = CheckVisualPinballAsync();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or TaskCanceledException)
        {
            Error = "The table list could not be downloaded. Check your internet connection and try again.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Fits the grid to the width it has. Called by the window when that width changes.</summary>
    public void SetGridWidth(double width)
    {
        var columns = Math.Max(1, (int)((width - (2 * GridPadding) + CardGap) / (CardWidth + CardGap)));
        if (columns != _columns)
        {
            _columns = columns;
            Rebuild();
        }
    }

    /// <summary>Marks a card and gets its page ready, without opening it.</summary>
    public void Select(GameCard card)
    {
        if (_selectedCard == card)
        {
            return;
        }

        _selectedCard?.IsSelected = false;
        _selectedCard = card;
        card.IsSelected = true;
        Selected?.AllowClip(false, ClipWidth);
        // Going from table to table keeps the tab.
        Selected = new GameDetail(card.Game, _services, card.Thumbnail) { WantsAchievements = IsViewing && Selected is { IsOnAchievements: true }, WantsBoard = IsViewing && Selected is { IsOnBoard: true } };
        ShowPlace();
        LetClipPlay();
    }

    /// <summary>The tables before and after the open one, in the order the grid has them.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousTableCommand))]
    public partial string? PreviousTable { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextTableCommand))]
    public partial string? NextTable { get; set; }

    /// <summary>"7 of 138", or nothing when the open table is not in the grid.</summary>
    [ObservableProperty]
    public partial string PlaceText { get; set; } = "";

    public IRelayCommand PreviousTableCommand { get; }
    public IRelayCommand NextTableCommand { get; }

    /// <summary>The row of the grid the chosen table is in, or -1.</summary>
    public int SelectedRow => _place < 0 ? -1 : _place / _columns;

    private int _place = -1;

    private void ShowPlace()
    {
        _place = _selectedCard is { } card ? _results.ToList().IndexOf(card.Game) : -1;
        PreviousTable = _place > 0 ? _results[_place - 1].Name : null;
        NextTable = _place >= 0 && _place < _results.Count - 1 ? _results[_place + 1].Name : null;
        PlaceText = _place >= 0 ? $"{_place + 1:N0} of {_results.Count:N0}" : "";
    }

    private void Step(int by)
    {
        if (_place >= 0 && _place + by >= 0 && _place + by < _results.Count)
        {
            Select(_cards[_results[_place + by].Id]);
        }
    }

    /// <summary>Shows everything one author made, whatever the grid was narrowed to before.</summary>
    private void ShowAuthor(string name)
    {
        if (_services.Authors.Find(name) is not { } author)
        {
            return;
        }

        Query = "";
        ClearChoicesCommand.Execute(null);
        Author = author;
        IsPictureOpen = false;
        IsViewing = false;
        IsOnCollection = false;
    }

    /// <summary>The most dots the video on a page is to be wide. The window says how large it shows it.</summary>
    public int ClipWidth { get; set; } = 1280;

    /// <summary>True while the window is the one in use. A video plays for nobody behind a game or another window.</summary>
    [ObservableProperty]
    public partial bool IsInUse { get; set; } = true;

    partial void OnIsInUseChanged(bool value) => LetClipPlay();

    partial void OnIsViewingChanged(bool value)
    {
        LetClipPlay();
        LoadFriends();
    }

    partial void OnIsPictureOpenChanged(bool value) => LetClipPlay();

    private void LetClipPlay() => Selected?.AllowClip(IsViewing && IsInUse && !IsPictureOpen && !_services.IsPlaying, ClipWidth);

    /// <summary>Opens a game's page over the whole window.</summary>
    public void View(GameCard card)
    {
        Select(card);
        IsViewing = true;
    }

    /// <summary>True while a game's page covers the grid. The grid stays as it was underneath.</summary>
    [ObservableProperty]
    public partial bool IsViewing { get; set; }

    /// <summary>True while a picture on the page has the whole window.</summary>
    [ObservableProperty]
    public partial bool IsPictureOpen { get; set; }

    public IRelayCommand OpenPictureCommand { get; }

    /// <summary>One step back: from the picture to the page, and from the page to what it was opened from.</summary>
    public IRelayCommand BackCommand { get; }

    private void Back()
    {
        if (IsPictureOpen)
        {
            IsPictureOpen = false;
        }
        else if (IsViewing)
        {
            IsViewing = false;
        }
        else
        {
            IsOnCollection = false;
        }
    }

    partial void OnQueryChanged(string value) => _ = ApplyQueryAsync();

    // The "My tables" switch and the "Show" choice are two handles on the same thing.
    partial void OnOnlyMineChanged(bool value)
    {
        if (value != (Show == 1))
        {
            Show = value ? 1 : 0;
        }
    }

    partial void OnShowChanged(int value)
    {
        OnlyMine = value == 1;
        _ = ApplyQueryAsync();
    }

    partial void OnSortChanged(int value) => _ = ApplyQueryAsync();

    // A list that is replaced can leave its box with nothing chosen for a moment: that means "all".
    partial void OnMakerChanged(string value)
    {
        if (value is null)
        {
            Maker = AllMakers;
            return;
        }

        _ = ApplyQueryAsync();
    }

    partial void OnYearsChanged(string value)
    {
        if (value is null)
        {
            Years = AnyYear;
            return;
        }

        _ = ApplyQueryAsync();
    }

    partial void OnAuthorChanged(TableAuthor? value) => _ = ApplyQueryAsync();

    private static bool IsOriginal(string maker) => maker.Trim().Equals("Original", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Shows the tables as they were last time, so that nobody has to wait for the folder to be read. With nothing
    /// remembered, the window says what it is doing.
    /// </summary>
    private async Task ShowRememberedAsync()
    {
        var folder = _services.Settings.Read(settings => settings.TablesFolder);
        if (_services.Matcher is not { } matcher || string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var library = await Task.Run(() => LibraryMemory.Load(_services.LibraryFile, folder) is { } tables ? LocalLibrary.Of(tables, matcher) : null);
        if (library is null)
        {
            LoadingText = "Reading your tables. This can take a minute the first time…";
            return;
        }

        await ShowTablesAsync(library);
        IsLoading = false;
    }

    private int _libraryVersion;

    /// <summary>Reads the Tables folder again, on a worker, and updates the cards, the count and the selected game.</summary>
    public async Task RefreshLibraryAsync()
    {
        if (_services.Matcher is not { } matcher)
        {
            return;
        }

        var folder = _services.Settings.Read(settings => settings.TablesFolder);
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        var version = ++_libraryVersion;
        LocalLibrary library;
        try
        {
            library = await Task.Run(() =>
            {
                // The emulator's ROM list belongs to the install: it is read once for each program the user points at.
                if (program != _services.RomsReadFor)
                {
                    _services.Roms = RomCatalog.Load(program);
                    _services.RomsReadFor = program;
                }

                _services.BackglassDisplay = _services.ReadBackglassDisplay();
                var read = _services.ScanTables(folder, matcher);
                LibraryMemory.Save(_services.LibraryFile, folder, read.All);
                return read;
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The folder could not be read just now: what was known before stands.
            return;
        }

        // Something changed while the folder was being read, and it is being read again: that one will be right.
        if (version != _libraryVersion)
        {
            return;
        }

        _services.Library = library;
        _ = CheckReadyAsync(library, program);
        _ = ReadCollectionAsync(library, program);
        await ShowTablesAsync(library);
        _services.Pictures.Look();
    }

    private async Task ShowTablesAsync(LocalLibrary library)
    {
        _services.Library = library;
        var now = _services.Now();
        foreach (var card in _cards.Values)
        {
            ShowLibrary(card, library, now);
        }

        UnmatchedText = library.Unmatched.Count switch
        {
            0 => null,
            1 => "1 table isn't matched to a game",
            var count => $"{count:N0} tables aren't matched to a game",
        };
        MineText = library.GameCount > 0 ? $"My tables ({library.GameCount:N0})" : "My tables";
        Selected?.ShowInstalled(_services, library.For(Selected.Game.Id));
        await ApplyQueryAsync();
    }

    private async Task ApplyQueryAsync()
    {
        if (_search is not { } search)
        {
            return;
        }

        var version = ++_searchVersion;
        var query = Query;
        var library = _services.Library;
        var ready = _services.Ready;
        var reached = Collection?.ByGame ?? new Dictionary<string, Reached>();
        var (show, sort, maker, years, author, authors) = (Show, Sort, Maker ?? AllMakers, Years ?? AnyYear, Author, _services.Authors);
        var decade = years.Length == 5 && int.TryParse(years.AsSpan(0, 4), out var start) ? start : (int?)null;
        SaveChoices();
        IsNarrowed = show != 0 || maker != AllMakers || decade is not null || author is not null;
        var found = await Task.Run(() =>
        {
            IEnumerable<CatalogGame> games = search.Find(query);
            games = show switch
            {
                1 => games.Where(game => library.Has(game.Id)),
                2 => games.Where(game => !library.Has(game.Id)),
                3 => games.Where(game => NeedsLook(library, ready, game.Id)),
                4 => games.Where(game => library.For(game.Id).Any(table => table.IsFavorite)),
                5 => games.Where(game => library.HasNewer(game.Id)),
                NotStarted => games.Where(game => reached.TryGetValue(game.Id, out var one) && !one.IsStarted),
                InProgress => games.Where(game => reached.TryGetValue(game.Id, out var one) && one is { IsStarted: true, IsFinished: false }),
                Finished => games.Where(game => reached.TryGetValue(game.Id, out var one) && one.IsFinished),
                _ => games,
            };
            games = maker switch
            {
                AllMakers => games,
                OriginalTables => games.Where(game => IsOriginal(game.Manufacturer)),
                RealMachines => games.Where(game => !IsOriginal(game.Manufacturer)),
                _ => games.Where(game => game.Manufacturer.Trim().Equals(maker, StringComparison.OrdinalIgnoreCase)),
            };
            if (decade is { } from)
            {
                games = games.Where(game => game.Year >= from && game.Year < from + 10);
            }

            if (author is not null)
            {
                // Among the user's own tables, it is the one they have that counts, when it is known which that is.
                games = show == 1
                    ? games.Where(game => library.For(game.Id).Any(table => library.VersionOf(table.TablePath) is { } version
                        ? TableAuthors.IsAmong(author, version.File.Authors)
                        : authors.Made(game, author)))
                    : games.Where(game => authors.Made(game, author));
            }

            // Every order keeps the search's own (by name, names that begin with the query first) among equals.
            return (sort switch
            {
                1 => games.OrderByDescending(game => game.Year),
                2 => games.OrderBy(game => game.Year > 0 ? game.Year : int.MaxValue),
                3 => games.OrderBy(game => game.Manufacturer, StringComparer.OrdinalIgnoreCase),
                4 => games.OrderByDescending(game => library.For(game.Id).Max(table => table.Stats.LastPlayed) ?? DateTimeOffset.MinValue)
                    .ThenByDescending(game => library.Has(game.Id)),
                AuthorSort => games.OrderBy(game => authors.LeadOf(game) is null).ThenBy(game => authors.LeadOf(game)?.Name, StringComparer.OrdinalIgnoreCase),
                5 => games.OrderByDescending(game => game.VpxTables().Select(file => file.UpdatedAt).DefaultIfEmpty(0).Max()),
                ReachedSort => games.OrderByDescending(game => reached.GetValueOrDefault(game.Id).Part).ThenByDescending(game => library.Has(game.Id)),
                _ => games,
            }).ToList() as IReadOnlyList<CatalogGame>;
        });

        // A newer keystroke has started its own search: this result is out of date.
        if (version != _searchVersion)
        {
            return;
        }

        // The same tables in the same order: the grid stays as it is, and so does the place the user scrolled to.
        if (_shown && _byAuthor == (sort == AuthorSort) && found.Count == _results.Count && found.SequenceEqual(_results))
        {
            return;
        }

        _results = found;
        _shown = true;
        _byAuthor = sort == AuthorSort;
        Rebuild();
    }

    private int _readyVersion;
    private bool _resumedBackglasses;

    /// <summary>Looks every table over, on a worker, for what would spoil a game, and shows it on the cards and the open page.</summary>
    private async Task CheckReadyAsync(LocalLibrary library, string? program)
    {
        var version = ++_readyVersion;
        var roms = _services.Roms;
        var fixes = _services.ScriptFixes;
        if (string.IsNullOrWhiteSpace(program))
        {
            return;
        }

        var found = await Task.Run(async () =>
        {
            var incomplete = await ReadyCheck.IncompleteRomsAsync(program, library.Tables, roms, _services.AuditRoms).ConfigureAwait(false);
            var vpmu = _services.InstalledVpmu();
            var runs = vpmu is null ? null : _services.FindVpmuLibrary();

            // VPMU is only asked when a table of the player's runs on it.
            var verdicts = vpmu is not null && library.Tables.Any(table => VpxStudio.Core.Vpx.Vpmu.Is(table.Emulator)) ? await _services.ReadVpmuVerdicts().ConfigureAwait(false) : null;
            var failed = _services.DidNotStart;
            return library.Tables.ToDictionary(table => table.TablePath, table => ReadyCheck.Look(program, table, roms, fixes, incomplete, _services.RomRepair, vpmu, runs, verdicts, failed), StringComparer.Ordinal);
        });
        if (version != _readyVersion)
        {
            return;
        }

        _services.Ready = found;
        FixCount = TableFixes.Plan(library, found).Count;

        // A queue of backglasses the player started earlier goes on once the tables are known.
        if (!_resumedBackglasses)
        {
            _resumedBackglasses = true;
            _ = _services.Backglasses.ResumeAsync();
        }
        foreach (var card in _cards.Values)
        {
            card.NeedsLook = NeedsLook(library, found, card.Game.Id);
        }

        Selected?.ShowReady(_services);

        // Tables that were never played get their first run now, in the background, and are looked over again after it:
        // their settings can be read then, and a machine that does not start is known before anyone tries to play it.
        _ = Task.Run(async () =>
        {
            if (await _services.FirstRunsAsync(library).ConfigureAwait(false))
            {
                await Dispatcher.UIThread.InvokeAsync(() => CheckReadyAsync(library, program));
            }
        });

        if (Show == 3)
        {
            await ApplyQueryAsync();
        }
    }

    private static bool NeedsLook(LocalLibrary library, IReadOnlyDictionary<string, ReadyReport> ready, string game) =>
        library.For(game).Any(table => ready.TryGetValue(table.TablePath, out var report) && report.Issues.Count > 0);

    /// <summary>Marks a card as one of the user's own and says when the game was last played, across its tables.</summary>
    private static void ShowLibrary(GameCard card, LocalLibrary library, DateTimeOffset now)
    {
        var tables = library.For(card.Game.Id);
        card.IsInstalled = tables.Count > 0;
        card.IsFavorite = tables.Any(table => table.IsFavorite);
        card.HasNewer = library.HasNewer(card.Game.Id);
        if (tables.Count == 0)
        {
            card.Played = "";
            return;
        }

        var last = tables.Max(table => table.Stats.LastPlayed);
        var seconds = tables.Sum(table => table.Stats.PlayTime?.TotalSeconds ?? 0);
        card.Played = PlayedText.Short(new TableStats(last, seconds > 0 ? TimeSpan.FromSeconds(seconds) : null, null), now);
    }

    private GameCard CardOf(CatalogGame game)
    {
        if (!_cards.TryGetValue(game.Id, out var card))
        {
            _cards[game.Id] = card = new GameCard(game, _services.Thumbnails, View);
            ShowLibrary(card, _services.Library, _services.Now());
            card.NeedsLook = NeedsLook(_services.Library, _services.Ready, game.Id);
            ShowReached(card);
        }

        return card;
    }

    private void Rebuild()
    {
        var rows = new List<CardRow>((_results.Count / _columns) + 1);
        for (var start = 0; start < _results.Count; start += _columns)
        {
            var cards = new List<GameCard>(_columns);
            for (var i = start; i < Math.Min(start + _columns, _results.Count); i++)
            {
                var game = _results[i];
                var card = CardOf(game);
                card.ShowAuthor(_byAuthor ? _services.Authors.LeadOf(game) : null);
                cards.Add(card);
            }

            rows.Add(new CardRow(cards));
        }

        Rows = rows;
        ShowPlace();
        NothingFound = _search is not null && _results.Count == 0;
        var alone = Maker == AllMakers && Years == AnyYear && Author is null;
        NothingFoundText = Query.Trim().Length > 0 ? "No tables match your search"
            : Show == 3 && alone ? "Nothing needs a look. Your tables are ready to play"
            : Show == 1 && alone ? "No tables of yours were found"
            : Show == 4 && alone ? "You have no favorites yet. The star is on a table's page"
            : Show == 5 && alone ? "No newer versions of your tables were found"
            : Show == InProgress && alone ? "No achievements yet. The first one is for playing a game"
            : Show == Finished && alone ? "You haven't unlocked everything on a table yet"
            : "No tables match these choices";
        ResultText = _results.Count == 1 ? "1 table" : $"{_results.Count:N0} tables";
    }
}
