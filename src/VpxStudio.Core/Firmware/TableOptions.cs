namespace VpxStudio.Core.Firmware;

/// <summary>
/// The options a player has saved for one table, in the settings file Visual Pinball keeps beside it. Only the
/// options asked for are changed; every other line of the file stays as it is.
/// </summary>
public static class TableOptions
{
    private const string Section = "[TableOption]";

    /// <summary>The settings file Visual Pinball reads for a table: one named after the table, else one named after its folder.</summary>
    public static string PathFor(string tablePath)
    {
        var folder = Path.GetDirectoryName(tablePath)!;
        var own = Path.ChangeExtension(tablePath, ".ini");
        var shared = Path.Combine(folder, Path.GetFileName(folder) + ".ini");
        return !File.Exists(own) && File.Exists(shared) ? shared : own;
    }

    /// <summary>
    /// True when a settings file can be added without a side effect. A table with an old camera file (.pov) and
    /// no settings file gets its camera from the old file, and stops doing so once a settings file is there.
    /// </summary>
    public static bool CanBeSaved(string tablePath) =>
        File.Exists(PathFor(tablePath)) || !File.Exists(Path.ChangeExtension(tablePath, ".pov"));

    /// <summary>The file's text with some options set.</summary>
    public static string With(string text, IReadOnlyDictionary<string, int> options)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Length == 0 ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').ToList();
        var left = new Dictionary<string, int>(options, StringComparer.OrdinalIgnoreCase);
        var begins = lines.FindIndex(line => line.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
        if (begins < 0)
        {
            if (lines.Count > 0)
            {
                lines.Add("");
            }

            begins = lines.Count;
            lines.Add(Section);
        }

        var ends = lines.FindIndex(begins + 1, line => line.TrimStart().StartsWith('['));
        ends = ends < 0 ? lines.Count : ends;
        for (var index = begins + 1; index < ends; index++)
        {
            var equals = lines[index].IndexOf('=');
            if (equals > 0 && !lines[index].TrimStart().StartsWith(';') && left.Remove(lines[index][..equals].Trim(), out var value))
            {
                lines[index] = $"{lines[index][..equals].TrimEnd()} = {value}";
            }
        }

        while (ends > begins + 1 && lines[ends - 1].Trim().Length == 0)
        {
            ends--;
        }

        lines.InsertRange(ends, left.Select(option => $"{option.Key} = {option.Value}"));
        return string.Join(newline, lines) + newline;
    }
}
