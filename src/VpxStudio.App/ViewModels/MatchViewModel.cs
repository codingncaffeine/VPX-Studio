using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>A game a table could be.</summary>
public sealed record MatchChoice(CatalogGame Game, string Caption, IAsyncRelayCommand Command)
{
    public string Name => Game.Name;
}

/// <summary>Asks which game a table is, for one the app could not tell or got wrong. With several tables it asks about one after the other.</summary>
public sealed partial class MatchViewModel : ObservableObject
{
    private const int MostChoices = 60;

    private readonly AppServices _services;
    private readonly IReadOnlyList<LocalTable> _tables;
    private readonly Task<CatalogSearch?> _search;
    private int _at = -1;
    private int _version;

    public MatchViewModel(AppServices services, IReadOnlyList<LocalTable> tables)
    {
        _services = services;
        _tables = tables;
        _search = Task.Run(() => services.Listed is { } listed ? new CatalogSearch(listed) : null);
        SkipCommand = new RelayCommand(Next);
        Next();
    }

    public IRelayCommand SkipCommand { get; }

    /// <summary>There is no table left to ask about.</summary>
    public event Action? Finished;

    [ObservableProperty]
    public partial string FileName { get; set; } = "";

    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    public partial string SkipText { get; set; } = "";

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoChoices))]
    public partial IReadOnlyList<MatchChoice>? Choices { get; set; }

    public bool HasNoChoices => Choices is { Count: 0 };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    partial void OnQueryChanged(string value) => _ = FindAsync();

    private void Next()
    {
        if (++_at >= _tables.Count)
        {
            Finished?.Invoke();
            return;
        }

        var table = _tables[_at];
        FileName = table.FileName;
        Folder = $"In \"{Path.GetFileName(table.Folder)}\"";
        SkipText = _at + 1 < _tables.Count ? "Skip this one" : "Close";
        Status = null;
        Query = "";
        _ = FindAsync();
    }

    /// <summary>Lists what the name points to until something is typed, and then what the search finds.</summary>
    private async Task FindAsync()
    {
        var version = ++_version;
        var query = Query.Trim();
        var table = _tables[_at];
        var search = await _search;
        var games = await Task.Run(() => query.Length > 0
            ? search?.Find(query).Take(MostChoices).ToList() ?? []
            : _services.Matcher?.Match(table, 12).Select(match => match.Game).ToList() ?? []);
        if (version == _version)
        {
            Choices = games.Select(game => new MatchChoice(
                game,
                game.Year > 0 ? $"{game.Manufacturer} · {game.Year}" : game.Manufacturer,
                new AsyncRelayCommand(() => ChooseAsync(table, game)))).ToList();
        }
    }

    private async Task ChooseAsync(LocalTable table, CatalogGame game)
    {
        try
        {
            await Task.Run(() => TableInfoFile.SetGame(table.TablePath, game));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status = $"This could not be saved beside the table: {error.Message}";
            return;
        }

        await _services.RefreshLibrary();
        Next();
    }
}
