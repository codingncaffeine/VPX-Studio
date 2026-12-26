namespace VpxStudio.Core.Catalog;

public static class CatalogGameExtensions
{
    /// <summary>What the list marks a download with that only holds changes to somebody's table, and is no table by itself.</summary>
    private const string Patch = "VPU Patch";

    /// <summary>The tables made for Visual Pinball X, newest first. Patches are left out: there is nothing in them to play.</summary>
    public static IReadOnlyList<CatalogFile> VpxTables(this CatalogGame game) =>
        (game.TableFiles ?? [])
            .Where(file => file.TableFormat is null || string.Equals(file.TableFormat, "VPX", StringComparison.OrdinalIgnoreCase))
            .Where(file => file.Features is null || !file.Features.Contains(Patch, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(file => file.UpdatedAt)
            .ToList();

    /// <summary>The game's number in the Internet Pinball Database, or null for one that is not in it.</summary>
    public static int? IpdbNumber(this CatalogGame game) =>
        game.IpdbUrl is { } page && page.LastIndexOf("id=", StringComparison.OrdinalIgnoreCase) is >= 0 and var at
        && int.TryParse(string.Concat(page[(at + 3)..].TakeWhile(char.IsAsciiDigit)), out var number) ? number : null;

    /// <summary>The table file that is offered on a page, or null when the page is not one of the game's.</summary>
    public static CatalogFile? TableOn(this CatalogGame game, string page) =>
        game.VpxTables().FirstOrDefault(file => (file.Urls ?? []).Any(url => string.Equals(url.Url, page, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A picture of the table: the newest table file's own, else the game's.</summary>
    public static string? PreviewUrl(this CatalogGame game) =>
        game.VpxTables().Select(file => file.ImgUrl).FirstOrDefault(url => !string.IsNullOrEmpty(url))
        ?? (string.IsNullOrEmpty(game.ImgUrl) ? null : game.ImgUrl);

    /// <summary>
    /// For a ROM entry: the ROM's name as the emulator knows it, in lower case. The list mostly gives it plainly,
    /// but some entries add ".zip" or a note in brackets.
    /// </summary>
    public static string? RomName(this CatalogFile file)
    {
        var name = (file.Version ?? "").Trim().ToLowerInvariant();
        var note = name.IndexOfAny([' ', '(']);
        if (note > 0)
        {
            name = name[..note];
        }

        if (name.EndsWith(".zip", StringComparison.Ordinal))
        {
            name = name[..^4];
        }

        name = name.Trim('.', ' ');
        return name.Length > 0 ? name : null;
    }

    /// <summary>The first working link of a file, or null when it has none.</summary>
    public static string? PageUrl(this CatalogFile file) =>
        (file.Urls ?? []).Where(url => !url.Broken).Select(url => url.Url).FirstOrDefault(url => !string.IsNullOrEmpty(url));
}
