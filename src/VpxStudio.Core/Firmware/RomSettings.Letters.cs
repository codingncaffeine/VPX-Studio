using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// The older machines of the family, whose displays show letters only. They have no display ROM: the program ROM
/// keeps its words in cells of eight letters, and each row of the settings table names its setting with two of them.
/// </summary>
public static partial class RomSettings
{
    private const int CellLength = 8, LetterRowLength = 10, FewestLetterRows = 20, LetterLists = 15;

    /// <summary>One row: the number of a word list, then kind, place, lowest and highest value, then the name.</summary>
    private sealed record LetterRow(int List, int Kind, int Address, int Low, int High, string Name);

    /// <summary>Names these machines put another way around than the later ones, by what the later ones call them.</summary>
    private static readonly Dictionary<string, string> LaterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BALLS GAME"] = "BALLS PER GAME",
        ["EXTRA BALLS"] = "LIMIT EX BALLS",
        ["BUY IN FEATURE"] = "BUYIN ALLOWED",
        ["HIGH SCORE FEATURE"] = "HISCORES ALLOWED",
        ["CREDITS HISCORE 1"] = "HISCORE 1 AWARDS",
        ["CREDITS HISCORE 2"] = "HISCORE 2 AWARDS",
        ["CREDITS HISCORE 3"] = "HISCORE 3 AWARDS",
        ["CREDITS HISCORE 4"] = "HISCORE 4 AWARDS",
        ["RESET EVERY"] = "RESET H.S.T.D. EVERY",
        ["REPLAY MANUAL"] = "REPLAY/MANUAL",
        ["LEVELS REPLAY"] = "REPLAY LEVELS",
        ["LIMIT EX. BALL"] = "LIMIT EX BALLS",
        ["BALLS / GAME"] = "BALLS PER GAME",
        ["WARNING TILT"] = "TILT WARNINGS",
        ["BUY IN ALLOWED"] = "BUYIN ALLOWED",
        ["SCORES HIGHEST"] = "HISCORES ALLOWED",
        ["H.S.T.D. EVERY"] = "RESET H.S.T.D. EVERY",
        ["MESSAGE CUSTOM"] = "CUSTOM MESSAGE",
        ["CUSTOM TEXT"] = "CUSTOM MESSAGE",
        ["ADJUST LEVEL BY"] = "LEVEL ADJUST BY",
        ["W RECORD AWARDS"] = "WORLD RECORD AWARDS",
        ["BACK UP W RECORD"] = "BACKUP WORLD RECORD",
    };

    /// <summary>What the later machines of the family call a setting of an older one.</summary>
    public static string LaterName(string label) => LaterNames.GetValueOrDefault(label.Trim(), label);

    /// <summary>
    /// Entries in the oldest machines' menus that do something once instead of setting something: they put a set of
    /// rules in place, or clear a part of the machine's books. Changed from outside the menu they would do nothing.
    /// </summary>
    public static bool IsAction(string label) => Action().IsMatch(label.Trim());

    [GeneratedRegex("( RULES| RESET| RESTORE)$|^(EXPAND .*|COINS|AVG BALL TIME)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Action();

    private static List<MappedSetting> ReadLetters(List<byte[]> files, MemoryMap map, byte[] memory, int first, int length)
    {
        foreach (var high in files.Where(file => file.Length == 0x8000))
        {
            foreach (var low in files.Where(file => file.Length is 0x4000 or 0x8000 && !ReferenceEquals(file, high)))
            {
                // The two chips as the processor sees them.
                var rom = new byte[0x10000];
                low.CopyTo(rom, 0x8000 - low.Length);
                high.CopyTo(rom, 0x8000);
                if (LetterRows(rom, first, first + Math.Max(length, 0x90)) is not { } rows || !IsWhole(rows) || LetterListsAt(rom) is not { } lists)
                {
                    continue;
                }

                var factory = Factory(rom, memory.AsSpan(first, length));
                var settings = new List<MappedSetting>();
                foreach (var row in rows.Where(row => row.Address < map.Regions[0].Size && !NoSetting().IsMatch(row.Name)))
                {
                    if (Describe(row, rows, rom, lists) is { } setting)
                    {
                        var at = row.Address - first;
                        settings.Add(setting with { Default = factory is not null && at + setting.Length <= factory.Length ? Decimal(factory.AsSpan(at, setting.Length)) : null });
                    }
                }

                return settings;
            }
        }

        return [];
    }

    /// <summary>The longest stretch of rows, of which only those among the machine's settings are returned.</summary>
    /// <param name="withNumbers">True to take names with a number in them, which only counts have.</param>
    private static List<LetterRow>? LetterRows(byte[] rom, int from, int to, bool withNumbers = false)
    {
        List<LetterRow>? best = null;
        for (var start = 0; start < rom.Length; start++)
        {
            if (start >= LetterRowLength && RowAt(start - LetterRowLength) is not null)
            {
                // Inside a stretch that was looked at from its beginning.
                continue;
            }

            var found = new List<LetterRow>();
            for (var at = start; RowAt(at) is { } row; at += LetterRowLength)
            {
                if (row.Address >= from && row.Address < to)
                {
                    found.Add(row);
                }
            }

            if (found.Count >= FewestLetterRows && found.Count > (best?.Count ?? 0))
            {
                best = found;
            }
        }

        return best;

        LetterRow? RowAt(int at)
        {
            if (at + LetterRowLength > rom.Length || rom[at] > LetterLists || !IsDecimal(rom[at + 4]) || !IsDecimal(rom[at + 5]))
            {
                return null;
            }

            var row = rom.AsSpan(at, LetterRowLength);
            var address = BinaryPrimitives.ReadUInt16BigEndian(row[2..]);
            return address is >= 0x0100 and < 0x2000 && NameOf(rom, BinaryPrimitives.ReadUInt16BigEndian(row[6..]), BinaryPrimitives.ReadUInt16BigEndian(row[8..]), withNumbers) is { } name
                ? new LetterRow(row[0], row[1], address, Digits(row[4]), Digits(row[5]), name)
                : null;
        }
    }

    /// <summary>True when the settings every one of these machines has are there, with the limits they always have.</summary>
    private static bool IsWhole(List<LetterRow> rows) =>
        rows.Any(row => row is { Name: "BALLS PER GAME", Kind: 0x0C, List: 0, Low: >= 1, High: >= 5 and <= 10 })
        && rows.Any(row => row is { Name: "TILT WARNINGS", Kind: 0x0C, List: 0, Low: 0, High: 3 })
        && rows.Any(row => row is { Name: "CREDITS LIMIT", Kind: 0x0C, List: 0, Low: 4, High: 50 });

    /// <summary>
    /// Where the word lists are listed. The first is OFF, ON, CHANGE and the fifth NO, YES, in every one of these ROMs.
    /// </summary>
    private static int? LetterListsAt(byte[] rom)
    {
        for (var at = 0; at + (2 * LetterLists) < rom.Length; at++)
        {
            if (WordAt(rom, at, 1, 0) == "OFF" && WordAt(rom, at, 1, 1) == "ON" && WordAt(rom, at, 1, 2) == "CHANGE" && WordAt(rom, at, 5, 0) == "NO" && WordAt(rom, at, 5, 1) == "YES")
            {
                return at;
            }
        }

        return null;
    }

    private static string? WordAt(byte[] rom, int lists, int list, int index)
    {
        var word = BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan(lists + (2 * (list - 1)))) + (2 * index);
        return word + 2 <= rom.Length && Cell(rom, BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan(word))) is { } text && text.Trim() is { Length: > 0 } trimmed ? trimmed : null;
    }

    private static string? NameOf(byte[] rom, int left, int right, bool withNumbers)
    {
        if (Cell(rom, left, withNumbers) is not { } one || Cell(rom, right, withNumbers) is not { } two)
        {
            return null;
        }

        // Two cells in a row are one text, which can be cut in the middle of a word.
        var name = string.Join(' ', (right == left + CellLength ? one + two : $"{one} {two}").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 && !withNumbers ? null : LaterNames.GetValueOrDefault(name, name);
    }

    /// <summary>Eight letters. A letter with its period lit is a character of its own; one bracket stands in for a D.</summary>
    private static string? Cell(byte[] rom, int at, bool withNumbers = false)
    {
        if (at < 0x4000 || at + CellLength > rom.Length)
        {
            return null;
        }

        if (withNumbers && !rom.AsSpan(at, CellLength).ContainsAnyExcept((byte)0))
        {
            return new string(' ', CellLength);
        }

        var text = new StringBuilder(CellLength);
        foreach (var letter in rom.AsSpan(at, CellLength))
        {
            switch (letter)
            {
                case (byte)')':
                    text.Append('D');
                    break;
                case <= 0x09 when withNumbers:
                    text.Append((char)('0' + letter));
                    break;
                case >= 0x10 and <= 0x19 when withNumbers:
                    // A digit with the comma after it lit.
                    text.Append((char)('0' + letter - 0x10)).Append(',');
                    break;
                case >= 0x20 and < 0x7B:
                    text.Append((char)letter);
                    break;
                case >= 0x81 and <= 0x9A:
                    text.Append((char)(letter - 0x40)).Append('.');
                    break;
                default:
                    return null;
            }
        }

        return text.ToString();
    }

    private static MappedSetting? Describe(LetterRow row, List<LetterRow> rows, byte[] rom, int lists)
    {
        MappedSetting Make(int length, long low, long high, long step, IReadOnlyDictionary<long, string>? words = null, string suffix = "") => new(
            "", row.Name, ValueKind.Number, (uint)row.Address, length, Decimal: true, BigEndian: true, low, high, step, null, 1, 0, "", suffix, TimeUnit.None, [], words ?? new Dictionary<long, string>()) { IsProven = true };

        switch (row.Kind)
        {
            case 0x0D when row.High > row.Low:
                // A number of games, counted in hundreds.
                return Make(2, row.Low * 100, row.High * 100, 100, row.Low == 0 ? new Dictionary<long, string> { [0] = "Never" } : null);
            case 0x17 when row.High > row.Low:
                // A score takes four bytes here.
                return rows.Any(other => other.Address > row.Address && other.Address < row.Address + 4) ? null : Make(4, row.Low * 100_000, row.High * 100_000, 100_000);
            case 0x0C when row.High > row.Low:
                break;
            default:
                return null;
        }

        if (row.List != 0)
        {
            var words = new Dictionary<long, string>();
            for (var value = row.Low; value <= row.High; value++)
            {
                if (WordAt(rom, lists, row.List, value) is not { } word)
                {
                    return null;
                }

                words[value] = word;
            }

            return Make(1, row.Low, row.High, 1, words);
        }

        return FixedOrShare().IsMatch(row.Name) ? Make(1, row.Low, row.High, 1, new Dictionary<long, string> { [0] = "Fixed scores" }, "%")
            : row is { Name: "MATCH PERCENT", High: 11 } ? Make(1, row.Low, row.High, 1, new Dictionary<long, string> { [11] = "OFF" }, "%")
            : Make(1, row.Low, row.High, 1, suffix: row.Name.Contains("PERCENT", StringComparison.Ordinal) ? "%" : "");
    }
}
