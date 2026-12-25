using System.Security.Cryptography;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Media;

/// <summary>
/// The manual of the real machine, as a PDF from ScreenScraper. For a table on this computer it is kept with the
/// table's other media, as "(Manual) name.pdf"; for any other game it stays in the app's cache.
/// </summary>
public sealed class Manuals(HttpClient http, ScreenScraperAccount screenScraper, string folder)
{
    private const int MostBytes = 200 * 1024 * 1024;

    /// <summary>A manual that is on this computer already, or null. It touches the disk: call it from a worker.</summary>
    public string? Find(CatalogGame game, IReadOnlyList<LocalTable> tables)
    {
        foreach (var table in tables)
        {
            var medias = Path.Combine(table.Folder, "medias");
            foreach (var name in new[] { table.Name, Path.GetFileName(table.Folder) })
            {
                if (Path.Combine(medias, $"(Manual) {name}.pdf") is var there && File.Exists(there))
                {
                    return there;
                }
            }
        }

        return File.Exists(Cached(game)) ? Cached(game) : null;
    }

    /// <summary>
    /// Downloads a game's manual and says where it is. Null when ScreenScraper has none. Throws
    /// <see cref="ScreenScraperException"/>, with words for the user, when it could not be had.
    /// </summary>
    public async Task<string?> GetAsync(CatalogGame game, IReadOnlyList<LocalTable> tables, CancellationToken cancel = default)
    {
        if ((await screenScraper.FindAsync(game, cancel).ConfigureAwait(false)).GetValueOrDefault(ScreenScraper.Manual) is not { } asset)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            using var response = await PatientGet.SendAsync(http, asset.Url, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MostBytes)
            {
                throw new ScreenScraperException("The manual could not be downloaded. Try again later.");
            }

            bytes = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new ScreenScraperException("The manual could not be downloaded. Try again later.");
        }

        if (bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).IndexOf("%PDF"u8) < 0
            || (asset.Md5 is { Length: > 0 } sum && !Convert.ToHexString(MD5.HashData(bytes)).Equals(sum, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ScreenScraperException("What ScreenScraper sent is not the manual it announced. Try again later.");
        }

        var path = tables.Count > 0 ? Path.Combine(tables[0].Folder, "medias", $"(Manual) {tables[0].Name}.pdf") : Cached(game);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            await File.WriteAllBytesAsync(part, bytes, cancel).ConfigureAwait(false);
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            File.Delete(part);
        }

        return path;
    }

    private string Cached(CatalogGame game) =>
        Path.Combine(folder, "manual " + string.Concat(game.Id.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '_')) + ".pdf");
}
