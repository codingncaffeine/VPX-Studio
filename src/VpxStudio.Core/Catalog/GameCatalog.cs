using System.Text.Json;

namespace VpxStudio.Core.Catalog;

/// <summary>The loaded game database, with the lookups the matcher needs.</summary>
public sealed class GameCatalog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, CatalogGame> _byId;
    private readonly Dictionary<string, List<CatalogGame>> _byRom;

    public GameCatalog(IReadOnlyList<CatalogGame> games)
    {
        Games = games;
        _byId = new Dictionary<string, CatalogGame>(StringComparer.Ordinal);
        _byRom = new Dictionary<string, List<CatalogGame>>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in games)
        {
            _byId[game.Id] = game;
            foreach (var rom in game.RomNames)
            {
                if (!_byRom.TryGetValue(rom, out var list))
                {
                    _byRom[rom] = list = [];
                }

                list.Add(game);
            }
        }
    }

    public IReadOnlyList<CatalogGame> Games { get; }

    public CatalogGame? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The games that list the given ROM set name.</summary>
    public IReadOnlyList<CatalogGame> GamesWithRom(string romName) =>
        _byRom.TryGetValue(romName, out var list) ? list : [];

    public static async Task<GameCatalog> LoadAsync(Stream json, CancellationToken cancel = default)
    {
        var games = await JsonSerializer.DeserializeAsync<List<CatalogGame>>(json, Options, cancel).ConfigureAwait(false);
        return new GameCatalog(games ?? []);
    }

    public static async Task<GameCatalog> LoadAsync(string path, CancellationToken cancel = default)
    {
        await using var stream = File.OpenRead(path);
        return await LoadAsync(stream, cancel).ConfigureAwait(false);
    }
}
