namespace VpxStudio.Core.Catalog;

public static class CatalogGameExtensions
{
    /// <summary>The table files made for Visual Pinball X, newest first.</summary>
    public static IReadOnlyList<CatalogFile> VpxTables(this CatalogGame game) =>
        (game.TableFiles ?? [])
            .Where(file => file.TableFormat is null || string.Equals(file.TableFormat, "VPX", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(file => file.UpdatedAt)
            .ToList();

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
