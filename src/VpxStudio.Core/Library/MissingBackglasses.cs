using VpxStudio.Core.Catalog;
using VpxStudio.Core.Sites;

namespace VpxStudio.Core.Library;

/// <summary>A game the player has a table of, in a folder without a backglass file.</summary>
/// <param name="Game">The game.</param>
/// <param name="Folder">The table's folder.</param>
/// <param name="Page">The page of the newest backglass on a site the app can download from. Null when the table list has none there.</param>
public sealed record MissingBackglass(CatalogGame Game, string Folder, Uri? Page);

/// <summary>Finds the games whose tables have no backglass file beside them, and where the table list has one for each.</summary>
public static class MissingBackglasses
{
    public static IReadOnlyList<MissingBackglass> Find(LocalLibrary library)
    {
        var missing = new List<MissingBackglass>();
        foreach (var folder in library.Tables.GroupBy(table => table.Folder, StringComparer.Ordinal))
        {
            try
            {
                if (folder.Select(table => library.GameOf(table.TablePath)).FirstOrDefault(game => game is not null) is not { } game
                    || Directory.EnumerateFiles(folder.Key, "*.directb2s", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Any())
                {
                    continue;
                }

                // The newest one that is on a site the app can sign in to. A site that only lets a browser in is no use to a queue.
                var page = (game.B2sFiles ?? []).OrderByDescending(file => file.UpdatedAt)
                    .SelectMany(file => file.Urls ?? [])
                    .Where(url => !url.Broken && Uri.TryCreate(url.Url, UriKind.Absolute, out var there) && KnownSites.ForUrl(there) is { BrowserOnly: false })
                    .Select(url => new Uri(url.Url!))
                    .FirstOrDefault();
                missing.Add(new MissingBackglass(game, folder.Key, page));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A folder that can't be read is not one to put a file in.
            }
        }

        return missing.OrderBy(one => one.Game.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
