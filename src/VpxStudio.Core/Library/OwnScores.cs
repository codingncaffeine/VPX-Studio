using System.Globalization;
using System.Text.RegularExpressions;
using VpxStudio.Core.Play;

namespace VpxStudio.Core.Library;

/// <summary>
/// The high score list of a table that has no machine in it, or one that says nothing. The table's script keeps the list
/// itself, and Visual Pinball saves it in "user/VPReg.ini" beside the table. It is a plain text file anyone can change, so
/// these scores are only for the player and never go online. The file is only read.
/// </summary>
public static partial class OwnScores
{
    /// <summary>The scripts save their scores in a line like: SaveValue TableName, "HighScore1", HighScore(0)</summary>
    [GeneratedRegex(@"^[^'\r\n]*?\bSaveValue\s*\(?\s*(?:""(?<text>[^""\r\n]+)""|(?<name>\w+))\s*,\s*""(?:HighScore1?|HiScore)""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Saving();

    [GeneratedRegex(@"^HighScore\d{1,2}$|^HiScore$", RegexOptions.IgnoreCase)]
    private static partial Regex Place();

    /// <summary>The name a script saves its high scores under, or null when it saves none.</summary>
    public static string? NameIn(string script)
    {
        if (Saving().Match(script) is not { Success: true } saving)
        {
            return null;
        }

        if (saving.Groups["text"] is { Success: true } text)
        {
            return text.Value;
        }

        // The name is a constant, or a variable that is given one.
        var name = saving.Groups["name"].Value;
        for (var step = 0; step < 3; step++)
        {
            var given = Regex.Match(script, $@"^[^'\r\n]*?(?<![\w.]){Regex.Escape(name)}\s*=\s*(?:""(?<text>[^""\r\n]+)""|(?<name>[A-Za-z]\w*)\s*(?:$|'|:))", RegexOptions.IgnoreCase | RegexOptions.Multiline, TimeSpan.FromSeconds(2));
            if (!given.Success)
            {
                return null;
            }

            if (given.Groups["text"].Success)
            {
                return given.Groups["text"].Value;
            }

            name = given.Groups["name"].Value;
        }

        return null;
    }

    /// <summary>The list as it was saved last, the best score first. Null when the table saves none, or has saved nothing yet. It touches the disk: call it from a worker.</summary>
    public static IReadOnlyList<ListedScore>? Read(LocalTable table)
    {
        if (table.ScoreName is not { } name)
        {
            return null;
        }

        try
        {
            var file = Path.Combine(table.Folder, "user", "VPReg.ini");
            if (!File.Exists(file))
            {
                return null;
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var isHere = false;
            foreach (var line in File.ReadLines(file).Select(line => line.Trim()))
            {
                if (line.StartsWith('['))
                {
                    isHere = line.Trim('[', ']', ' ').Equals(name, StringComparison.OrdinalIgnoreCase);
                }
                else if (isHere && line.IndexOf('=') is > 0 and var at)
                {
                    values[line[..at].Trim()] = line[(at + 1)..].Trim();
                }
            }

            var list = values.Where(one => Place().IsMatch(one.Key))
                .Select(one => double.TryParse(one.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var score) && score is >= 1 and < 1e15
                    ? new ListedScore((long)score, values.GetValueOrDefault(one.Key + "Name") is { Length: > 0 } initials ? initials.Trim() : null) : null)
                .OfType<ListedScore>().OrderByDescending(one => one.Score).ToList();
            return list.Count > 0 ? list : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The scores that came onto the list since then, the best one first. Each takes the place of a lower one: of the lowest on
    /// most tables, and on some of the one it was made in place of. A list that lost a score to a lower one was cleared or
    /// changed by hand, and then none of it counts.
    /// </summary>
    public static IReadOnlyList<long> New(IReadOnlyList<ListedScore>? before, IReadOnlyList<ListedScore>? after)
    {
        if (before is null || after is null || before.Count != after.Count)
        {
            return [];
        }

        var (made, gone) = (after.Select(one => one.Score).ToList(), before.Select(one => one.Score).ToList());
        foreach (var score in gone.Where(made.Remove).ToList())
        {
            gone.Remove(score);
        }

        // One game can take two places on a list, and is one score all the same.
        return made.OrderDescending().Zip(gone.OrderDescending()).All(pair => pair.First > pair.Second) ? made.Distinct().OrderDescending().ToList() : [];
    }
}
