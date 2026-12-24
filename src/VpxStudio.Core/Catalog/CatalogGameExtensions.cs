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

    /// <summary>The first working link of a file, or null when it has none.</summary>
    public static string? PageUrl(this CatalogFile file) =>
        (file.Urls ?? []).Where(url => !url.Broken).Select(url => url.Url).FirstOrDefault(url => !string.IsNullOrEmpty(url));
}
