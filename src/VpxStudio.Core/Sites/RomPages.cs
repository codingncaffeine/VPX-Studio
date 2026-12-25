namespace VpxStudio.Core.Sites;

/// <summary>
/// Which page of a member site offers a ROM, for the many ROMs the table list has no link for. It ships with the
/// app as a list of ROM names and page numbers; the files themselves stay on the sites.
/// </summary>
public sealed class RomPages
{
    private static readonly Lazy<RomPages> Shipped = new(ReadShipped);
    private readonly Dictionary<string, (string? PinballNirvana, string? VpUniverse)> _pages = new(StringComparer.OrdinalIgnoreCase);

    private RomPages()
    {
    }

    /// <summary>The list that comes with the app.</summary>
    public static RomPages BuiltIn => Shipped.Value;

    public int Count => _pages.Count;

    /// <summary>Reads a list: a ROM's name and its page's number on each site per line, with a dash where a site doesn't have it.</summary>
    public static RomPages Read(TextReader text)
    {
        var pages = new RomPages();
        while (text.ReadLine() is { } line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && !line.StartsWith('#'))
            {
                pages._pages[parts[0]] = (Number(parts[1]), Number(parts[2]));
            }
        }

        return pages;
    }

    /// <summary>The pages that offer a ROM, at most one per site.</summary>
    public IReadOnlyList<string> For(string romName)
    {
        var found = new List<string>();
        if (_pages.TryGetValue(romName, out var page))
        {
            // Both sites lead a page's number on to its full address.
            if (page.PinballNirvana is { } resource)
            {
                found.Add($"https://pinballnirvana.com/forums/resources/{resource}/");
            }

            if (page.VpUniverse is { } file)
            {
                found.Add($"https://vpuniverse.com/files/file/{file}-rom/");
            }
        }

        return found;
    }

    /// <summary>
    /// Every place to get a ROM, best first: the pages the table list links, then this list's page on each site
    /// the table list has none for. Pinball Nirvana comes before VPUniverse, whose few downloads a day are
    /// better kept for the tables, and the sites only a browser can use come after both.
    /// </summary>
    public IReadOnlyList<string> PlacesFor(string romName, IEnumerable<string> listed)
    {
        var places = listed.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sites = places.Select(SiteOf).OfType<SiteId>().ToHashSet();
        places.AddRange(For(romName).Where(page => SiteOf(page) is { } site && !sites.Contains(site)));
        return places.OrderBy(page => SiteOf(page) switch
        {
            SiteId.PinballNirvana => 0,
            SiteId.VpUniverse => 1,
            SiteId.VpForums => 2,
            _ => 3,
        }).ToList();
    }

    private static SiteId? SiteOf(string page) => Uri.TryCreate(page, UriKind.Absolute, out var uri) ? KnownSites.ForUrl(uri)?.Id : null;

    private static string? Number(string text) => text.All(char.IsAsciiDigit) ? text : null;

    private static RomPages ReadShipped()
    {
        using var stream = typeof(RomPages).Assembly.GetManifestResourceStream("RomPages.txt")!;
        using var text = new StreamReader(stream);
        return Read(text);
    }
}
