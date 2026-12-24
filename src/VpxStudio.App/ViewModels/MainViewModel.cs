using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>The browse window: the searchable grid of tables and the selected game beside it.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The card's width and the gap to the next one, as the window draws them.</summary>
    public const double CardWidth = 168;
    public const double CardGap = 16;
    public const double GridPadding = 24;

    private readonly AppServices _services;
    private readonly Dictionary<string, GameCard> _cards = new(StringComparer.Ordinal);
    private CatalogSearch? _search;
    private IReadOnlyList<CatalogGame> _results = [];
    private GameCard? _selectedCard;
    private int _columns = 5;
    private int _searchVersion;

    public MainViewModel(AppServices services)
    {
        _services = services;
        RetryCommand = new AsyncRelayCommand(LoadAsync);
        SettingsCommand = new AsyncRelayCommand(() => _services.OpenSettings(SettingsTab.Logins));
        _services.RefreshLibrary = RefreshLibraryAsync;
    }

    public AppServices Services => _services;

    public IAsyncRelayCommand SettingsCommand { get; }

    public IAsyncRelayCommand RetryCommand { get; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CardRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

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
        Error = null;
        try
        {
            _search = await Task.Run(async () =>
            {
                var all = await _services.LoadCatalog(CancellationToken.None).ConfigureAwait(false);

                // Only games that have a table for Visual Pinball X are listed.
                var listed = new GameCatalog(all.Games.Where(game => game.VpxTables().Count > 0).ToList());
                _services.Matcher = new TableMatcher(listed);
                return new CatalogSearch(listed);
            });
            await RefreshLibraryAsync();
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

    public void Select(GameCard card)
    {
        if (_selectedCard == card)
        {
            return;
        }

        _selectedCard?.IsSelected = false;
        _selectedCard = card;
        card.IsSelected = true;
        Selected = new GameDetail(card.Game, _services);
    }

    partial void OnQueryChanged(string value) => _ = ApplyQueryAsync();

    partial void OnOnlyMineChanged(bool value) => _ = ApplyQueryAsync();

    /// <summary>Reads the Tables folder again, on a worker, and updates the cards, the count and the selected game.</summary>
    public async Task RefreshLibraryAsync()
    {
        if (_services.Matcher is not { } matcher)
        {
            return;
        }

        var folder = _services.Settings.Read(settings => settings.TablesFolder);
        var library = await Task.Run(() => LocalLibrary.Scan(folder, matcher));
        _services.Library = library;
        foreach (var card in _cards.Values)
        {
            card.IsInstalled = library.Has(card.Game.Id);
        }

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
        var library = OnlyMine ? _services.Library : null;
        var found = await Task.Run(() =>
        {
            var all = search.Find(query);
            return library is null ? all : all.Where(game => library.Has(game.Id)).ToList();
        });

        // A newer keystroke has started its own search: this result is out of date.
        if (version == _searchVersion)
        {
            _results = found;
            Rebuild();
        }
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
                if (!_cards.TryGetValue(game.Id, out var card))
                {
                    _cards[game.Id] = card = new GameCard(game, _services.Thumbnails, Select) { IsInstalled = _services.Library.Has(game.Id) };
                }

                cards.Add(card);
            }

            rows.Add(new CardRow(cards));
        }

        Rows = rows;
        NothingFound = _search is not null && _results.Count == 0;
        NothingFoundText = OnlyMine && Query.Trim().Length == 0
            ? "No tables of yours were found"
            : "No tables match your search";
        ResultText = _results.Count == 1 ? "1 table" : $"{_results.Count:N0} tables";
    }
}
