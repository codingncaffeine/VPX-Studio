namespace VpxStudio.Core.Sites;

public enum SiteId
{
    VpUniverse,
    VpForums,
    PinballNirvana,
}

/// <summary>A community site that offers files to its signed-in members.</summary>
public sealed record SiteInfo(SiteId Id, string Key, string Name, string Host)
{
    public bool Owns(Uri uri) =>
        uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase);
}

public static class KnownSites
{
    public static readonly SiteInfo VpUniverse = new(SiteId.VpUniverse, "vpuniverse", "VPUniverse", "vpuniverse.com");
    public static readonly SiteInfo VpForums = new(SiteId.VpForums, "vpforums", "VPForums", "vpforums.org");
    public static readonly SiteInfo PinballNirvana = new(SiteId.PinballNirvana, "pinballnirvana", "Pinball Nirvana", "pinballnirvana.com");

    public static IReadOnlyList<SiteInfo> All { get; } = [VpUniverse, VpForums, PinballNirvana];

    /// <summary>
    /// The address of a site's own search for a file by name, limited to its downloads. Null for a site whose
    /// search cannot be reached by an address alone.
    /// </summary>
    public static Uri? SearchFor(SiteInfo site, string name)
    {
        var term = Uri.EscapeDataString(name);
        return site.Id switch
        {
            SiteId.VpUniverse => new Uri($"https://vpuniverse.com/search/?q={term}&type=downloads_file"),
            SiteId.VpForums => new Uri($"https://www.vpforums.org/index.php?app=core&module=search&do=search&search_term={term}&search_app=downloads"),
            _ => null,
        };
    }

    /// <summary>The site a link belongs to, or null when it is somewhere the app cannot sign in to.</summary>
    public static SiteInfo? ForUrl(Uri uri) => All.FirstOrDefault(site => site.Owns(uri));
}
