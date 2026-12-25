namespace VpxStudio.Core.Sites;

public enum SiteId
{
    VpUniverse,
    VpForums,
    PinballNirvana,
}

/// <summary>A community site that offers files to its members.</summary>
/// <param name="BrowserOnly">True for a site that lets nothing but a real browser in: the app has no use for a login there.</param>
public sealed record SiteInfo(SiteId Id, string Key, string Name, string Host, bool BrowserOnly = false)
{
    public bool Owns(Uri uri) =>
        uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase);
}

public static class KnownSites
{
    public static readonly SiteInfo VpUniverse = new(SiteId.VpUniverse, "vpuniverse", "VPUniverse", "vpuniverse.com");
    public static readonly SiteInfo VpForums = new(SiteId.VpForums, "vpforums", "VPForums", "vpforums.org", BrowserOnly: true);
    public static readonly SiteInfo PinballNirvana = new(SiteId.PinballNirvana, "pinballnirvana", "Pinball Nirvana", "pinballnirvana.com");

    public static IReadOnlyList<SiteInfo> All { get; } = [VpUniverse, VpForums, PinballNirvana];

    /// <summary>The sites the app can sign in to.</summary>
    public static IReadOnlyList<SiteInfo> WithLogins { get; } = All.Where(site => !site.BrowserOnly).ToList();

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

    /// <summary>
    /// The maker's own page for a machine's game code, for a maker that publishes it. Today that is one maker,
    /// for the machines it has built since 2000: its page is searched by the machine's name. Null otherwise.
    /// </summary>
    public static (string Name, Uri Page)? MakerCodePage(string manufacturer, int year, string gameName)
    {
        if (!manufacturer.Contains("Stern", StringComparison.OrdinalIgnoreCase) || year < 2000)
        {
            return null;
        }

        // "The Machine (Pro)" is searched for as "Machine": the page lists a machine once, whatever the edition.
        var edition = gameName.IndexOf(" (", StringComparison.Ordinal);
        var title = (edition > 0 ? gameName[..edition] : gameName).Trim();
        if (title.StartsWith("The ", StringComparison.OrdinalIgnoreCase))
        {
            title = title[4..];
        }

        return title.Length == 0 ? null : ("Stern", new Uri("https://wp.sternpinball.com/?post_type=game_code&s=" + Uri.EscapeDataString(title)));
    }

    /// <summary>The site a link belongs to, or null when it is none the app knows.</summary>
    public static SiteInfo? ForUrl(Uri uri) => All.FirstOrDefault(site => site.Owns(uri));
}
