using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>A made-up machine whose ROM has a table that names its counts and numbers them. The records are in the saved memory, after the settings.</summary>
public static class StandInRecords
{
    public const string Rom = "wzzl_300";
    public const uint Saved = 0x02100000;
    private const uint Loaded = 0x04000000;
    private const int Settings = 50, Bookkeeping = 70, FirstNumber = 80;

    /// <summary>The counts of the game itself with the kind of their row, in the order of their numbers.</summary>
    public static readonly IReadOnlyList<(string Name, int Kind)> Names =
        [("WOZZLE LANES", 6), ("WOZZLE HATCHES", 6), ("WOZZLE AVERAGE SCORES", 5), ("WOZZLE RAMPS", 1), ("WOZZLE JACKPOTS", 6), ("GRAND WOZZLE", 6)];

    /// <summary>Where the memory file has what was counted in the last game.</summary>
    public static int PlaceOf(string name) => 0x2008 + (8 * Settings) + (16 * (FirstNumber + Names.ToList().FindIndex(one => one.Name == name))) + 4;

    public static byte[] Memory(params (string Name, int Count)[] counts)
    {
        var data = new byte[0x20000 + 46];
        foreach (var (name, count) in counts)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(PlaceOf(name)), count);
        }

        return data;
    }

    /// <summary>Writes the machine's map into a stand-in install and its ROM archive beside a table. Rows have 12 or 16 bytes.</summary>
    public static void Write(string program, string tableFolder, int rowSize, int settings = Settings)
    {
        var maps = Path.Combine(Path.GetDirectoryName(program)!, "plugins", "pinmame", "memmaps");
        Directory.CreateDirectory(Path.Combine(maps, "platforms"));
        File.WriteAllText(Path.Combine(maps, "index.json"), $$"""{ "{{Rom}}": "rom.map.json" }""");
        File.WriteAllText(Path.Combine(maps, "rom.map.json"), $$"""
            { "_fileformat": 0.9, "_metadata": { "platform": "stern-sam", "validation": {
              "checksum": [ { "label": "Adjustment", "start": "0x02102008", "length": 5, "complement": true, "repeat": { "count": {{settings}}, "step": 8 } } ] } } }
            """);
        File.WriteAllText(Path.Combine(maps, "platforms", "stern-sam.json"), """{ "endian": "little", "memory_layout": [ { "address": "0x02100000", "size": "0x20000", "type": "nvram" } ] }""");

        var folder = Directory.CreateDirectory(Path.Combine(tableFolder, "pinmame", "roms")).FullName;
        File.Delete(Path.Combine(folder, Rom + ".zip"));
        using var zip = ZipFile.Open(Path.Combine(folder, Rom + ".zip"), ZipArchiveMode.Create);
        using (var notes = zip.CreateEntry("notes.txt").Open())
        {
            notes.Write("TOTAL PLAYS"u8);
        }

        using var entry = zip.CreateEntry("program.bin").Open();
        entry.Write(Program(rowSize));
    }

    private static byte[] Program(int rowSize)
    {
        var rom = new byte[0x400000 + 16];
        var rows = new List<(string Name, int Kind, int Number)>();
        for (var index = 1; index < Bookkeeping; index++)
        {
            rows.Add(($"BOOKS {index}", 1, index));
        }

        rows[30] = ("TOTAL PLAYS", 1, 0);
        rows.Add(("RECENT REPLAY PERCENT", 2, 0));
        rows.AddRange(Names.Select((one, index) => (one.Name, one.Kind, FirstNumber + index)));
        var (text, names, at) = (0x20001, 0x40000, 0x50000);
        void Point(int from, int to) => BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(from), Loaded + (uint)to);
        foreach (var (name, kind, number) in rows)
        {
            // The same name in a second language, then a gap.
            foreach (var word in new[] { name, "DAS " + name })
            {
                Encoding.ASCII.GetBytes(word).CopyTo(rom, text);
                Point(names, text);
                (names, text) = (names + 4, text + word.Length + 1);
            }

            Point(at, names - 8);
            BinaryPrimitives.WriteUInt16LittleEndian(rom.AsSpan(at + 4), (ushort)kind);
            BinaryPrimitives.WriteUInt16LittleEndian(rom.AsSpan(at + 6), (ushort)number);
            (names, at) = (names + 4, at + rowSize);
        }

        return rom;
    }
}
