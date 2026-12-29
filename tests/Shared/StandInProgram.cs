using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>A made-up machine that runs its game as a program. It has no map, and its saved file holds the machine's own files.</summary>
public static class StandInProgram
{
    public const string Rom = "wprog_100";
    private const uint Loaded = 0x8000;
    public const int PlayersAt = 0x30010, StateAt = 0x30020, ScoresAt = 0x30040;

    /// <summary>The counts in the order of their records. The first one belongs to nothing.</summary>
    public static readonly IReadOnlyList<(string Name, uint Kind)> Names =
        [("invalid", 0), ("total_regular_plays", 4), ("total_plays_ended", 4), ("total_one_player_games", 0), ("total_two_player_games", 0), ("wozzle_ramp", 1), ("wozzle_feast_started", 1)];

    /// <param name="namesCounts">False for a program that says nothing about its counts, only that it has a total of its scores.</param>
    /// <param name="namesScores">True for one that also names where its scores are while it runs.</param>
    public static void Write(string tableFolder, bool namesCounts = true, bool namesScores = false, string rom = Rom)
    {
        var folder = Directory.CreateDirectory(Path.Combine(tableFolder, "pinmame", "roms")).FullName;
        using var zip = ZipFile.Open(Path.Combine(folder, rom + ".zip"), ZipArchiveMode.Create);
        using var entry = zip.CreateEntry("game").Open();
        entry.Write(namesCounts ? Program(namesScores) : [0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 1, .. new byte[100], .. "score_average"u8, .. new byte[100]]);
    }

    /// <summary>A saved file with one or more of the machine's own files, each with its number and what it says of every count: the total and the last game's.</summary>
    public static byte[] Saved(params (int Number, Dictionary<string, (int Total, int Game)> Counts)[] files)
    {
        using var saved = new MemoryStream();
        saved.Write("S1ST"u8);
        foreach (var (number, counts) in files)
        {
            var path = Encoding.ASCII.GetBytes($"/data/nv/wozzle/KEEP/{number:x8}");
            var block = new byte[20 + (16 * Names.Count)];
            "NMEM"u8.CopyTo(block);
            Put(block, 4, block.Length - 8);
            Put(block, 12, 16);
            Put(block, 16, Names.Count);
            for (var index = 1; index < Names.Count; index++)
            {
                var (total, game) = counts.GetValueOrDefault(Names[index].Name);
                var at = 20 + (16 * index);
                Put(block, at, total);
                Put(block, at + 4, game);
                Put(block, at + 8, total);
                Put(block, at + 12, 0xFFFF - (total * 2) - game);
            }

            var header = new byte[7 + path.Length];
            header[0] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(1), (ushort)path.Length);
            path.CopyTo(header, 3);
            Put(header, 3 + path.Length, block.Length);
            saved.Write(header);
            saved.Write(block);
        }

        saved.Write(new byte[80]);
        return saved.ToArray();
    }

    /// <summary>The same file with the machine's total of all scores after it, in a file of the machine's with that number.</summary>
    public static byte[] WithTotal(byte[] saved, int number, long scores, int count)
    {
        var path = Encoding.ASCII.GetBytes($"/data/nv/wozzle/PINS/{number:x8}");
        var block = new byte[32];
        ((ReadOnlySpan<byte>)[.. "NDAT"u8, 24, 0, 0, 0]).CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(8), 0xC2CB0AED);
        Put(block, 12, 16);
        BinaryPrimitives.WriteInt64LittleEndian(block.AsSpan(16), scores);
        Put(block, 24, count);
        Put(block, 28, 0xFFFF - block.AsSpan(16, 12).ToArray().Sum(one => one));
        return [.. saved, 1, (byte)path.Length, 0, .. path, 32, 0, 0, 0, .. block];
    }

    private static void Put(byte[] data, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);

    /// <summary>A small program file: a header, the variables' names, a list of variables and the table that points to them.</summary>
    private static byte[] Program(bool namesScores)
    {
        const int Text = 0x100, Symbols = 0x400, Table = 0x800, Sections = 0xC00, Variables = 0x20000;
        var file = new byte[namesScores ? 0x3180 : 0x1000];
        ((ReadOnlySpan<byte>)[0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 1]).CopyTo(file);
        Put(file, 32, Sections);
        file[48] = 4;
        var (text, symbol) = (Text + 1, Symbols);
        void Add(string name, int address, int size)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(file, text);
            Put(file, symbol, text - Text);
            Put(file, symbol + 4, address);
            Put(file, symbol + 8, size);
            (text, symbol) = (text + name.Length + 1, symbol + 16);
        }

        // The variables lie in memory the other way around, so only the table has the right order.
        for (var index = 0; index < Names.Count; index++)
        {
            var address = Variables - (16 * index);
            Add($"_ZL{index}au_{Names[index].Name}_audit_block_ram", address, 16);
            Put(file, Table + (12 * index), address);
            Put(file, Table + (12 * index) + 8, (int)Names[index].Kind);
        }

        if (namesScores)
        {
            // Two parts are loaded: the code, with something to know it by on its second page, and the variables. More of the file follows them.
            Add("_ZL13total_players", PlayersAt, 1);
            Add("sys_gs_flags", StateAt, 2);
            Add("_ZL20player_scores_buffer", ScoresAt, 40);
            Put(file, 28, 0x40);
            file[44] = 2;
            foreach (var (at, value) in new[] { (0, 1), (8, (int)Loaded), (16, 0x3000), (24, 5), (32, 1), (36, 0x3000), (40, 0x30000), (48, 0x100), (56, 6) })
            {
                Put(file, 0x40 + at, value);
            }

            for (var index = 0; index < 64; index++)
            {
                (file[0x1000 + index], file[0x3100 + index]) = ((byte)(index + 1), (byte)(index + 101));
            }
        }

        Add("audit_table_data", (int)Loaded + Table, 12 * Names.Count);
        void Section(int index, int kind, int address, int offset, int size, int link)
        {
            var at = Sections + (40 * index);
            Put(file, at + 4, kind);
            Put(file, at + 12, address);
            Put(file, at + 16, offset);
            Put(file, at + 20, size);
            Put(file, at + 24, link);
        }

        Section(1, 1, (int)Loaded + Table, Table, 0x200, 0);
        Section(2, 2, 0, Symbols, symbol - Symbols, 3);
        Section(3, 3, 0, Text, text - Text, 0);
        return file;
    }
}
