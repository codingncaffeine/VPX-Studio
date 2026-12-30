using System.Buffers.Binary;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// Writes a table file in the real format (a compound file with the script in its game data), so tests read
/// table files the way the app will. Streams under 4096 bytes go into the small-stream area, as in real files.
/// </summary>
public static class TableFile
{
    private const uint End = 0xFFFFFFFE;
    private const uint Free = 0xFFFFFFFF;
    private const uint FatSector = 0xFFFFFFFD;

    /// <summary>A script the way a table that emulates a real machine has it.</summary>
    public static string ScriptFor(string rom) =>
        $"Option Explicit\r\nLoadVPM \"01560000\", \"de.vbs\", 3.02\r\n' Const cGameName = \"an_older_rom\"\r\nConst cGameName = \"{rom}\"\r\nSub Table_Init\r\n  Controller.GameName = cGameName\r\nEnd Sub\r\n";

    public static void Write(string path, string? script, int sectorSize = 4096, int padding = 6000)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Bytes(script, sectorSize, padding));
    }

    public static byte[] Bytes(string? script, int sectorSize = 4096, int padding = 6000, params (string Name, string Text)[] details)
    {
        using var data = new MemoryStream();
        void Record(string tag, byte[] payload)
        {
            data.Write(BitConverter.GetBytes(4 + payload.Length));
            data.Write(Encoding.ASCII.GetBytes(tag));
            data.Write(payload);
        }

        Record("PADD", new byte[padding]);
        if (script is not null)
        {
            // The script's record carries only its tag; the text follows with a length of its own.
            var text = Encoding.Latin1.GetBytes(script);
            Record("CODE", []);
            data.Write(BitConverter.GetBytes(text.Length));
            data.Write(text);
        }

        Record("ENDB", []);
        return Compound(sectorSize, [("GameData", data.ToArray()), ("Version", [0x2C, 0x04, 0, 0]), ("TableName", Encoding.Unicode.GetBytes("Sample")),
            .. details.Select(one => (one.Name, Encoding.Unicode.GetBytes(one.Text)))]);
    }

    /// <summary>A table with parts, each given as <see cref="Part"/> makes it.</summary>
    public static byte[] WithParts(string script, params byte[][] parts)
    {
        var text = Encoding.Latin1.GetBytes(script);
        byte[] data = [4, 0, 0, 0, .. "CODE"u8, .. BitConverter.GetBytes(text.Length), .. text, 4, 0, 0, 0, .. "ENDB"u8];
        return Compound(4096, [("GameData", data), .. parts.Select((part, index) => ($"GameItem{index}", part))]);
    }

    /// <summary>One part of a table: its kind, its name, and records with a number or a text.</summary>
    public static byte[] Part(int kind, string name, params (string Tag, object Value)[] records)
    {
        static byte[] Text(Encoding encoding, string text) => [.. BitConverter.GetBytes(encoding.GetByteCount(text)), .. encoding.GetBytes(text)];
        using var part = new MemoryStream();
        part.Write(BitConverter.GetBytes(kind));
        foreach (var (tag, value) in records.Prepend(("NAME", name)))
        {
            var bytes = value is int number ? BitConverter.GetBytes(number) : Text(tag == "NAME" ? Encoding.Unicode : Encoding.Latin1, (string)value);
            part.Write(BitConverter.GetBytes(4 + bytes.Length));
            part.Write(Encoding.ASCII.GetBytes(tag));
            part.Write(bytes);
        }

        part.Write([4, 0, 0, 0, .. "ENDB"u8]);
        return part.ToArray();
    }

    private static byte[] Compound(int sectorSize, params (string Name, byte[] Bytes)[] streams)
    {
        var sectors = new List<byte[]>();
        var next = new List<uint>();
        uint Store(byte[] bytes)
        {
            var first = (uint)sectors.Count;
            for (var offset = 0; offset < bytes.Length || offset == 0; offset += sectorSize)
            {
                var sector = new byte[sectorSize];
                bytes.AsSpan(offset, Math.Min(sectorSize, bytes.Length - offset)).CopyTo(sector);
                sectors.Add(sector);
                next.Add((uint)sectors.Count);
            }

            next[^1] = End;
            return first;
        }

        var entries = new List<(string Name, byte Type, uint Start, long Size)>();
        var small = new MemoryStream();
        var smallNext = new List<uint>();
        var pending = new List<(string Name, uint Start, long Size)>();
        foreach (var (name, bytes) in streams)
        {
            if (bytes.Length >= 4096)
            {
                entries.Add((name, 2, Store(bytes), bytes.Length));
                continue;
            }

            var first = (uint)smallNext.Count;
            for (var offset = 0; offset < bytes.Length; offset += 64)
            {
                var piece = new byte[64];
                bytes.AsSpan(offset, Math.Min(64, bytes.Length - offset)).CopyTo(piece);
                small.Write(piece);
                smallNext.Add((uint)smallNext.Count + 1);
            }

            smallNext[^1] = End;
            pending.Add((name, first, bytes.Length));
        }

        var container = small.ToArray();
        var containerStart = Store(container);
        var smallTable = new byte[smallNext.Count * 4];
        for (var i = 0; i < smallNext.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(smallTable.AsSpan(i * 4), smallNext[i]);
        }

        var smallTablePadded = new byte[((smallTable.Length + sectorSize - 1) / sectorSize) * sectorSize];
        Array.Fill(smallTablePadded, (byte)0xFF);
        smallTable.CopyTo(smallTablePadded, 0);
        var smallTableStart = Store(smallTablePadded);
        var smallTableSectors = smallTablePadded.Length / sectorSize;

        entries.Insert(0, ("Root Entry", 5, containerStart, container.Length));
        entries.Insert(1, ("GameStg", 1, 0, 0));
        entries.AddRange(pending.Select(item => (item.Name, (byte)2, item.Start, item.Size)));
        var directory = new byte[((entries.Count * 128 + sectorSize - 1) / sectorSize) * sectorSize];
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = directory.AsSpan(i * 128, 128);
            var name = Encoding.Unicode.GetBytes(entries[i].Name);
            name.CopyTo(entry);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[64..], (ushort)(name.Length + 2));
            entry[66] = entries[i].Type;
            entry[67] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(entry[68..], Free);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[72..], Free);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[76..], Free);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[116..], entries[i].Start);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[120..], (ulong)entries[i].Size);
        }

        var directoryStart = Store(directory);

        // The table of what follows what has to cover its own sectors too.
        var perSector = sectorSize / 4;
        var tableSectors = 1;
        while (tableSectors * perSector < sectors.Count + tableSectors)
        {
            tableSectors++;
        }

        var tableStart = sectors.Count;
        var table = new byte[tableSectors * sectorSize];
        Array.Fill(table, (byte)0xFF);
        for (var i = 0; i < next.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(i * 4), next[i]);
        }

        for (var i = 0; i < tableSectors; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan((tableStart + i) * 4), FatSector);
        }

        var header = new byte[sectorSize];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(24), 0x3E);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)(sectorSize == 4096 ? 4 : 3));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), (ushort)(sectorSize == 4096 ? 12 : 9));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(44), (uint)tableSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(48), directoryStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(56), 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(60), smallTableStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(64), (uint)smallTableSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(68), End);
        for (var i = 0; i < 109; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76 + (i * 4)), i < tableSectors ? (uint)(tableStart + i) : Free);
        }

        using var file = new MemoryStream();
        file.Write(header);
        foreach (var sector in sectors)
        {
            file.Write(sector);
        }

        file.Write(table);
        return file.ToArray();
    }
}
