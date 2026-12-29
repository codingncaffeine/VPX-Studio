using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// What the machines of the family count, which their maps leave out as well. The program ROM has a table with the
/// place of every count, and the display ROM has the names in the same order.
/// </summary>
public static partial class RomSettings
{
    private const int CountKind = 0x03, FewestCounts = 12, FewestUnordered = 40, MostCounts = 400, FewestAverages = 3, MostMisfits = 1;

    /// <summary>Before this the memory is not saved, and what the older ROMs count at the top can be left out of the table.</summary>
    private const int FirstCount = 0x1000, MostWithoutRow = 15, NamelessEnd = 12, RepeatedEnd = 20;

    /// <summary>A row of the table. Its kind tells a count from an average or an amount of money.</summary>
    private readonly record struct CountRow(int Kind, int Address);

    /// <summary>
    /// The counts a ROM archive describes, by the machine's own names. Empty when it is of another kind, or when there is
    /// any doubt about which name belongs to which count.
    /// </summary>
    public static IReadOnlyList<MappedValue> ReadCounters(string archive, MemoryMap map)
    {
        if (!CanRead(map.Platform) || map.Regions is not [{ Address: 0 } memory])
        {
            return [];
        }

        return WithNeighbors(archive, files => ReadCounters(files, memory.Size), counter => (counter.Label, counter.Addresses[0]));
    }

    private static IReadOnlyList<MappedValue> ReadCounters(List<byte[]> files, int size)
    {
        if (FindList(files, FreePlays, IsCountList) is not { } list && (FindList(Joined(files), FreePlays, IsCountList) is not { } joined || (list = joined) is null))
        {
            return Counters(LetterCounts(files, size));
        }

        return CountRows(files, size) is var (rows, areBlocks) ? Counters(Match(CountNames(list), rows, areBlocks)) : [];

        List<MappedValue> Counters(IEnumerable<(string? Name, CountRow Row)> pairs) => pairs
            .Where(pair => pair.Row.Kind == CountKind && pair.Row.Address >= FirstCount && pair.Row.Address + 4 <= size && pair.Name is { Length: > 0 } name && !NoCount().IsMatch(name) && !IsAverage().IsMatch(name))
            .DistinctBy(pair => pair.Name)
            .Select(pair => new MappedValue("Audits", pair.Name!, ValueCoding.Decimal, [.. Enumerable.Range(pair.Row.Address, 4).Select(at => (uint)at)])).ToList();
    }

    /// <summary>Every machine of the family counts these, about thirty names after the first one.</summary>
    private static ReadOnlySpan<byte> FreePlays => "TOTAL FREE PLAYS\0"u8;

    private static bool IsCountList(Names names) =>
        CountNameAt(names, 0) == "TOTAL FREE PLAYS" && CountNameAt(names, 1) is "TOTAL PLAYS" or "TOTAL GAMES" && FirstCountOf(names) is not null;

    private static int? FirstCountOf(Names names) =>
        Enumerable.Range(20, 25).Select(back => (int?)-back).FirstOrDefault(index => CountNameAt(names, index!.Value)?.StartsWith("TOTAL PAID", StringComparison.Ordinal) == true);

    /// <summary>The names from the first count to the last. In most ROMs the settings' names follow, in others nothing does, and in some every place that is not used has the same name.</summary>
    private static List<string?> CountNames(Names names)
    {
        var found = new List<string?>();
        for (var index = FirstCountOf(names)!.Value; found.Count < MostCounts; index++)
        {
            var name = CountNameAt(names, index);
            if (name == "REQUEST INSTALLED" || name?.StartsWith("UNDEFINED AUDIT", StringComparison.Ordinal) == true)
            {
                break;
            }

            found.Add(name);
            if (found.Count >= NamelessEnd && found.TakeLast(NamelessEnd).All(one => one is null))
            {
                break;
            }

            if (name is not null && found.Count >= RepeatedEnd && found.TakeLast(RepeatedEnd).All(one => one == name))
            {
                found.RemoveRange(found.Count - RepeatedEnd, RepeatedEnd);
                break;
            }
        }

        // What has no name at the end has no row either.
        while (found[^1] is null || UndefinedCount().IsMatch(found[^1]!))
        {
            found.RemoveAt(found.Count - 1);
        }

        return found;
    }

    /// <summary>The oldest machines have the name in the row itself.</summary>
    private static IEnumerable<(string? Name, CountRow Row)> LetterCounts(List<byte[]> files, int memory)
    {
        foreach (var high in files.Where(file => file.Length == 0x8000))
        {
            foreach (var low in files.Where(file => file.Length is 0x4000 or 0x8000 && !ReferenceEquals(file, high)))
            {
                var rom = new byte[0x10000];
                low.CopyTo(rom, 0x8000 - low.Length);
                high.CopyTo(rom, 0x8000);
                if (LetterRows(rom, FirstCount, memory, withNumbers: true) is { } rows && IsWhole(rows))
                {
                    return rows.Where(row => row is { Low: 0, High: 0 }).Select(row => ((string?)row.Name, new CountRow(row.Kind, row.Address)));
                }
            }
        }

        return [];
    }

    /// <summary>A name of a count. The list goes over several pages, and the page of each name stands before its place.</summary>
    private static string? CountNameAt(Names names, int index)
    {
        var at = names.Anchor + (index * names.Size);
        if (at < 1 || at + 4 > names.Rom.Length)
        {
            return null;
        }

        var entry = names.Rom.AsSpan(at);
        return TextAt(names.Rom, names.Kind switch
        {
            Pointers.Paged => (names.Rom[at - 1] * Page) + (BinaryPrimitives.ReadUInt16BigEndian(entry) & (Page - 1)),
            Pointers.Near => (names.Text & ~(Page - 1)) + (BinaryPrimitives.ReadUInt16LittleEndian(entry) & (Page - 1)),
            _ => BinaryPrimitives.ReadInt32BigEndian(entry),
        });
    }

    /// <summary>
    /// The table of places: a kind and a place, in the older ROMs with bytes around them that are only used for settings.
    /// Most counts lie one after another in memory, and the longest stretch of those shows where the table is.
    /// </summary>
    private static (List<CountRow> Rows, bool AreBlocks)? CountRows(List<byte[]> files, int memory)
    {
        (byte[] Rom, int At, int Size, int Kind, int Count)? best = null;
        foreach (var rom in files.Where(file => file.Length <= 0x20000))
        {
            foreach (var (size, kind) in new[] { (3, 0), (5, 0), (6, 1) })
            {
                for (var at = 0; at + size <= rom.Length; at++)
                {
                    var count = 1;
                    for (var row = at; IsCount(row) && IsCount(row + size) && AddressAt(row + size) == AddressAt(row) + 4; row += size)
                    {
                        count++;
                    }

                    if (count >= FewestCounts && count > (best?.Count ?? 0))
                    {
                        best = (rom, at, size, kind, count);
                    }

                    at += (count - 1) * size;
                }

                bool IsCount(int row) => row + size <= rom.Length && rom[row + kind] == CountKind && AddressAt(row) is >= FirstCount and var address && address < memory;
                int AddressAt(int row) => BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan(row + kind + 1));
            }
        }

        // Some ROMs have their counts in no order at all. Their table is the longest stretch of rows that are counts
        // or averages of saved memory, and nearly all of them counts.
        if (best is null)
        {
            foreach (var rom in files.Where(file => file.Length <= 0x20000))
            {
                foreach (var (size, kind) in new[] { (5, 0), (6, 1) })
                {
                    for (var at = 0; at + size <= rom.Length; at++)
                    {
                        var (count, counts) = (0, 0);
                        for (var row = at; IsSaved(row); row += size)
                        {
                            count++;
                            counts += rom[row + kind] == CountKind ? 1 : 0;
                        }

                        if (count >= FewestUnordered && counts * 5 >= count * 4 && count > (best?.Count ?? 0))
                        {
                            best = (rom, at, size, kind, count);
                        }

                        at += Math.Max(0, count - 1) * size;
                    }

                    bool IsSaved(int row) => row + size <= rom.Length && rom[row + kind] is CountKind or 0x01 or 0x33
                        && BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan(row + kind + 1)) is >= FirstCount and var address && address < memory
                        && !rom.AsSpan(row + kind + 3, size - kind - 3).ContainsAnyExcept((byte)0);
                }
            }
        }

        if (best is not { } found)
        {
            return null;
        }

        var begin = found.At;
        while (found.At - begin < MostCounts * found.Size && RowAt(begin - found.Size) is not null)
        {
            begin -= found.Size;
        }

        var rows = new List<CountRow>();
        while (rows.Count < 2 * MostCounts && RowAt(begin + (rows.Count * found.Size)) is { } next)
        {
            rows.Add(next);
        }

        return (rows, found.Size == 3);

        CountRow? RowAt(int at)
        {
            if (at < 0 || at + found.Size > found.Rom.Length)
            {
                return null;
            }

            // Only a setting has a lowest and a highest value.
            var row = found.Rom.AsSpan(at + found.Kind, found.Size - found.Kind);
            return (row[0] & 0x0F) is 0x01 or 0x03 or 0x06 or 0x07 or 0x0F && row[0] < 0xA0 && !row[3..].ContainsAnyExcept((byte)0)
                ? new CountRow(row[0], BinaryPrimitives.ReadUInt16BigEndian(row[1..]))
                : null;
        }
    }

    /// <summary>
    /// Puts each name with its row. Averages and percentages are of another kind than counts, so they show whether the two
    /// are lined up: they have to fall in place, and in one way only. One ROM has a single average that is written as a
    /// count. Where the names are in blocks, one that is not defined stands between two blocks and has no row. In the
    /// other ROMs it has one like every other name.
    /// </summary>
    private static IReadOnlyList<(string? Name, CountRow Row)> Match(List<string?> names, List<CountRow> rows, bool areBlocks)
    {
        List<(string? Name, CountRow Row)>? only = null;
        var all = areBlocks ? names.Where(name => name is null || !UndefinedCount().IsMatch(name)).ToList() : names;
        for (var missing = MostWithoutRow; missing > -rows.Count; missing--)
        {
            // The first names can be without a row, and so can the last ones when they say that nothing is counted.
            var skipped = Math.Max(0, missing);
            var from = Math.Max(0, -missing);
            var lined = all.Skip(skipped).Zip(rows.Skip(from)).ToList();
            if (lined.Count(pair => pair.First is { } name && IsAverage().IsMatch(name)) < FewestAverages
                || lined.Count(pair => !Fits(pair.First, pair.Second.Kind)) > MostMisfits || !all.Skip(skipped + lined.Count).All(name => name is null || NoCount().IsMatch(name)))
            {
                continue;
            }

            if (only is not null)
            {
                return [];
            }

            only = lined;
        }

        return only ?? [];

        static bool Fits(string? name, int kind) => name is null || AnyKind().IsMatch(name) || (kind == CountKind) != IsAverage().IsMatch(name);
    }

    [GeneratedRegex(@"PERCENT|%$|^(AVERAGE|AVG)|AVERAGE$")]
    private static partial Regex IsAverage();

    /// <summary>Names that say nothing about the kind of their row.</summary>
    [GeneratedRegex(@"PROPRIETARY|EARNINGS|METER|CLICKS|^JACKPOT$|^BASE REPLAY$|^ACCUM\. |NOT DEFINED|^EXPAND")]
    private static partial Regex AnyKind();

    [GeneratedRegex(@"^AUDIT NOT DEFINED")]
    private static partial Regex UndefinedCount();

    /// <summary>Rows that count nothing a name was given to.</summary>
    [GeneratedRegex(@"PROPRIETARY|^(NOT USED|UNUSED)$|EARNINGS|METER|CLICKS|^BASE REPLAY$|^ACCUM\. |NOT DEFINED|^EXPAND")]
    private static partial Regex NoCount();
}
