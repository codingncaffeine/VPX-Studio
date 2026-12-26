using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// Reads a machine's settings out of its own ROM, for a family of machines whose maps say how the memory is
/// checked but not what is in it. The program ROM has a table with each setting's place, lowest and highest
/// value; the display ROM has the settings' names in the same order, and the words for their choices. The two
/// are lined up by settings every one of these machines has, and nothing is offered unless those agree.
/// The ROM is only read, and nothing from it is kept.
/// </summary>
public static partial class RomSettings
{
    private const int Page = 0x4000;
    private const int LongestTable = 160;
    private const long MostBytes = 16 * 1024 * 1024;

    /// <summary>The families this can read, by their maps' names for them.</summary>
    public static bool CanRead(string platform) => platform is "dataeast" or "whitestar";

    /// <summary>One row of the table. The longer rows also say which word list the setting uses.</summary>
    private sealed record Row(int Address, int Kind, int Low, int High, int? List);

    /// <summary>The numbers of the word lists that mean the same in every ROM with the longer rows. Zero is a plain number.</summary>
    private const int OffOn = 1, Grades = 2, NoYes = 5;

    /// <summary>The ways these machines' display boards keep the place of a name.</summary>
    private enum Pointers
    {
        /// <summary>Three bytes: a place within a page, then the page.</summary>
        Paged,

        /// <summary>Four bytes: a place within the page the names are in, low byte first, then a routine.</summary>
        Near,

        /// <summary>Four bytes: the place in the whole ROM.</summary>
        Wide,
    }

    /// <summary>A list of names found in a display ROM, by where its entry for the tilt warnings is.</summary>
    private sealed record Names(byte[] Rom, int Anchor, int Text, Pointers Kind)
    {
        public int Size => Kind == Pointers.Paged ? 3 : 4;
    }

    /// <summary>The settings a ROM archive describes. Empty when it is of another kind or cannot be made sense of.</summary>
    /// <param name="archive">The ROM's archive.</param>
    /// <param name="map">The machine's map, which says where its settings are and how they are checked.</param>
    /// <param name="memory">The machine's memory as saved, to recognize the factory settings by.</param>
    public static IReadOnlyList<MappedSetting> Read(string archive, MemoryMap map, byte[] memory)
    {
        if (!CanRead(map.Platform) || map.Sums is not [{ StoredBytes: 1 } block, ..] || map.Regions is not [{ Address: 0 }] || memory.Length != map.FileLength)
        {
            return [];
        }

        return WithNeighbors(archive, files => Read(files, map, block, memory), setting => (setting.Label, setting.Start));
    }

    /// <summary>
    /// Reads an archive, together with a neighbor when that is what it takes: a later version of a ROM can come with
    /// only the files that are new in it, and the emulator takes the others from an earlier version in the same folder.
    /// Empty when two neighbors give different answers.
    /// </summary>
    private static IReadOnlyList<T> WithNeighbors<T>(string archive, Func<List<byte[]>, IReadOnlyList<T>> read, Func<T, (string, uint)> key)
    {
        var own = Files(archive);
        if (read(own) is { Count: > 0 } alone)
        {
            return alone;
        }

        IReadOnlyList<T> only = [];
        foreach (var neighbor in Neighbors(archive))
        {
            List<byte[]> others;
            try
            {
                others = Files(neighbor);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                continue;
            }

            // A file of the same size is the earlier version of one that is new.
            var found = read([.. own, .. others.Where(file => !own.Exists(one => one.Length == file.Length))]);
            if (found.Count > 0 && only.Count > 0 && !found.Select(key).SequenceEqual(only.Select(key)))
            {
                return [];
            }

            only = found.Count > 0 ? found : only;
        }

        return only;
    }

    /// <summary>The other versions of a machine's ROM in the same folder. Their names are alike up to the underscore.</summary>
    private static IEnumerable<string> Neighbors(string archive)
    {
        var name = Path.GetFileNameWithoutExtension(archive);
        var machine = name[..(name.IndexOf('_', StringComparison.Ordinal) + 1)];
        return machine.Length < 2 ? [] : Directory.EnumerateFiles(Path.GetDirectoryName(archive)!)
            .Where(path => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).StartsWith(machine, StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<MappedSetting> Read(List<byte[]> files, MemoryMap map, MemorySum block, byte[] memory)
    {
        var first = (int)block.Start;
        if (FindTable(files, first, first + Math.Max(block.Length, 0x90)) is not { } table || (FindNames(files) ?? FindNames(Joined(files))) is not { } names)
        {
            return ReadLetters(files, map, memory, first, block.Length);
        }

        var lists = Lists(names);
        var factory = Factory(table.Rom, memory.AsSpan(first, block.Length));
        var settings = new List<MappedSetting>();
        foreach (var (name, row) in LineUp(table.Rows, names))
        {
            if (row.Address >= first && row.Address < map.Regions[0].Size && !NoSetting().IsMatch(name) && Describe(name, row, table.Rows, lists) is { } setting)
            {
                var at = row.Address - first;
                long? standard = factory is not null && at + setting.Length <= factory.Length ? Decimal(factory.AsSpan(at, setting.Length)) : null;
                settings.Add(setting with { Default = standard });
            }
        }

        return settings;
    }

    /// <summary>The files in the archive that can be program or display ROMs.</summary>
    private static List<byte[]> Files(string archive)
    {
        var files = new List<byte[]>();
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        foreach (var entry in zip.Entries.Where(entry => entry.Length is >= 0x4000 and <= 0x100000))
        {
            // An archive can claim any size: what is read is limited, whatever it says.
            total += entry.Length;
            if (total > MostBytes)
            {
                break;
            }

            var data = new byte[entry.Length];
            using var stream = entry.Open();
            if (stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) == data.Length)
            {
                files.Add(data);
            }
        }

        return files;
    }

    /// <summary>The display ROMs that are split over two chips, every other byte in each, put back together.</summary>
    private static IEnumerable<byte[]> Joined(List<byte[]> files)
    {
        foreach (var even in files.Where(file => file.Length == 0x80000))
        {
            foreach (var odd in files.Where(file => file.Length == 0x80000 && !ReferenceEquals(file, even)))
            {
                // The names are near the beginning, so that much is enough.
                var whole = new byte[0x20000];
                for (var at = 0; at < whole.Length; at += 2)
                {
                    (whole[at], whole[at + 1]) = (even[at / 2], odd[at / 2]);
                }

                yield return whole;
            }
        }
    }

    /// <summary>
    /// The settings table: rows of five bytes (kind, place, lowest, highest), or six with the number of a word
    /// list in front. It is the longest run of rows whose places all lie among the machine's settings, and the
    /// rows around it that are written the same way.
    /// </summary>
    private static (byte[] Rom, List<Row> Rows)? FindTable(List<byte[]> files, int from, int to)
    {
        (byte[] Rom, int At, int Size, int Count)? best = null;
        foreach (var rom in files.Where(file => file.Length <= 0x20000))
        {
            foreach (var size in new[] { 5, 6 })
            {
                var place = size - 4;
                for (var at = 0; at + size <= rom.Length; at++)
                {
                    var count = 0;
                    for (var row = at; row + size <= rom.Length && BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan(row + place)) is var address && address >= from && address < to
                        && IsKind(rom[row + place - 1]); row += size)
                    {
                        count++;
                    }

                    if (count >= 12 && count > (best?.Count ?? 0))
                    {
                        best = (rom, at, size, count);
                    }

                    if (count > 0)
                    {
                        // The rest of this run, begun anywhere inside it, is shorter.
                        at += (count - 1) * size;
                    }
                }
            }
        }

        if (best is not { } found)
        {
            return null;
        }

        Row? RowAt(int at)
        {
            var kind = at + found.Size - 5;
            return at < 0 || at + found.Size > found.Rom.Length || !IsKind(found.Rom[kind]) || BinaryPrimitives.ReadUInt16BigEndian(found.Rom.AsSpan(kind + 1)) is not (>= 0x0100 and < 0x2000) and var address
                || !IsDecimal(found.Rom[kind + 3]) || !IsDecimal(found.Rom[kind + 4]) ? null
                : new Row(BinaryPrimitives.ReadUInt16BigEndian(found.Rom.AsSpan(kind + 1)), found.Rom[kind], Digits(found.Rom[kind + 3]), Digits(found.Rom[kind + 4]), found.Size == 6 ? found.Rom[at] : null);
        }

        var begin = found.At;
        while (found.At - begin < LongestTable * found.Size && RowAt(begin - found.Size) is not null)
        {
            begin -= found.Size;
        }

        var rows = new List<Row>();
        while (rows.Count < LongestTable && RowAt(begin + (rows.Count * found.Size)) is { } row)
        {
            rows.Add(row);
        }

        return (found.Rom, rows);
    }

    private static bool IsKind(byte kind) => (kind & 0x0F) is 0x07 or 0x0C or 0x0D or 0x0F && kind < 0xA0;

    /// <summary>Finds the list of names by one every machine has, whose neighbors in the list are names as well.</summary>
    private static Names? FindNames(IEnumerable<byte[]> files) => FindList(files, "TILT WARNINGS\0"u8, names =>
        Enumerable.Range(-6, 18).All(index => NameAt(names, index) is not null) && NameAt(names, 0) == "TILT WARNINGS" && NameAt(names, -1) == "BALLS PER GAME");

    /// <summary>Finds a list by the text of one name in it and by what stands around that name.</summary>
    private static Names? FindList(IEnumerable<byte[]> files, ReadOnlySpan<byte> text, Func<Names, bool> isIt)
    {
        foreach (var rom in files)
        {
            for (var at = rom.AsSpan().IndexOf(text); at >= 0;)
            {
                foreach (var kind in Enum.GetValues<Pointers>())
                {
                    foreach (var window in new[] { 0x4000, 0x8000 })
                    {
                        var value = (ushort)((at & (Page - 1)) | window);
                        byte[] pointer = kind switch
                        {
                            Pointers.Paged => [(byte)(value >> 8), (byte)value],
                            Pointers.Near => [(byte)value, (byte)(value >> 8)],
                            _ => [(byte)(at >> 24), (byte)(at >> 16), (byte)(at >> 8), (byte)at],
                        };

                        for (var entry = rom.AsSpan().IndexOf(pointer); entry >= 0;)
                        {
                            var names = new Names(rom, entry, at, kind);
                            if (isIt(names))
                            {
                                return names;
                            }

                            var next = rom.AsSpan(entry + 1).IndexOf(pointer);
                            entry = next < 0 ? -1 : entry + 1 + next;
                        }
                    }
                }

                var further = rom.AsSpan(at + 1).IndexOf(text);
                at = further < 0 ? -1 : at + 1 + further;
            }
        }

        return null;
    }

    /// <summary>The name a number of places before or after the tilt warnings.</summary>
    private static string? NameAt(Names names, int index)
    {
        var at = names.Anchor + (index * names.Size);
        if (at < 0 || at + names.Size > names.Rom.Length)
        {
            return null;
        }

        var entry = names.Rom.AsSpan(at);
        return TextAt(names.Rom, names.Kind switch
        {
            Pointers.Paged => (entry[2] * Page) + (BinaryPrimitives.ReadUInt16BigEndian(entry) & (Page - 1)),
            Pointers.Near => (names.Text & ~(Page - 1)) + (BinaryPrimitives.ReadUInt16LittleEndian(entry) & (Page - 1)),
            _ => BinaryPrimitives.ReadInt32BigEndian(entry),
        }, mustFollowText: true);
    }

    private static string? TextAt(byte[] rom, int at, bool mustFollowText = false)
    {
        if (at <= 0 || at >= rom.Length || (mustFollowText && rom[at - 1] >= 32))
        {
            return null;
        }

        var length = rom.AsSpan(at, Math.Min(48, rom.Length - at)).IndexOf((byte)0);
        return length > 0 && !rom.AsSpan(at, length).ContainsAnyExceptInRange((byte)32, (byte)126) ? Encoding.ASCII.GetString(rom, at, length) : null;
    }

    /// <summary>
    /// Puts each name with its row. Balls per game and tilt warnings sit side by side in both lists, and the
    /// credit limit further on has to fall in place too; if it doesn't, the ROM is not laid out as expected.
    /// </summary>
    private static List<(string Name, Row Row)> LineUp(List<Row> rows, Names names)
    {
        for (var tilt = 1; tilt < rows.Count; tilt++)
        {
            if (rows[tilt] is not { Low: 0, High: 3 or 5 } || rows[tilt - 1] is not { Low: >= 1, High: >= 5 and <= 10 } balls || balls.Address + 1 != rows[tilt].Address)
            {
                continue;
            }

            var limit = Enumerable.Range(1, 4).FirstOrDefault(index => NameAt(names, index) is "CREDIT LIMIT" or "CREDITS LIMIT");
            if (limit == 0 || tilt + limit >= rows.Count || rows[tilt + limit] is not { Low: 4, High: 50 })
            {
                continue;
            }

            var lined = new List<(string, Row)>();
            var (skipped, sure) = (0, 0);
            for (var index = -tilt; tilt + index - skipped <= rows.Count && index < LongestTable; index++)
            {
                if (NameAt(names, index) is not { } name)
                {
                    if (index < 0)
                    {
                        // Names further up belong to something else.
                        lined.Clear();
                        continue;
                    }

                    break;
                }

                if (Undefined().IsMatch(name))
                {
                    if (index > 0)
                    {
                        // A place left empty in the list of names has no row. Past the first of them the two lists
                        // are trusted again once the printer comes up in both.
                        sure = skipped == 0 ? lined.Count : sure;
                        skipped++;
                    }

                    continue;
                }

                var next = tilt + index - skipped;
                if (skipped > 0 && name == "PRINTER INTERFACE")
                {
                    // Its row leads to a routine, not to a setting, which is where reading the rows ended.
                    sure = next == rows.Count || rows[next].Kind == 0x9F ? lined.Count : sure;
                    break;
                }

                if (next < rows.Count)
                {
                    lined.Add((name, rows[next]));
                }
            }

            return skipped == 0 ? lined : lined.Take(sure).ToList();
        }

        return [];
    }

    [GeneratedRegex(@"^(UNDEFINED|ADJ\. NOT|NOT DEFINED|REQUEST INSTALLED|FACTORY RESTORE)")]
    private static partial Regex Undefined();

    /// <summary>
    /// Entries that are no settings: things the machine does when they are set to yes, counters, and places
    /// that are not used. Resetting the machine's books from here would lose them without a word.
    /// </summary>
    [GeneratedRegex(@"RESET$|^RESET (COIN|GAME|HIGH|GRAND|AUD)|RESTORE|EXPAND|CLEANED|UNUSED|NOT USED|PROPRIETARY|INTERFACE|METER CLICKS|SOFTWARE METER|COPIES|CUSTOM PRICING|PROMOTION|INSTALL COUNTRY|PROTOTYPE|TOTAL EARNINGS|REQUEST|^EXTRA ADJUSTMENT$|^FLIPPER ADJ")]
    private static partial Regex NoSetting();

    private static MappedSetting? Describe(string name, Row row, List<Row> rows, List<List<string>> lists)
    {
        MappedSetting Make(int length, long low, long high, long step, IReadOnlyDictionary<long, string>? words = null, string suffix = "", TimeUnit time = TimeUnit.None) => new(
            "", name, ValueKind.Number, (uint)row.Address, length, Decimal: true, BigEndian: true, low, high, step, null, 1, 0, "", suffix, time, [], words ?? new Dictionary<long, string>()) { IsProven = true };

        switch (row.Kind & 0x0F)
        {
            case 0x0D when row.Kind < 0x10 && row.High > row.Low:
                // A number of games, counted in hundreds.
                return Make(2, row.Low * 100, row.High * 100, 100, row.Low == 0 ? new Dictionary<long, string> { [0] = "Never" } : null);
            case 0x0F when row.Kind is 0x1F or 0x2F:
                // A score takes five bytes. Where the scores of one kind lie closer together than that, the machine
                // keeps their highest digits somewhere else, and none of them can be read here.
                return rows.Any(one => one.Kind == row.Kind && rows.Any(other => other.Address > one.Address && other.Address < one.Address + 5)) ? null : Make(5, 100_000, 9_999_900_000, 100_000);
            case 0x0C when row.High > row.Low:
                break;
            default:
                return null;
        }

        var percent = name.Contains("PERCENT", StringComparison.Ordinal) ? "%" : "";
        if (FixedOrShare().IsMatch(name))
        {
            return Make(1, row.Low, row.High, 1, new Dictionary<long, string> { [0] = "Fixed scores" }, "%");
        }

        if (name.StartsWith("MATCH PERCENT", StringComparison.Ordinal) && row.High == 11)
        {
            return Make(1, row.Low, row.High, 1, new Dictionary<long, string> { [11] = "OFF" }, "%");
        }

        if (row.Kind == 0x4C || name is "FREEZE TIME")
        {
            // Off, or a number of seconds that begins further up.
            return Make(1, row.Low, row.High, 1, new Dictionary<long, string> { [0] = "OFF" }, time: name.Contains("PLUNGER", StringComparison.Ordinal) ? TimeUnit.Seconds : TimeUnit.None);
        }

        var worded = false;
        foreach (var (pattern, start) in Wordings)
        {
            if (pattern.IsMatch(name))
            {
                // The choices are the machine's own words, from the list that begins like this one's.
                var words = lists.FirstOrDefault(list => list.Count > row.High && list.Take(start.Length).SequenceEqual(start));
                if (words is not null)
                {
                    return Make(1, row.Low, row.High, 1, Numbered(words, row));
                }

                worded = true;
            }
        }

        if (worded || row.List is not (null or 0 or OffOn or Grades or NoYes))
        {
            // Its choices have names that were not found: numbers would say nothing.
            return null;
        }

        var graded = row.List is { } number ? number == Grades : Graded().IsMatch(name);
        if (graded && row is { Low: 0, High: >= 2 and <= 4 })
        {
            var words = lists.FirstOrDefault(list => list.Count == 5 && list.Contains("EXTRA EASY") && list.Contains("EXTRA HARD"));
            return words is null ? null : Make(1, row.Low, row.High, 1, Numbered(words, row));
        }

        if (graded && row.High < 2)
        {
            // Two grades of something, with no telling which two.
            return null;
        }

        return row is { Low: 0, High: 1 } && !Counted().IsMatch(name)
            ? Make(1, 0, 1, 1, Numbered(row.List == OffOn || OnOrOff().IsMatch(name) ? ["OFF", "ON"] : ["NO", "YES"], row))
            : Make(1, row.Low, row.High, 1, suffix: percent);
    }

    private static Dictionary<long, string> Numbered(List<string> words, Row row) =>
        Enumerable.Range(row.Low, row.High - row.Low + 1).ToDictionary(value => (long)value, value => words[value]);

    /// <summary>Settings whose choices are words, and how the list of those words begins.</summary>
    private static readonly (Regex Pattern, string[] Start)[] Wordings = new (string, string[])[]
    {
        (@"^CUSTOM MESSAGE$", ["OFF", "ON", "CHANGE"]),
        (@"^COILS? PULSE", ["SOFT", "NORMAL", "HARD"]),
        (@"^FLASH LAMP", ["OFF", "DIM", "NORMAL"]),
        (@"^KNOCKER VOLUME$", ["OFF", "LOW", "NORMAL"]),
        (@"^BUY-?IN TYPE$", ["OFF", "FEATURE", "EXTRA BALL"]),
        (@"^TOURNAMENT (MODE|STYLE)$", ["NONE", "IFPA"]),
        (@"^(VOLUME CONTROL|BACKGROUND VOLUME)$", ["OFF", "25%"]),
        (@"^((GAME|REPLAY) AWARDS?|SPECIAL AWARD|MATCH AWARD)$", ["NONE", "EXTRA BALL"]),
        (@"^Q24 OPTION$", ["COIN METER"]),
        (@"^REPLAY TYPE$", ["NONE", "AUTO"]),
        (@"^TECH ALERT", ["NEVER"]),
        (@"^FLIPPER BALL LAUNCH$", ["DISABLED"]),
        (@"^GAME PRIC(E|ING)$", ["CUSTOM", "USA 1"]),
        (@"^GAME PRICE$", ["USA 1", "USA 2"]),
        (@"^HIGH SCORE INITI?ALS$", ["3 INITIALS"]),
        (@"^LEVEL ADJUST BY$", ["OPERATOR", "ANY"]),
        (@"^OUTLANE TOGGLE$", ["SLING", "BOTH"]),
        (@"^UK COIN MECH", ["CURRENT: 2 POUND AT #5"]),
    }.Select(entry => (new Regex(entry.Item1, RegexOptions.CultureInvariant), entry.Item2)).ToArray();

    [GeneratedRegex(@"^(REPLAY/MANUAL|REPLAYS: FIXED/.*)$")]
    private static partial Regex FixedOrShare();

    [GeneratedRegex(@"\bDIFF(ICULTY|\.)?$|CRITERION$|STYLE$|RULES$|RESTART$|STRENGTH$|^MODE LIT AT BALL START$")]
    private static partial Regex Graded();

    [GeneratedRegex(@"AWARDS$|LETTERS$|COUNT$|^(NUM\.|#|MAX)")]
    private static partial Regex Counted();

    [GeneratedRegex(@"MUSIC$|TOKEN DISP")]
    private static partial Regex OnOrOff();

    /// <summary>The word lists in the display ROM: a count, that many pointers, then the words themselves.</summary>
    private static List<List<string>> Lists(Names names)
    {
        var rom = names.Rom;
        var lists = new List<List<string>>();
        if (names.Kind == Pointers.Wide)
        {
            // No count here: the words begin where their pointers end.
            for (var at = 0; at + 8 < rom.Length; at += 2)
            {
                var length = BinaryPrimitives.ReadInt32BigEndian(rom.AsSpan(at)) - at;
                if (length is >= 8 and <= 280 && length % 4 == 0 && at + length < rom.Length)
                {
                    var found = Enumerable.Range(0, length / 4).Select(index => TextAt(rom, BinaryPrimitives.ReadInt32BigEndian(rom.AsSpan(at + (4 * index))))).ToList();
                    if (found.All(word => word is not null))
                    {
                        lists.Add(found!);
                    }
                }
            }

            return lists;
        }

        var end = Math.Min(rom.Length, 0x20000);
        for (var at = 0; at + 5 < end; at++)
        {
            int count = rom[at];
            if (count is < 2 or > 70 || at + 1 + (2 * count) >= end)
            {
                continue;
            }

            int Pointer(int index)
            {
                var from = rom.AsSpan(at + 1 + (2 * index));
                return names.Kind == Pointers.Paged ? BinaryPrimitives.ReadUInt16BigEndian(from) : BinaryPrimitives.ReadUInt16LittleEndian(from);
            }

            // The first word follows the last pointer. In the older ROMs the last pointer closes the list and has no word.
            if ((Pointer(0) & (Page - 1)) != ((at + 1 + (2 * count)) & (Page - 1)))
            {
                continue;
            }

            var items = names.Kind == Pointers.Paged ? count : count - 1;
            var page = at & ~(Page - 1);
            var words = Enumerable.Range(0, items).Select(index => TextAt(rom, page + (Pointer(index) & (Page - 1)))).TakeWhile(word => word is not null).ToList();
            if (words.Count == items && items >= 2)
            {
                lists.Add(words!);
            }
        }

        return lists;
    }

    /// <summary>
    /// The factory settings, which the program ROM keeps as one block to copy into memory. It is recognized by
    /// how much of it is still in the machine's memory; without a clear match there are none to show.
    /// </summary>
    private static byte[]? Factory(byte[] rom, ReadOnlySpan<byte> memory)
    {
        var (best, at) = (0, -1);
        for (var start = 0; start + memory.Length <= rom.Length; start++)
        {
            if (rom[start] != memory[0] && rom[start + 1] != memory[1])
            {
                continue;
            }

            var same = 0;
            for (var index = 0; index < memory.Length; index++)
            {
                same += rom[start + index] == memory[index] ? 1 : 0;
            }

            if (same > best)
            {
                (best, at) = (same, start);
            }
        }

        return best >= memory.Length * 85 / 100 ? rom.AsSpan(at, memory.Length).ToArray() : null;
    }

    private static bool IsDecimal(byte value) => (value >> 4) <= 9 && (value & 15) <= 9;

    private static int Digits(byte value) => ((value >> 4) * 10) + (value & 15);

    private static long? Decimal(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        foreach (var part in bytes)
        {
            if (!IsDecimal(part))
            {
                return null;
            }

            value = (value * 100) + Digits(part);
        }

        return value;
    }
}
