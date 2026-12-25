using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Firmware;

/// <summary>One choice of a switch option: what it is called, and how its switches stand for it.</summary>
public sealed record SwitchChoice(string Label, uint Bits);

/// <summary>
/// One option of a table's switch form. Visual Pinball lists it among the table's options under
/// <see cref="OptionName"/> and keeps the number of the choice made.
/// </summary>
public sealed record SwitchOption(string Label, string OptionName, uint Mask, IReadOnlyList<SwitchChoice> Choices, bool IsCheckBox)
{
    /// <summary>The name the option has in the table's settings file.</summary>
    public string Key => new(OptionName.Trim().Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '_').ToArray());

    /// <summary>What Visual Pinball stores for the way the switches stand, or null when no choice of the option stands that way.</summary>
    public int? Stored(uint switches)
    {
        if (IsCheckBox)
        {
            return (switches & Mask) == Mask ? 1 : 0;
        }

        for (var index = 0; index < Choices.Count; index++)
        {
            if (Choices[index].Bits == (switches & Mask))
            {
                // A plain off and on pair is kept as "is it on", whichever of the two comes first.
                return Choices.Count == 2 && IsOn(0) is { } first && IsOn(1) is { } second && first != second ? (index == 0 ? first : second) ? 1 : 0 : index;
            }
        }

        return null;
    }

    private bool? IsOn(int index)
    {
        var (word, other) = (Choices[index].Label.Trim().ToLowerInvariant(), Choices[1 - index].Label.Trim().ToLowerInvariant());
        return (word, other) switch
        {
            ("on", "off") or ("show", "hide") or ("true", "false") => true,
            ("off", "on") or ("hide", "show") or ("false", "true") => false,
            _ => null,
        };
    }
}

/// <summary>
/// Reads the switch form a script defines. Older machines have no settings menu: their settings are switches on
/// the circuit board, and table authors describe them in the table's script, in words. Visual Pinball turns that
/// form into table options and sets the switches from them each time the table starts, so these are the choices
/// that last. The script is read as text; nothing in it is run.
/// </summary>
public static partial class SwitchForm
{
    [GeneratedRegex(@"\bSet\s+vpmShowDips\s*=\s*GetRef\s*\(\s*""(?<name>\w+)""\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Handler();

    [GeneratedRegex(@"\.\s*(?<what>AddForm|AddFrameExtra|AddFrame|AddChkExtra|AddChk)\b\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Call();

    /// <summary>The options of the form a script shows, in the order the form has them. Empty when it shows none.</summary>
    public static IReadOnlyList<SwitchOption> Read(string? script)
    {
        if (string.IsNullOrEmpty(script))
        {
            return [];
        }

        var lines = Statements(script);
        var handler = lines.Select(line => Handler().Match(line)).LastOrDefault(match => match.Success)?.Groups["name"].Value;
        if (handler is null)
        {
            return [];
        }

        var begins = new Regex($@"^\s*(?:(?:Public|Private)\s+)?Sub\s+{Regex.Escape(handler)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var body = lines.SkipWhile(line => !begins.IsMatch(line)).Skip(1).TakeWhile(line => !EndOfSub().IsMatch(line));
        var items = new List<(bool Extra, string Name, uint Mask, List<SwitchChoice> Choices, bool Check)>();
        foreach (var line in body)
        {
            foreach (Match call in Call().Matches(line))
            {
                var what = call.Groups["what"].Value.ToLowerInvariant();
                if (what == "addform")
                {
                    items.Clear();
                    continue;
                }

                if (Arguments(line, call.Index + call.Length) is { } arguments)
                {
                    Add(items, what, arguments);
                }
            }
        }

        // Visual Pinball names the options that are no switches first, and numbers a name that comes up again.
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var number = 0;
        var options = new List<SwitchOption>();
        foreach (var item in items.Where(item => item.Extra).Concat(items.Where(item => !item.Extra)))
        {
            var plain = item.Extra ? item.Name : "DIP - " + item.Name;
            var name = plain;
            while (!taken.Add(name))
            {
                name = $"{plain} ({++number})";
            }

            if (!item.Extra && item.Mask != 0)
            {
                options.Add(new SwitchOption(item.Name, name, item.Mask, item.Choices, item.Check));
            }
        }

        return options;
    }

    [GeneratedRegex(@"^\s*End\s+Sub\b", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfSub();

    private static void Add(List<(bool, string, uint, List<SwitchChoice>, bool)> items, string what, List<object?> arguments)
    {
        var extra = what.EndsWith("extra", StringComparison.Ordinal);
        if (arguments.LastOrDefault() is not List<object?> list || list.Count < 2)
        {
            return;
        }

        // The words and numbers come in pairs. One that is not written out cannot be read here, and the option is left out.
        var choices = new List<SwitchChoice>();
        for (var index = 0; index + 1 < list.Count; index += 2)
        {
            if (Label(list[index]) is not { } label || list[index + 1] is not uint bits)
            {
                return;
            }

            choices.Add(new SwitchChoice(label, bits));
        }

        var heading = "";
        uint mask = 0;
        if (what.StartsWith("addframe", StringComparison.Ordinal))
        {
            if (arguments.Count != 6 || arguments[3] is not string title || arguments[4] is not uint covered)
            {
                return;
            }

            (heading, mask) = (title, covered);
        }

        if (mask != 0)
        {
            if (choices.All(choice => (choice.Bits & ~mask) == 0))
            {
                items.Add((extra, heading.Length == 0 ? "Options" : heading, mask, choices, false));
            }

            return;
        }

        foreach (var choice in choices)
        {
            items.Add((extra, heading.Length == 0 ? choice.Label : heading + " - " + choice.Label, choice.Bits, [new SwitchChoice("Off", 0), new SwitchChoice("On", choice.Bits)], true));
        }
    }

    private static string? Label(object? value) => value switch
    {
        string text => text,
        uint number => number.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>The script's lines without comments, with the lines an underscore continues joined up.</summary>
    private static List<string> Statements(string script)
    {
        var lines = new List<string>();
        var open = new StringBuilder();
        foreach (var raw in script.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var quoted = false;
            for (var index = 0; index < line.Length; index++)
            {
                if (line[index] == '"')
                {
                    quoted = !quoted;
                }
                else if (line[index] == '\'' && !quoted)
                {
                    line = line[..index];
                    break;
                }
            }

            line = line.TrimEnd();
            if (line.EndsWith('_') && (line.Length == 1 || !char.IsAsciiLetterOrDigit(line[^2])))
            {
                open.Append(line, 0, line.Length - 1).Append(' ');
                continue;
            }

            lines.Add(open.Append(line).ToString());
            open.Clear();
        }

        lines.Add(open.ToString());
        return lines;
    }

    /// <summary>The arguments of a call that begins at a place in a line: text, numbers, lists of them, and null for anything else.</summary>
    private static List<object?>? Arguments(string line, int at)
    {
        var position = at;
        var arguments = List(line, ref position, closed: false);
        return arguments;
    }

    private static List<object?>? List(string line, ref int at, bool closed)
    {
        var values = new List<object?>();
        while (true)
        {
            Skip(line, ref at);
            values.Add(Value(line, ref at));
            Skip(line, ref at);
            if (at < line.Length && line[at] == ',')
            {
                at++;
                continue;
            }

            if (closed)
            {
                if (at >= line.Length || line[at] != ')')
                {
                    return null;
                }

                at++;
            }

            return values;
        }
    }

    private static object? Value(string line, ref int at)
    {
        if (at < line.Length && line[at] == '"')
        {
            var text = new StringBuilder();
            for (at++; at < line.Length; at++)
            {
                if (line[at] != '"')
                {
                    text.Append(line[at]);
                }
                else if (at + 1 < line.Length && line[at + 1] == '"')
                {
                    text.Append(line[at++]);
                }
                else
                {
                    at++;
                    break;
                }
            }

            return Ends(line, at) ? text.ToString() : Unknown(line, ref at);
        }

        var list = ListStart().Match(line, at);
        if (list.Success && list.Index == at)
        {
            at += list.Length;
            return List(line, ref at, closed: true);
        }

        var number = Literal().Match(line, at);
        if (number.Success && number.Index == at && Ends(line, at + number.Length))
        {
            at += number.Length;
            return Parse(number.Value);
        }

        return Unknown(line, ref at);
    }

    [GeneratedRegex(@"\GArray\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex ListStart();

    [GeneratedRegex(@"\G(?:&H[0-9A-F]{1,8}&?|\d{1,10})", RegexOptions.IgnoreCase)]
    private static partial Regex Literal();

    /// <summary>
    /// A number as a script counts it. The language reads a hexadecimal number from 8000 to FFFF as a negative
    /// one, which sets all the higher switches too, unless an ampersand follows it.
    /// </summary>
    private static object? Parse(string text)
    {
        if (!text.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var plain) ? plain : null;
        }

        var value = uint.Parse(text.AsSpan(2).TrimEnd('&'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return value is >= 0x8000 and <= 0xFFFF && !text.EndsWith('&') ? value | 0xFFFF0000 : value;
    }

    private static bool Ends(string line, int at)
    {
        Skip(line, ref at);
        return at >= line.Length || line[at] is ',' or ')' or ':';
    }

    /// <summary>Passes over an argument that is worked out rather than written down.</summary>
    private static object? Unknown(string line, ref int at)
    {
        var depth = 0;
        for (var quoted = false; at < line.Length; at++)
        {
            var letter = line[at];
            if (letter == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && letter == '(')
            {
                depth++;
            }
            else if (!quoted && letter == ')' && depth-- == 0)
            {
                break;
            }
            else if (!quoted && depth == 0 && letter is ',' or ':')
            {
                break;
            }
        }

        return null;
    }

    private static void Skip(string line, ref int at)
    {
        while (at < line.Length && char.IsWhiteSpace(line[at]))
        {
            at++;
        }
    }
}
