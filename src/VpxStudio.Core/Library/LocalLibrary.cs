using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

/// <summary>The tables on this computer, sorted by the game in the list each one is.</summary>
public sealed class LocalLibrary
{
    private readonly Dictionary<string, List<LocalTable>> _byGame;
    private readonly Dictionary<string, CatalogGame> _games;

    private LocalLibrary(Dictionary<string, List<LocalTable>> byGame, IReadOnlyList<LocalTable> unmatched, Dictionary<string, CatalogGame>? games = null)
    {
        _games = games ?? [];
        _byGame = byGame;
        Unmatched = unmatched;
    }

    public static LocalLibrary Empty { get; } = new([], []);

    /// <summary>The number of games the user has at least one table of.</summary>
    public int GameCount => _byGame.Count;

    /// <summary>Tables the list has no sure match for. They are not shown as games yet.</summary>
    public IReadOnlyList<LocalTable> Unmatched { get; }

    public bool Has(string gameId) => _byGame.ContainsKey(gameId);

    /// <summary>Every table on this computer that was matched to a game.</summary>
    public IEnumerable<LocalTable> Tables => _byGame.Values.SelectMany(tables => tables);

    /// <summary>The game a table was matched to, or null for one the list has no sure match for.</summary>
    public CatalogGame? GameOf(string tablePath) => _games.GetValueOrDefault(tablePath);

    public IReadOnlyList<LocalTable> For(string gameId) => _byGame.TryGetValue(gameId, out var tables) ? tables : [];

    /// <summary>Reads the Tables folder and matches every table in it. Touches the disk: call it from a worker.</summary>
    public static LocalLibrary Scan(string? tablesFolder, TableMatcher matcher)
    {
        if (string.IsNullOrWhiteSpace(tablesFolder))
        {
            return Empty;
        }

        var byGame = new Dictionary<string, List<LocalTable>>(StringComparer.Ordinal);
        var unmatched = new List<LocalTable>();
        var games = new Dictionary<string, CatalogGame>(StringComparer.Ordinal);
        foreach (var table in TableScanner.Scan(tablesFolder))
        {
            if (matcher.GameOf(table) is { } game)
            {
                if (!byGame.TryGetValue(game.Id, out var tables))
                {
                    byGame[game.Id] = tables = [];
                }

                tables.Add(table);
                games[table.TablePath] = game;
            }
            else
            {
                unmatched.Add(table);
            }
        }

        return new LocalLibrary(byGame, unmatched, games);
    }
}
