using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Library;

/// <summary>Which score display a table shows.</summary>
public enum ScoreDisplay
{
    /// <summary>Both, as Visual Pinball does by itself.</summary>
    Both,

    /// <summary>Only Visual Pinball's score panel, and not the display that the table draws.</summary>
    Panel,

    /// <summary>Only the display that the table draws.</summary>
    Table,
}

/// <summary>
/// The score displays of one table. Visual Pinball can show a score panel of its own over every game, and many tables draw
/// a display themselves for playing on a desktop, so the score is there twice. The panel is turned off in the settings file
/// beside the table. The table's display is hidden while it is played, by a few lines of script that the plugin runs in it,
/// and the table's file stays as it is.
/// </summary>
/// <param name="Own">The names of the parts that the table draws its display with. Empty when none was found.</param>
/// <param name="HasPanel">True when Visual Pinball shows its score panel, unless this table turns it off.</param>
/// <param name="Shown">What the player has chosen for this table.</param>
public sealed partial record TableDisplays(IReadOnlyList<string> Own, bool HasPanel, ScoreDisplay Shown)
{
    /// <summary>The first build that is known to run a plugin's script the way this one asks for it.</summary>
    public const int FirstRevision = 7000;

    /// <summary>What Visual Pinball is started with, so that the plugin finds the script.</summary>
    public const string Variable = "VPXSTUDIO_SCRIPT";

    /// <summary>The routine in that script. The plugin has the same name for it.</summary>
    private const string Routine = "VpxStudioHide";

    private const string PanelSection = "ScoreView", PanelOutput = "ScoreViewOutput";
    private const string OwnSection = "VpxStudio", HidesOwn = "HideTableDisplay";
    private const int TextBox = 4, Flasher = 20;

    /// <summary>The fewest parts that make a digit: one for each segment.</summary>
    private const int FewestSegments = 7;

    /// <summary>Reads a table's displays. It reads the table's file: call it from a worker.</summary>
    /// <param name="table">The table.</param>
    /// <param name="settingsFile">Visual Pinball's settings file, or null when there is none.</param>
    public static TableDisplays Read(LocalTable table, string? settingsFile)
    {
        var file = TableOptions.PathFor(table.TablePath);
        var here = File.Exists(file) ? VpxInstall.ReadSettingIn(file, PanelSection, PanelOutput)?.Trim() : null;
        var everywhere = settingsFile is not null && File.Exists(settingsFile) ? VpxInstall.ReadSettingIn(settingsFile, PanelSection, PanelOutput)?.Trim() : null;
        var hasPanel = IsOn(everywhere) || IsOn(here);
        return new TableDisplays(OwnOf(table.TablePath), hasPanel, HidesTableDisplay(table) ? ScoreDisplay.Panel : hasPanel && here == "0" ? ScoreDisplay.Table : ScoreDisplay.Both);
    }

    private static bool IsOn(string? output) => !string.IsNullOrEmpty(output) && output != "0";

    /// <summary>True when the player wants the table's own display out of the way.</summary>
    public static bool HidesTableDisplay(LocalTable table) =>
        TableOptions.PathFor(table.TablePath) is var file && File.Exists(file) && VpxInstall.ReadSettingIn(file, OwnSection, HidesOwn)?.Trim() == "1";

    /// <summary>Saves what the player has chosen. Every other line of the settings file stays.</summary>
    public static void Save(LocalTable table, ScoreDisplay shown)
    {
        var file = TableOptions.PathFor(table.TablePath);
        var before = File.Exists(file) ? File.ReadAllText(file) : "";
        var here = File.Exists(file) ? VpxInstall.ReadSettingIn(file, PanelSection, PanelOutput)?.Trim() : null;
        var after = TableOptions.With(before, $"[{OwnSection}]", new Dictionary<string, string?> { [HidesOwn] = shown == ScoreDisplay.Panel ? "1" : null });

        // A panel that the player has set up for this table alone stays as it is.
        if (shown == ScoreDisplay.Table || here == "0")
        {
            after = TableOptions.With(after, $"[{PanelSection}]", new Dictionary<string, string?> { [PanelOutput] = shown == ScoreDisplay.Table ? "0" : null });
        }

        if (after == before)
        {
            return;
        }

        if (!TableOptions.CanBeSaved(table.TablePath))
        {
            throw new InvalidOperationException("This table takes its camera from an old camera file, and would stop doing so once it has a settings file, so its display can't be chosen here.");
        }

        var part = file + ".part";
        File.WriteAllText(part, after);
        File.Move(part, file, overwrite: true);
    }

    /// <summary>
    /// The script that hides the table's own display. The plugin has it run once when the game begins and its routine again now and
    /// then, because a table's own script can show the display at any time.
    /// </summary>
    public static string ScriptFor(IEnumerable<string> own)
    {
        var script = new StringBuilder("Sub ").Append(Routine).Append("()\n  Dim part\n  On Error Resume Next\n");
        foreach (var name in own)
        {
            // Visual Pinball's script engine on Linux doesn't take a dot after a name in brackets.
            script.Append(PlainName().IsMatch(name) ? $"  {name}.Visible = False\n" : $"  Set part = [{name}]\n  part.Visible = False\n");
        }

        return script.Append("End Sub\n").ToString();
    }

    /// <summary>The names of the parts that a table draws its score display with.</summary>
    public static IReadOnlyList<string> OwnOf(string tablePath)
    {
        var own = new List<string>();
        var backdrop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in VpxFile.ReadItems(tablePath))
        {
            if (NameOf(item) is not { } name || !SafeName().IsMatch(name))
            {
                continue;
            }

            if (Number(item, "BGLS"u8) is not (null or 0))
            {
                backdrop.Add(name);
            }

            if (IsDisplay(item, name))
            {
                own.Add(name);
            }
        }

        // Older machines have digits made of lights on the backdrop, which the script lists digit by digit.
        if (backdrop.Count >= FewestSegments && TableScript.InUse(tablePath) is { } script)
        {
            foreach (Match digit in DigitList().Matches(script))
            {
                var parts = digit.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Where(backdrop.Contains).ToList();
                own.AddRange(parts.Count >= FewestSegments ? parts : []);
            }
        }

        return own.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsDisplay(byte[] item, string name)
    {
        // Some tables have a menu of their own options that is drawn like a display. It has to stay.
        if (name.Contains("option", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var isDots = Number(item, "IDMD"u8) is not (null or 0);
        return BinaryPrimitives.ReadInt32LittleEndian(item) switch
        {
            // A text box with these letters in it shows the display too, which is how it was done at first.
            TextBox => isDots || (Record(item, "TEXT"u8) is { Length: > 4 } text && Encoding.Latin1.GetString(text, 4, text.Length - 4).Contains("DMD", StringComparison.OrdinalIgnoreCase)),
            Flasher => isDots || Number(item, "RDMD"u8) switch
            {
                1 => true,

                // A screen can also be a part of the playfield, so it takes the name to tell.
                2 or 3 => name.Contains("dmd", StringComparison.OrdinalIgnoreCase) || name.Contains("vrlcd", StringComparison.OrdinalIgnoreCase),
                _ => false,
            },
            _ => false,
        };
    }

    private static string? NameOf(byte[] item) =>
        Record(item, "NAME"u8) is { Length: > 4 } name ? Encoding.Unicode.GetString(name, 4, name.Length - 4) : null;

    /// <summary>The data of a part's record: a part is its kind, then a run of records, each a length, a four-letter tag and the data.</summary>
    private static byte[]? Record(byte[] item, ReadOnlySpan<byte> tag)
    {
        for (var at = 4; at + 8 <= item.Length;)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(item.AsSpan(at));
            if (length < 4 || length > item.Length - at - 4)
            {
                return null;
            }

            if (item.AsSpan(at + 4, 4).SequenceEqual(tag))
            {
                return item.AsSpan(at + 8, length - 4).ToArray();
            }

            at += 4 + length;
        }

        return null;
    }

    /// <summary>A record that is one number. It is looked for by its whole beginning, because a font before it has no length of its own.</summary>
    private static int? Number(byte[] item, ReadOnlySpan<byte> tag)
    {
        Span<byte> begins = [8, 0, 0, 0, tag[0], tag[1], tag[2], tag[3]];
        var at = item.AsSpan().IndexOf(begins);
        return at < 0 || at + 12 > item.Length ? null : BinaryPrimitives.ReadInt32LittleEndian(item.AsSpan(at + 8));
    }

    /// <summary>A name that a script can use as it is.</summary>
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainName();

    /// <summary>A name that can stand between brackets in a script.</summary>
    [GeneratedRegex(@"^[\p{L}\p{N}_ .-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeName();

    /// <summary>A line such as: Digits(3) = Array(a30, a31, a32, a33, a34, a35, a36)</summary>
    [GeneratedRegex(@"^[ \t]*\w*(?:digit|led)\w*[ \t]*\([ \t]*\d+[ \t]*\)[ \t]*=[ \t]*Array[ \t]*\(([^)'\r\n]*)\)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DigitList();
}
