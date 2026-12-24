using System.Globalization;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Catalog;

/// <summary>
/// Searches the catalog by words: every word typed must begin a word of the game's name, manufacturer, year,
/// designers or table authors. Built once per catalog; a search is a pass over prepared text.
/// </summary>
public sealed class CatalogSearch
{
    private readonly List<(CatalogGame Game, string[] Words, string Name)> _entries;

    public CatalogSearch(GameCatalog catalog)
    {
        _entries = catalog.Games
            .Select(game =>
            {
                var text = string.Join(' ', new[] { game.Name, game.Manufacturer, game.Year.ToString(CultureInfo.InvariantCulture) }
                    .Concat(game.Designers ?? [])
                    .Concat((game.TableFiles ?? []).SelectMany(file => file.Authors ?? [])));
                return (game, NameNormalizer.Words(text).Distinct(StringComparer.Ordinal).ToArray(), NameNormalizer.Normalize(game.Name));
            })
            .OrderBy(entry => entry.Item3, StringComparer.Ordinal)
            .ThenBy(entry => entry.game.Year)
            .ToList();
    }

    /// <summary>The games matching the query, in name order with names that start with the query first. An empty query returns every game.</summary>
    public IReadOnlyList<CatalogGame> Find(string query)
    {
        var terms = NameNormalizer.Words(query);
        if (terms.Count == 0)
        {
            return _entries.Select(entry => entry.Game).ToList();
        }

        var phrase = string.Join(' ', terms);
        return _entries
            .Where(entry => terms.All(term => entry.Words.Any(word => word.StartsWith(term, StringComparison.Ordinal))))
            .OrderByDescending(entry => entry.Name.StartsWith(phrase, StringComparison.Ordinal))
            .Select(entry => entry.Game)
            .ToList();
    }
}
