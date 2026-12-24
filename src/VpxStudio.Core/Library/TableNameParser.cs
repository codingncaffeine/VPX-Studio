using System.Globalization;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Library;

/// <summary>What a table's file name says about it.</summary>
public sealed record ParsedTableName(string Title, string? Manufacturer, int? Year);

/// <summary>
/// Reads the community's naming convention, "Title (Manufacturer Year) version and notes", and makes the best of
/// names that do not follow it.
/// </summary>
public static partial class TableNameParser
{
    [GeneratedRegex(@"^(?<title>.*?)\s*\((?<maker>[^()]*?)\s*(?<year>(19|20)\d{2})\)")]
    private static partial Regex Convention();

    [GeneratedRegex(@"[\[(]|\s+v?\d+\.\d|\s+v\d+\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotesStart();

    [GeneratedRegex(@"\b(?<year>(19|20)\d{2})\s*$")]
    private static partial Regex TrailingYear();

    [GeneratedRegex(@"\s+vpx\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingFormat();

    public static ParsedTableName Parse(string fileNameWithoutExtension)
    {
        var name = fileNameWithoutExtension.Replace('_', ' ').Trim();
        var match = Convention().Match(name);
        if (match.Success && match.Groups["title"].Value.Trim().Length > 0)
        {
            var maker = match.Groups["maker"].Value.Trim();
            return new ParsedTableName(
                match.Groups["title"].Value.Trim(),
                maker.Length > 0 ? maker : null,
                int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture));
        }

        var notes = NotesStart().Match(name);
        var title = notes.Success && notes.Index > 0 ? name[..notes.Index] : name;
        title = TrailingFormat().Replace(title, "").Trim();

        int? year = null;
        var trailing = TrailingYear().Match(title);
        if (trailing.Success && trailing.Index > 0)
        {
            year = int.Parse(trailing.Groups["year"].Value, CultureInfo.InvariantCulture);
            title = title[..trailing.Index].Trim();
        }

        return new ParsedTableName(title.Length > 0 ? title : name, null, year);
    }
}
