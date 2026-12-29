namespace VpxStudio.Core.Firmware;

/// <summary>
/// What a Gottlieb System 3 machine with a dot display keeps count of. Its bookkeeping list has the machine's own
/// feats after the usual ones (coins, plays, scores), and both the names and where each count is kept are in the ROM:
/// the names with the display's other words, by their number in the list, and a table in the program that says how far
/// into the counts each number is. Nothing is run, the ROM is only read, and nothing from it is kept.
/// </summary>
internal static class GottliebBook
{
    /// <summary>A name every one of these lists has, which tells its group of words from the others.</summary>
    private const string Usual = "TOTAL PLAYS";

    /// <summary>Each count is three bytes, two decimal digits in each.</summary>
    private const int Size = 3;
    private const int FewestEntries = 20, MostEntries = 86;

    public static bool CanRead(string platform) => platform.StartsWith("gottlieb-system3", StringComparison.Ordinal);

    /// <summary>The machine's counts by name. Empty when the ROM is of another kind, or anything about it is not as expected.</summary>
    public static IReadOnlyList<MappedValue> ReadCounters(string archive, MemoryMap map)
    {
        var files = GottliebMenu.Files(archive);
        var names = files.Select(file => GottliebMenu.Words.Find(file.Data)?.GroupWith(Usual)).FirstOrDefault(group => group is { Count: >= FewestEntries });

        // The list is numbered from 1 without a gap, or it is not understood.
        if (names is null || names.Count > MostEntries || names.Where((name, index) => name.Number != index + 1).Any())
        {
            return [];
        }

        var own = files.Where(file => file.Data.Length == GottliebMenu.RomSize && !file.Name.Contains('/') && !file.Name.Contains('\\')).ToList();
        if (own.Count != 1 || Table(own[0].Data, names.Count) is not var (table, tableAt))
        {
            return [];
        }

        // The program says where the counts begin. A map that has a block of the right length will do as well.
        var length = table.Max() + 1;
        var start = StartOf(own[0].Data, tableAt) ?? (map.Mirrors.FirstOrDefault(mirror => mirror.Length == length) is { Starts.Count: > 0 } block ? (int)block.Starts.Min() : (int?)null);
        if (start is not { } first || first + length > map.FileLength)
        {
            return [];
        }

        var counters = new List<MappedValue>();
        var taken = new HashSet<string>(StringComparer.Ordinal);

        // The list's first number is worked out and kept nowhere: the table begins with the second.
        for (var index = 1; index < names.Count; index++)
        {
            // What shares its place with a neighbor is a time put together from several counts.
            var place = table[index - 1];
            var shared = (index > 1 && table[index - 2] == place) || table[index] == place;
            if (shared || place + Size >= length || names[index].Text.Length == 0 || names[index].Text.Contains("NOT USED", StringComparison.Ordinal) || !taken.Add(names[index].Text))
            {
                continue;
            }

            var at = (uint)(first + place);
            counters.Add(new MappedValue("Audits", names[index].Text, ValueCoding.Decimal, [at, at + 1, at + 2]));
        }

        return counters;
    }

    /// <summary>
    /// Where the counts begin, from the program's own routine for clearing one: it looks the place up in the table and
    /// writes to that place in each of the three copies the machine keeps, the first copy first.
    /// </summary>
    private static int? StartOf(byte[] rom, int tableAt)
    {
        ReadOnlySpan<byte> looksUp = [0xBD, (byte)tableAt, (byte)(tableAt >> 8), 0xAA, 0xA9, 0x00, 0x20];
        var at = rom.AsSpan().IndexOf(looksUp);
        if (at < 0 || at + looksUp.Length + 2 > rom.Length)
        {
            return null;
        }

        var routine = rom[at + looksUp.Length] | (rom[at + looksUp.Length + 1] << 8);
        return routine + 10 <= rom.Length && rom[routine] == 0x9D && rom[routine + 3] == 0x9D && rom[routine + 6] == 0x9D && rom[routine + 9] == 0x60
            ? rom[routine + 1] | (rom[routine + 2] << 8)
            : null;
    }

    /// <summary>
    /// The table that says where each count is: one byte for each number of the list, three further on from one to the
    /// next but for a time that takes two places. Null unless exactly one place in the ROM looks like that.
    /// </summary>
    private static (byte[] Places, int At)? Table(byte[] rom, int count)
    {
        (byte[], int)? found = null;
        for (var at = 0; at + count <= rom.Length; at++)
        {
            if (rom[at] != 0 || rom[at + 1] != Size || rom[at + 2] != 2 * Size)
            {
                continue;
            }

            var (steps, fits) = (0, true);
            for (var index = 1; index < count && fits; index++)
            {
                var step = rom[at + index] - rom[at + index - 1];
                fits = rom[at + index] % Size == 0 && step is 0 or Size or (2 * Size);
                steps += step == Size ? 1 : 0;
            }

            if (fits && steps >= count - 4)
            {
                if (found is not null)
                {
                    return null;
                }

                found = (rom.AsSpan(at, count).ToArray(), at);
            }
        }

        return found;
    }
}
