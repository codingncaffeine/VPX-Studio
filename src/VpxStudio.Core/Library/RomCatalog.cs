using System.Globalization;
using System.Text.Json;
using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

/// <summary>One ROM the emulator knows: its name, the machine and version it is ("Comet Chasers (2.7)"), and the ROM it is a variant of.</summary>
public sealed record RomSet(string Id, string Description, string Manufacturer, string Root)
{
    /// <summary>The year the list gives the ROM, or 0. A later variant of a machine's ROM carries its own year.</summary>
    public int Year { get; init; }

    /// <summary>The ROM whose archive the emulator looks in for files that this one lacks, or null.</summary>
    public string? Parent { get; init; }
}

/// <summary>
/// The emulator's own list of ROMs, which Visual Pinball ships with its PinMAME plugin. It names every ROM of
/// every machine the emulator runs, so the app can say what a table's ROM is called even when the table list
/// has no download for it.
/// </summary>
public sealed class RomCatalog
{
    private readonly Dictionary<string, RomSet> _byId;
    private readonly ILookup<string, RomSet> _byRoot;
    private readonly List<(RomSet Set, string Title, string Maker)> _titles;

    private RomCatalog(IEnumerable<RomSet> sets)
    {
        _byId = new Dictionary<string, RomSet>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in sets)
        {
            _byId.TryAdd(set.Id, set);
        }

        _byRoot = _byId.Values.ToLookup(set => set.Root, StringComparer.OrdinalIgnoreCase);
        _titles = _byId.Values
            .Select(set => (set, NameNormalizer.Normalize(TitleOf(set.Description)), NameNormalizer.Normalize(set.Manufacturer)))
            .ToList();
    }

    public static RomCatalog Empty { get; } = new([]);

    public int Count => _byId.Count;

    /// <summary>Where the list is in a Visual Pinball install, given the install's program.</summary>
    public static string PathFor(string program) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "plugins", "pinmame", "gamedefs", "catalog", "pinmame.json");

    /// <summary>Reads the list from a Visual Pinball install. An install without one, or with one that cannot be read, gives an empty list.</summary>
    public static RomCatalog Load(string? program)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(program) || !File.Exists(PathFor(program)))
            {
                return Empty;
            }

            using var file = File.OpenRead(PathFor(program));
            using var document = JsonDocument.Parse(file);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("drivers", out var drivers) || drivers.ValueKind != JsonValueKind.Array)
            {
                return Empty;
            }

            var sets = new List<RomSet>();
            foreach (var driver in drivers.EnumerateArray())
            {
                if (driver.ValueKind == JsonValueKind.Object && Text(driver, "id") is { Length: > 0 } id)
                {
                    sets.Add(new RomSet(id.ToLowerInvariant(), Text(driver, "description") ?? id, Text(driver, "manufacturer") ?? "", (Text(driver, "root_driver") ?? id).ToLowerInvariant())
                    {
                        Parent = Text(driver, "clone_of") is { Length: > 0 } parent ? parent.ToLowerInvariant() : null,
                        Year = int.TryParse(Text(driver, "year"), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : 0,
                    });
                }
            }

            return new RomCatalog(sets);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return Empty;
        }
    }

    public RomSet? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The ROMs whose archives the emulator looks in for files that a ROM lacks, nearest first: an earlier version, or chips that many machines share.</summary>
    public IReadOnlyList<string> ParentsOf(string id)
    {
        var parents = new List<string>();
        for (var parent = Find(id)?.Parent; parent is not null && parent != id && !parents.Contains(parent); parent = Find(parent)?.Parent)
        {
            parents.Add(parent);
        }

        return parents;
    }

    /// <summary>
    /// ROMs whose names begin with a short name a script uses, for a script that names its ROM without the
    /// version every real ROM name carries ("abc" for "abc_320").
    /// </summary>
    public IReadOnlyList<RomSet> NamedLike(string shortName) =>
        Ordered(_byId.Values.Where(set => set.Id.StartsWith(shortName + "_", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Every ROM of the machine a game is. The ROMs already known for the game say which machine that is; without
    /// any, the machine is found by its name and maker.
    /// </summary>
    public IReadOnlyList<RomSet> For(CatalogGame game, IEnumerable<string> knownRoms)
    {
        var roots = knownRoms.Select(Find).OfType<RomSet>().Select(set => set.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (roots.Count == 0)
        {
            // The names must be the same once punctuation and articles are set aside: a near match is another
            // machine (a sequel, a numbered edition), and another machine's ROM names would be worse than none.
            // The list often adds the edition in brackets ("Machine (Pro)"), which the emulator's name leaves
            // out; when the full name finds nothing, the name without it is tried.
            var maker = NameNormalizer.Normalize(game.Manufacturer);
            var edition = game.Name.IndexOf(" (", StringComparison.Ordinal);
            foreach (var name in new[] { game.Name, edition > 0 ? game.Name[..edition] : null }.OfType<string>().Select(NameNormalizer.Normalize))
            {
                foreach (var (set, title, setMaker) in _titles)
                {
                    if (maker.Length > 0 && setMaker.Length > 0 && name.Length > 0
                        && (setMaker.Contains(maker, StringComparison.Ordinal) || maker.Contains(setMaker, StringComparison.Ordinal))
                        && title == name)
                    {
                        roots.Add(set.Root);
                    }
                }

                if (roots.Count > 0)
                {
                    break;
                }
            }
        }

        return Ordered(roots.SelectMany(root => _byRoot[root]));
    }

    /// <summary>The ROM the others are variants of first, then the rest with the highest names (the newest versions) first.</summary>
    private static List<RomSet> Ordered(IEnumerable<RomSet> sets) =>
        sets.DistinctBy(set => set.Id)
            .OrderByDescending(set => set.Id.Equals(set.Root, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(set => set.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>"Adventures of Sample, The (3.20)" is the machine "The Adventures of Sample".</summary>
    private static string TitleOf(string description)
    {
        var version = description.LastIndexOf(" (", StringComparison.Ordinal);
        var title = version > 0 && description.EndsWith(')') ? description[..version] : description;

        // A version can be followed by a note in brackets of its own: "Machine (V1.70.0) (Colored MOD)".
        version = title.LastIndexOf(" (", StringComparison.Ordinal);
        if (version > 0 && title.EndsWith(')') && title[(version + 2)..].Any(char.IsAsciiDigit))
        {
            title = title[..version];
        }

        return title.EndsWith(", The", StringComparison.OrdinalIgnoreCase) ? "The " + title[..^5] : title;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
