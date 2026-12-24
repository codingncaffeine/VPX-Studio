using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;

namespace VpxStudio.App.ViewModels;

/// <summary>The browse window: the searchable grid of tables and the selected game beside it.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The card's width and the gap to the next one, as the window draws them.</summary>
    public const double CardWidth = 168;
    public const double CardGap = 16;
    public const double GridPadding = 24;

    private readonly Func<CancellationToken, Task<GameCatalog>> _loadCatalog;
    private readonly Thumbnails _thumbnails;
    private readonly Dictionary<string, GameCard> _cards = new(StringComparer.Ordinal);
    private CatalogSearch? _search;
    private IReadOnlyList<CatalogGame> _results = [];
    private GameCard? _selectedCard;
    private int _columns = 5;
    private int _searchVersion;

    public MainViewModel(Func<CancellationToken, Task<GameCatalog>> loadCatalog, Thumbnails thumbnails)
    {
        _loadCatalog = loadCatalog;
        _thumbnails = thumbnails;
        RetryCommand = new AsyncRelayCommand(LoadAsync);
    }

    /// <summary>Opens a web page in the user's browser. The window sets it.</summary>
    public Func<Uri, Task> OpenLink { get; set; } = _ => Task.CompletedTask;

    public IAsyncRelayCommand RetryCommand { get; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CardRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool NothingFound { get; set; }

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
                var all = await _loadCatalog(CancellationToken.None).ConfigureAwait(false);

                // Only games that have a table for Visual Pinball X are listed.
                return new CatalogSearch(new GameCatalog(all.Games.Where(game => game.VpxTables().Count > 0).ToList()));
            });
            await ApplyQueryAsync();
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
        Selected = new GameDetail(card.Game, _thumbnails, uri => OpenLink(uri));
    }

    partial void OnQueryChanged(string value) => _ = ApplyQueryAsync();

    private async Task ApplyQueryAsync()
    {
        if (_search is not { } search)
        {
            return;
        }

        var version = ++_searchVersion;
        var query = Query;
        var found = await Task.Run(() => search.Find(query));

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
                    _cards[game.Id] = card = new GameCard(game, _thumbnails, Select);
                }

                cards.Add(card);
            }

            rows.Add(new CardRow(cards));
        }

        Rows = rows;
        NothingFound = _search is not null && _results.Count == 0;
        ResultText = _results.Count == 1 ? "1 table" : $"{_results.Count:N0} tables";
    }
}
