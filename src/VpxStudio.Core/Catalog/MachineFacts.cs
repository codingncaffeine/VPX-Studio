using System.Globalization;
using System.Text.Json;

namespace VpxStudio.Core.Catalog;

/// <summary>A page about a real machine.</summary>
public sealed record MachineLink(string Title, Uri Page);

/// <summary>What the Open Pinball Database says about a real machine.</summary>
/// <param name="Made">When it was made, or null.</param>
/// <param name="Display">What it shows the score on, in words, or null.</param>
/// <param name="People">Who made it, as "Design" and the names.</param>
/// <param name="Features">What it has, in the database's words.</param>
/// <param name="Links">Pages with its rules and more.</param>
public sealed record MachineFacts(DateOnly? Made, string? Display, IReadOnlyList<(string Role, string Names)> People, IReadOnlyList<string> Features, IReadOnlyList<MachineLink> Links);

/// <summary>The real machines, by their number in the Internet Pinball Database, which the table list gives too.</summary>
public sealed class MachineFactsIndex
{
    private static readonly (string Role, string Title)[] Roles =
    [
        ("design", "Design"), ("art", "Art"), ("mechanics", "Mechanics"), ("software", "Software"),
        ("dots_animation", "Animation"), ("music", "Music"), ("sound", "Sound"),
    ];

    private readonly Dictionary<int, MachineFacts> _byNumber;

    private MachineFactsIndex(Dictionary<int, MachineFacts> byNumber) => _byNumber = byNumber;

    public static MachineFactsIndex Empty { get; } = new([]);

    public int Count => _byNumber.Count;

    public MachineFacts? For(CatalogGame game) => game.IpdbNumber() is { } number ? _byNumber.GetValueOrDefault(number) : null;

    public static async Task<MachineFactsIndex> LoadAsync(Stream json, CancellationToken cancel = default)
    {
        using var document = await JsonDocument.ParseAsync(json, cancellationToken: cancel).ConfigureAwait(false);
        var machines = new Dictionary<int, MachineFacts>();
        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object && Text(entry, "entryType") == "machine"
                    && entry.TryGetProperty("ipdbId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number))
                {
                    machines.TryAdd(number, Read(entry));
                }
            }
        }

        return new MachineFactsIndex(machines);
    }

    private static MachineFacts Read(JsonElement entry)
    {
        var people = Items(entry, "people")
            .Select(person => (Role: Text(person, "role"), Name: Text(person, "name"),
                Order: person.ValueKind == JsonValueKind.Object && person.TryGetProperty("index", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out var index) ? index : int.MaxValue))
            .Where(person => person.Name is not null).ToList();
        var links = new List<MachineLink>();
        foreach (var (name, title) in new[] { ("pinballPrimerUrl", "How to play it, on Pinball Primer"), ("pinballRulesUrl", "Its rules"), ("bobsGuideUrl", "Bob's Guide"), ("pinballCardsUrl", "Its instruction cards") })
        {
            if (Uri.TryCreate(Text(entry, name), UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp))
            {
                links.Add(new MachineLink(title, page));
            }
        }

        return new MachineFacts(
            DateOnly.TryParseExact(Text(entry, "manufactureDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var made) ? made : null,
            Text(entry, "display") switch
            {
                "reels" => "Score reels",
                "lights" => "Lights",
                "alphanumeric" => "Segment displays",
                "dmd" => "Dot matrix display",
                "lcd" => "LCD screen",
                "cga" => "CRT monitor",
                _ => null,
            },
            Roles.Select(role => (role.Title, string.Join(", ", people.Where(person => person.Role == role.Role).OrderBy(person => person.Order).Select(person => person.Name).Distinct())))
                .Where(role => role.Item2.Length > 0).ToList(),
            Items(entry, "features").Select(feature => feature.ValueKind == JsonValueKind.String ? feature.GetString() : Text(feature, "name")).OfType<string>().Where(feature => feature.Length > 0).ToList(),
            links);
    }

    private static IEnumerable<JsonElement> Items(JsonElement from, string name) =>
        from.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static string? Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}
