using System.Globalization;
using System.Text;

namespace VpxStudio.Core.Catalog;

/// <summary>Someone who makes tables: the name as it is spelled most often, and the number of games they made a table of.</summary>
public sealed record TableAuthor(string Name, int Games)
{
    /// <summary>What all the spellings of the name have in common.</summary>
    public string Key { get; } = TableAuthors.KeyOf(Name);

    public override string ToString() => Name;
}

/// <summary>
/// The people who made the tables in the list. The same person can be spelled in more than one way ("Quill Maker",
/// "quillmaker", "Quillmaker1"), and counts as one.
/// </summary>
public sealed class TableAuthors
{
    private readonly Dictionary<string, TableAuthor> _byKey;
    private readonly Dictionary<string, IReadOnlyList<string>> _ofGame;

    public TableAuthors(IEnumerable<CatalogGame> games)
    {
        var spellings = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var made = new Dictionary<string, int>(StringComparer.Ordinal);
        _ofGame = new(StringComparer.Ordinal);
        foreach (var game in games)
        {
            // The newest table comes first, and its first name is the one the table goes by.
            var names = game.VpxTables().OrderByDescending(file => file.UpdatedAt).SelectMany(file => file.Authors ?? []).ToList();
            var keys = new List<string>();
            foreach (var name in names)
            {
                var key = KeyOf(name);
                if (key.Length == 0)
                {
                    continue;
                }

                if (!spellings.TryGetValue(key, out var seen))
                {
                    spellings[key] = seen = new(StringComparer.Ordinal);
                }

                seen[name.Trim()] = seen.GetValueOrDefault(name.Trim()) + 1;
                if (!keys.Contains(key))
                {
                    keys.Add(key);
                    made[key] = made.GetValueOrDefault(key) + 1;
                }
            }

            _ofGame[game.Id] = keys;
        }

        _byKey = spellings.ToDictionary(
            pair => pair.Key,
            pair => new TableAuthor(pair.Value.OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).First().Key, made[pair.Key]),
            StringComparer.Ordinal);
        All = _byKey.Values.OrderByDescending(author => author.Games).ThenBy(author => author.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static TableAuthors Empty { get; } = new([]);

    /// <summary>Everyone, those with the most games first.</summary>
    public IReadOnlyList<TableAuthor> All { get; }

    /// <summary>The person a name belongs to, however it is spelled.</summary>
    public TableAuthor? Find(string name) => _byKey.GetValueOrDefault(KeyOf(name));

    /// <summary>The person a few typed letters most likely mean: a name that begins with them before one that has them inside.</summary>
    public TableAuthor? Guess(string typed) =>
        Find(typed) ?? (KeyOf(typed) is { Length: > 0 } key
            ? All.Where(author => author.Key.Contains(key, StringComparison.Ordinal)).OrderByDescending(author => author.Key.StartsWith(key, StringComparison.Ordinal)).FirstOrDefault()
            : null);

    /// <summary>True when the person made one of the game's tables, alone or with others.</summary>
    public bool Made(CatalogGame game, TableAuthor author) => _ofGame.GetValueOrDefault(game.Id)?.Contains(author.Key) == true;

    /// <summary>True when the person is one of the names, however they are spelled.</summary>
    public static bool IsAmong(TableAuthor author, IEnumerable<string>? names) => (names ?? []).Any(name => KeyOf(name) == author.Key);

    /// <summary>The first name on the game's newest table.</summary>
    public TableAuthor? LeadOf(CatalogGame game) => _ofGame.GetValueOrDefault(game.Id) is [var first, ..] ? _byKey.GetValueOrDefault(first) : null;

    /// <summary>
    /// A name without what its spellings differ in: capitals, accents, spaces, punctuation, and a lone 1 at its end,
    /// which people add when the name itself was taken. Longer numbers stay: they often tell two people apart.
    /// </summary>
    public static string KeyOf(string name)
    {
        var key = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormKD))
        {
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                key.Append(char.ToLowerInvariant(c));
            }
        }

        if (key.Length > 3 && key[^1] == '1' && char.IsLetter(key[^2]))
        {
            key.Length--;
        }

        return key.ToString();
    }
}
