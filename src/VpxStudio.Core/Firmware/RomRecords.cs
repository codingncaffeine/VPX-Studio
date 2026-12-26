using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// What the machines of one later family count, which their maps leave out. The ROM has a table with a row for
/// each count: where its name is, what kind it is, and its number. The number says which record in the saved memory
/// belongs to it, and the records follow the machine's settings.
/// </summary>
public static class RomRecords
{
    /// <summary>A setting has eight bytes in the saved memory, and a record sixteen: a total, what was counted in the last game, the total again, and a sum.</summary>
    private const int SettingLength = 8, RecordLength = 16, GameOffset = 4;

    /// <summary>The program runs at this address, and what is looked for is near its start. The rest of a ROM is pictures and sound.</summary>
    private const uint Loaded = 0x04000000;
    private const int ProgramLength = 0x400000, NameLength = 64, FewestRows = 60, MostRows = 1000, FewestSettings = 40;

    private readonly record struct Row(string Name, int Kind, int Number);

    public static bool CanRead(string platform) => platform == "stern-sam";

    /// <summary>The counts a ROM archive describes, by the machine's own names. Empty when anything is not as expected.</summary>
    public static IReadOnlyList<MappedValue> ReadCounters(string archive, MemoryMap map)
    {
        if (!CanRead(map.Platform) || FirstRecord(map.Sums) is not { } first || Program(archive) is not { } rom)
        {
            return [];
        }

        // The rows every machine has come first and are for its operator. What is counted in each game follows them.
        var rows = Rows(rom);
        var last = rows.FindIndex(row => row.Name == "RECENT REPLAY PERCENT");
        return last < 0 ? [] : rows.Skip(last + 1)
            .Where(row => row is { Number: > 0, Kind: 1 or 6 })
            .DistinctBy(row => row.Name)
            .Select(row => new MappedValue("Audits", row.Name, ValueCoding.Whole, Bytes(first + (uint)((row.Number * RecordLength) + GameOffset))) { IsPerGame = true })
            .Where(value => map.Regions.Any(region => value.Addresses[^1] >= region.Address && value.Addresses[0] < region.Address + (uint)region.Size))
            .ToList();

        // The highest byte is the last one in memory.
        static uint[] Bytes(uint at) => [at + 3, at + 2, at + 1, at];
    }

    /// <summary>The records begin where the settings end. Each setting has a sum of its own, so the map says how many there are.</summary>
    private static uint? FirstRecord(IReadOnlyList<MemorySum> sums)
    {
        var starts = sums.Where(sum => sum is { Length: 4, StoredBytes: 1 }).Select(sum => sum.Start).ToHashSet();
        foreach (var start in starts.Order())
        {
            var count = 0;
            while (starts.Contains(start + (uint)(count * SettingLength)))
            {
                count++;
            }

            if (count >= FewestSettings)
            {
                return start + (uint)(count * SettingLength);
            }
        }

        return null;
    }

    private static byte[]? Program(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.MaxBy(entry => entry.Length) is not { Length: >= ProgramLength } entry)
        {
            return null;
        }

        var data = new byte[ProgramLength];
        using var stream = entry.Open();
        return stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) == data.Length ? data : null;
    }

    /// <summary>Finds the table by a row every machine has. Older ROMs have shorter rows.</summary>
    private static List<Row> Rows(byte[] rom)
    {
        var text = rom.AsSpan().IndexOf("\0TOTAL PLAYS\0"u8) + 1;
        var best = new List<Row>();
        foreach (var name in text == 0 ? [] : PointersTo(rom, text))
        {
            foreach (var at in PointersTo(rom, name))
            {
                foreach (var size in new[] { 12, 16 })
                {
                    var begin = at;
                    while (RowAt(rom, begin - size) is not null)
                    {
                        begin -= size;
                    }

                    var rows = new List<Row>();
                    while (rows.Count < MostRows && RowAt(rom, begin + (rows.Count * size)) is { } row)
                    {
                        rows.Add(row);
                    }

                    best = rows.Count > best.Count ? rows : best;
                }
            }
        }

        return best.Count >= FewestRows ? best : [];
    }

    private static List<int> PointersTo(byte[] rom, int place)
    {
        var pointer = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(pointer, Loaded + (uint)place);
        var found = new List<int>();
        for (var at = rom.AsSpan().IndexOf(pointer); at >= 0;)
        {
            if (at % 4 == 0)
            {
                found.Add(at);
            }

            var next = rom.AsSpan(at + 1).IndexOf(pointer);
            at = next < 0 ? -1 : at + 1 + next;
        }

        return found;
    }

    /// <summary>A row names a list with the same name in each language, English first.</summary>
    private static Row? RowAt(byte[] rom, int at) =>
        at >= 0 && at + 8 <= rom.Length && Place(rom, at) is { } names && Place(rom, names) is { } text && TextAt(rom, text) is { } name
            ? new Row(name, BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + 4)), BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + 6)))
            : null;

    private static int? Place(byte[] rom, int at) =>
        at % 4 == 0 && at + 4 <= rom.Length && BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(at)) - Loaded is var place && place < (uint)rom.Length ? (int)place : null;

    private static string? TextAt(byte[] rom, int at)
    {
        var bytes = rom.AsSpan(at, Math.Min(NameLength, rom.Length - at));
        var length = bytes.IndexOf((byte)0);
        return length > 0 && !bytes[..length].ContainsAnyExceptInRange((byte)' ', (byte)'~') ? Encoding.ASCII.GetString(bytes[..length]).Trim() : null;
    }
}
