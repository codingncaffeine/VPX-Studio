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

    /// <summary>The site a link belongs to, or null when it is somewhere the app cannot sign in to.</summary>
    public static SiteInfo? ForUrl(Uri uri) => All.FirstOrDefault(site => site.Owns(uri));
}
