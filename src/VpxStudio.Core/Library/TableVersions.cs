using System.Globalization;
using System.Text.RegularExpressions;
using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Library;

/// <summary>Which entry of the table list a table on this computer is, as far as that can be told.</summary>
/// <param name="File">The entry.</param>
/// <param name="Installed">The version the user has.</param>
/// <param name="IsNewer">True when the list has a newer version of it than the user.</param>
/// <param name="IsCertain">True when the app installed the table itself. Otherwise the file's name was read.</param>
public sealed record TableVersion(CatalogFile File, string Installed, bool IsNewer, bool IsCertain);

/// <summary>
/// Tells which version of a table the user has. For a table this app installed, it was written down. For any
/// other, the file's name is all there is to go by: the version number that is written inside a table is rarely
/// kept up to date, and a mod often still has the number of the table it was made from.
/// </summary>
public static partial class TableVersions
{
    [GeneratedRegex(@"\((?:[^()]*\s)?\d{4}\)")]
    private static partial Regex MakerAndYear();

    [GeneratedRegex(@"(?<![\d.])\d{1,3}(?:\.\d{1,4}){1,3}(?![\d.])")]
    private static partial Regex Number();

    public static TableVersion? Of(LocalTable table, CatalogGame game)
    {
        var files = game.VpxTables();
        if (table.InstalledFile is { } noted)
        {
            return files.FirstOrDefault(file => file.Id == noted.Id) is { } same
                ? new TableVersion(same, noted.Version, IsNewer(same.Version, noted.Version), true)
                : null;
        }

        // "Title (Maker 1996)_Author(MOD)3.1": who made it and its version come after the year.
        var name = table.Name;
        var tail = MakerAndYear().Matches(name) is { Count: > 0 } found ? name[(found[^1].Index + found[^1].Length)..] : name;
        if (Number().Match(tail) is not { Success: true } number)
        {
            return null;
        }

        var version = number.Value;
        var words = Words(tail).ToHashSet(StringComparer.Ordinal);
        var by = files.Where(file => file.Authors is [var first, ..] && Author(first) is { Length: > 2 } author && words.Contains(author)).ToList();
        if (by.Count == 1)
        {
            return new TableVersion(by[0], version, IsNewer(by[0].Version, version), false);
        }

        // Without a name to go by, only the very same version number points to an entry, and never to a newer one.
        var alike = (by.Count > 0 ? by : files).Where(file => Compare(file.Version, version) == 0).ToList();
        return alike.Count == 1 ? new TableVersion(alike[0], version, false, false) : null;
    }

    /// <summary>The words of a name without its digits: "Bigus1" and "Bigus" are one author.</summary>
    private static IEnumerable<string> Words(string text) =>
        LettersOnly().Matches(text.ToLowerInvariant()).Select(match => match.Value);

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex LettersOnly();

    private static string Author(string name) => string.Concat(Words(name));

    private static bool IsNewer(string? listed, string installed) => Compare(listed, installed) is > 0;

    /// <summary>Compares two versions number by number. Null when either is not made of plain numbers.</summary>
    internal static int? Compare(string? a, string? b)
    {
        if (Parts(a) is not { } left || Parts(b) is not { } right)
        {
            return null;
        }

        for (var i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            var order = (i < left.Length ? left[i] : 0).CompareTo(i < right.Length ? right[i] : 0);
            if (order != 0)
            {
                return order;
            }
        }

        return 0;
    }

    private static int[]? Parts(string? version)
    {
        var parts = (version ?? "").Trim().TrimStart('v', 'V').Split('.');
        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return null;
            }
        }

        return numbers;
    }
}
