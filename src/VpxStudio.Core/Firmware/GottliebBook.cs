using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// What a Gottlieb System 3 machine keeps count of. Its bookkeeping list has the machine's own feats after the usual
/// ones (coins, plays, scores), and both the names and where each count is kept are in the ROM. The program has a
/// routine that looks a count's place up in a table and writes to it in each of the three copies the machine keeps:
/// that gives the table, where the counts begin and how many there are. The names are with the display's other words
/// on a machine with a dot display, and one after another in the program on a machine with letters. Nothing is run,
/// the ROM is only read, and nothing from it is kept.
/// </summary>
internal static class GottliebBook
{
    /// <summary>A name every one of these lists has, which tells its group of words from the others.</summary>
    private const string Usual = "TOTAL PLAYS";

    /// <summary>How the list in German begins on a machine with letters.</summary>
    private const string German = "MUENZEINWURF";

    /// <summary>Each count is three bytes, two decimal digits in each.</summary>
    private const int Size = 3;
    private const int LongestName = 24, FewestNames = 12, FarthestStart = 256, MostHidden = 4;

    /// <summary>The counts of a machine: where the table of their places is, where they begin, and how long they are with the byte that checks them.</summary>
    private sealed record Block(int TableAt, int Start, int Length)
    {
        public int Count => (Length - 1) / Size;
    }

    public static bool CanRead(string platform) => platform.StartsWith("gottlieb-system3", StringComparison.Ordinal);

    /// <summary>The machine's counts by name. Empty when the ROM is of another kind, or anything about it is not as expected.</summary>
    public static IReadOnlyList<MappedValue> ReadCounters(string archive, MemoryMap map)
    {
        var files = GottliebMenu.Files(archive);
        var own = files.Where(file => file.Data.Length == GottliebMenu.RomSize && !file.Name.Contains('/') && !file.Name.Contains('\\')).ToList();
        if (own.Count != 1 || BlockOf(own[0].Data) is not { } block || block.Start + block.Length > map.FileLength || Table(own[0].Data, block) is not { } table)
        {
            return [];
        }

        // The list is numbered from 1 without a gap, and its first number is worked out and kept nowhere: the table
        // begins with the second. A machine may keep room for more counts than its list has, never for fewer.
        var shown = files.Select(file => GottliebMenu.Words.Find(file.Data)?.GroupWith(Usual)).FirstOrDefault(group => group is not null);
        var names = shown is not null
            ? shown.Where((name, index) => name.Number == index + 1).Select(name => name.Text).ToList()
            : LetterNames(own[0].Data, block.Count + 1);
        if (names.Count < FewestNames || names.Count > block.Count + 1 || (shown is not null && shown.Count != names.Count))
        {
            return [];
        }

        var counters = new List<MappedValue>();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 1; index < names.Count; index++)
        {
            // What shares its place with another is a time put together from several counts, or not kept at all.
            var place = table[index - 1];
            var shared = table.AsSpan(0, names.Count - 1).Count(place) > 1;
            if (shared || names[index].Length == 0 || names[index].Contains("NOT USED", StringComparison.Ordinal) || !taken.Add(names[index]))
            {
                continue;
            }

            var at = (uint)(block.Start + place);
            counters.Add(new MappedValue("Audits", names[index], ValueCoding.Decimal, [at, at + 1, at + 2]));
        }

        return counters;
    }

    /// <summary>
    /// The program's routine for clearing a count: it takes the count's place from the table and stores to that place in
    /// the first copy, the second and the third. The second copy lies two lengths less one byte after the first.
    /// </summary>
    private static Block? BlockOf(byte[] rom)
    {
        ReadOnlySpan<byte> then = [0xAA, 0xA9, 0x00, 0x20];
        for (var at = 0; at + 9 <= rom.Length; at++)
        {
            if (rom[at] != 0xBD || !rom.AsSpan(at + 3, then.Length).SequenceEqual(then))
            {
                continue;
            }

            var routine = rom[at + 7] | (rom[at + 8] << 8);
            if (routine + 10 > rom.Length || rom[routine] != 0x9D || rom[routine + 3] != 0x9D || rom[routine + 6] != 0x9D || rom[routine + 9] != 0x60)
            {
                continue;
            }

            var (first, second) = (rom[routine + 1] | (rom[routine + 2] << 8), rom[routine + 4] | (rom[routine + 5] << 8));
            var length = (second - first + 1) / 2;
            if (second > first && (second - first) % 2 == 1 && length > Size && (length - 1) % Size == 0)
            {
                return new Block(rom[at + 1] | (rom[at + 2] << 8), first, length);
            }
        }

        return null;
    }

    /// <summary>
    /// The table: one byte for each count that there is room for. An entry that points back before the one in front of
    /// it belongs to something the list does not show, and is left out so that the rest lines up with the names.
    /// Null when it does not look like a table, or points past the counts.
    /// </summary>
    private static byte[]? Table(byte[] rom, Block block)
    {
        var table = new List<byte>();
        for (var at = block.TableAt; table.Count < block.Count && at < rom.Length && at < block.TableAt + block.Count + MostHidden; at++)
        {
            if (table.Count == 0 || rom[at] >= table[^1])
            {
                table.Add(rom[at]);
            }
        }

        // Nearly every place is the one after the place before. The few that are not belong to what takes two places.
        var steps = table.Zip(table.Skip(1), (one, next) => next - one).Count(step => step == Size);
        return table.Count == block.Count && table[0] == 0 && table.All(place => place % Size == 0 && place + Size < block.Length) && steps >= table.Count - 5 ? [.. table] : null;
    }

    /// <summary>
    /// The names of a machine with letters: one after another in the program, each ended by FF, the English ones first.
    /// The list is found by a name every one of them has, and begins with the first of the names before it that is about a coin chute.
    /// </summary>
    private static List<string> LetterNames(byte[] rom, int most)
    {
        // The list begins with the coins of the first chute, a few names before the plays. Whatever stands in front of
        // that name is not text, but can look like letters: the name is what is plain at its end.
        var at = rom.AsSpan().IndexOf(Encoding.Latin1.GetBytes("TOTAL PLAYS PAID\u00FF"));
        var start = -1;
        for (var next = at; next > 0 && at - next < FarthestStart && rom[next - 1] == 0xFF; )
        {
            var (end, begin) = (next - 1, next - 1);
            while (begin > 0 && end - begin <= LongestName && IsLetter(rom[begin - 1]))
            {
                begin--;
            }

            if (begin > 0 && rom[begin - 1] != 0xFF)
            {
                begin = end;
                while (begin > 0 && rom[begin - 1] is >= 0x20 and < 0x7F)
                {
                    begin--;
                }
            }

            if (begin == end)
            {
                break;
            }

            next = begin;
            start = Text(rom.AsSpan(begin, end - begin)).Contains("CHUTE", StringComparison.Ordinal) ? begin : start;
        }

        if (start < 0)
        {
            return [];
        }

        // The same list in German follows the English one, and begins with the coins as well.
        var names = new List<string>();
        for (var from = start; names.Count < most; )
        {
            var end = Array.IndexOf(rom, (byte)0xFF, from);
            if (end <= from || end - from > LongestName + 1 || rom.AsSpan(from, end - from).ToArray().Any(letter => !IsLetter(letter))
                || Text(rom.AsSpan(from, end - from)) is var name && name.StartsWith(German, StringComparison.Ordinal))
            {
                break;
            }

            names.Add(name);
            from = end + 1;
        }

        return names;

        // A letter, a letter with its period lit, or the mark that puts two signs into one place.
        static bool IsLetter(byte letter) => letter is >= 0x20 and < 0x7F or >= 0xA0 and < 0xFF or 0x02;
    }

    private static string Text(ReadOnlySpan<byte> letters)
    {
        var text = new StringBuilder();
        foreach (var letter in letters)
        {
            if (letter >= 0xA0)
            {
                text.Append((char)(letter & 0x7F)).Append('.');
            }
            else if (letter >= 0x20)
            {
                text.Append((char)letter);
            }
        }

        // A percent sign is made of a slash and a period.
        return string.Join(' ', text.ToString().Replace("/.", "% ", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
