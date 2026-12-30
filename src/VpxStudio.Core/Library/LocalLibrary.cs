using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

/// <summary>The tables on this computer, sorted by the game in the list each one is.</summary>
public sealed class LocalLibrary
{
    private readonly Dictionary<string, List<LocalTable>> _byGame;
    private readonly Dictionary<string, CatalogGame> _games;
    private readonly Dictionary<string, TableVersion> _versions = new(StringComparer.Ordinal);

    private LocalLibrary(Dictionary<string, List<LocalTable>> byGame, IReadOnlyList<LocalTable> unmatched, Dictionary<string, CatalogGame>? games = null)
    {
        _games = games ?? [];
        _byGame = byGame;
        foreach (var table in Tables)
        {
            if (GameOf(table.TablePath) is { } game && TableVersions.Of(table, game) is { } version)
            {
                _versions[table.TablePath] = version;
            }
        }

        Unmatched = unmatched;
    }

    public static LocalLibrary Empty { get; } = new([], []);

    /// <summary>The number of games the user has at least one table of.</summary>
    public int GameCount => _byGame.Count;

    /// <summary>Tables the list has no sure match for. The user can say which game each one is.</summary>
    public IReadOnlyList<LocalTable> Unmatched { get; }

    public bool Has(string gameId) => _byGame.ContainsKey(gameId);

    /// <summary>Which entry of the list a table is, and whether a newer version of it is out. Null when that can't be told.</summary>
    public TableVersion? VersionOf(string tablePath) => _versions.GetValueOrDefault(tablePath);

    /// <summary>True when a newer version of one of the user's tables of a game is out.</summary>
    public bool HasNewer(string gameId) => For(gameId).Any(table => VersionOf(table.TablePath) is { IsNewer: true });

    /// <summary>Every table on this computer that was matched to a game.</summary>
    public IEnumerable<LocalTable> Tables => _byGame.Values.SelectMany(tables => tables);

    /// <summary>Every table in the folder, whether the list has a game for it or not.</summary>
    public IEnumerable<LocalTable> All => Tables.Concat(Unmatched);

    /// <summary>The game a table was matched to, or null for one the list has no sure match for.</summary>
    public CatalogGame? GameOf(string tablePath) => _games.GetValueOrDefault(tablePath);

    /// <summary>The user's tables of a game: the primary one first, the others by name.</summary>
    public IReadOnlyList<LocalTable> For(string gameId) => _byGame.TryGetValue(gameId, out var tables) ? tables : [];

    /// <summary>Reads the Tables folder and matches every table in it. Touches the disk: call it from a worker.</summary>
    public static LocalLibrary Scan(string? tablesFolder, TableMatcher matcher)
    {
        return string.IsNullOrWhiteSpace(tablesFolder) ? Empty : Of(TableScanner.Scan(tablesFolder), matcher);
    }

    /// <summary>Matches tables that are already known to their games, without touching the disk.</summary>
    public static LocalLibrary Of(IEnumerable<LocalTable> found, TableMatcher matcher)
    {
        var byGame = new Dictionary<string, List<LocalTable>>(StringComparer.Ordinal);
        var unmatched = new List<LocalTable>();
        var games = new Dictionary<string, CatalogGame>(StringComparer.Ordinal);
        foreach (var table in found)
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

        foreach (var (id, tables) in byGame.Where(one => one.Value.Count > 1).ToList())
        {
            byGame[id] = tables.OrderByDescending(table => table.PrimarySince ?? DateTimeOffset.MinValue).ToList();
        }

        return new LocalLibrary(byGame, unmatched, games);
    }
}
