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

    /// <summary>
    /// Every page the list links a ROM on, across all the games that use it: a ROM is the same file wherever
    /// it is offered, so a second game's link is a second place to get it. Broken links are left out.
    /// </summary>
    public IReadOnlyList<string> PagesForRom(string romName) =>
        GamesWithRom(romName)
            .SelectMany(game => game.RomFiles ?? [])
            .Where(file => string.Equals(file.RomName(), romName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(file => file.Urls ?? [])
            .Where(url => !url.Broken && !string.IsNullOrWhiteSpace(url.Url))
            .Select(url => url.Url!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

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
