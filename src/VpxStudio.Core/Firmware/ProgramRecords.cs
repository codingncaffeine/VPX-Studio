using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>
/// What a machine counts that runs its game as an ordinary program. No map has such a machine. The program still has the
/// names of its own variables, and its list of counts points to one for each. The emulator's file holds the machine's own
/// files, and the newest of them has a record for each count, in the same order. See <see cref="ProgramMemory"/> for while it runs.
/// </summary>
public static class ProgramRecords
{
    /// <summary>A record has a total, what was counted in the last game, the total again, and a sum.</summary>
    private const int RecordLength = 16, GameOffset = 4, RowLength = 12, SymbolLength = 16, SectionLength = 40;
    private const int MostProgram = 64 * 1024 * 1024, MostRows = 1000, SymbolTable = 2, HasData = 1;

    /// <summary>A block of records: these letters, the length of the rest, a sum, how long a record is, how many there are, and four more bytes.</summary>
    private const int BlockHeader = 20;

    /// <summary>The kind of a count that starts over in every game.</summary>
    private const uint PerGame = 1;
    private const string Table = "audit_table_data", Before = "au_", After = "_audit_block_ram";

    /// <summary>The program in a ROM archive, or null when it has none.</summary>
    internal static byte[]? Program(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (zip.GetEntry("game") is not { Length: > 52 and <= MostProgram } entry)
        {
            return null;
        }

        var program = new byte[entry.Length];
        using (var stream = entry.Open())
        {
            stream.ReadExactly(program);
        }

        return program;
    }

    /// <summary>
    /// The counts a program describes, one after another, or null when it is no such program. Empty for one that doesn't name
    /// them, but saves the total of all scores.
    /// </summary>
    internal static IReadOnlyList<(string Name, bool IsPerGame)>? Read(byte[] program)
    {
        try
        {
            if (Names(program) is { } names)
            {
                return names;
            }
        }
        catch (Exception error) when (error is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            // The names can't be read, which says nothing about the total.
        }

        return program.AsSpan().IndexOf("score_average"u8) >= 0 ? [] : null;
    }

    private static List<(int Kind, uint Address, int Offset, int Size, int Link)> Sections(byte[] program) =>
        !program.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 1]) ? []
            : Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(program.AsSpan(48))).Select(index => Number(program, 32) + (index * SectionLength))
                .Select(at => (Number(program, at + 4), BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at + 12)), Number(program, at + 16), Number(program, at + 20), Number(program, at + 24))).ToList();

    private static int Number(byte[] program, int at) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at)));

    /// <summary>What a program names, with its address and size. Nothing for one whose names were taken out.</summary>
    internal static IEnumerable<(string Name, uint Address, int Size)> Symbols(byte[] program)
    {
        var sections = Sections(program);
        if (sections.FirstOrDefault(section => section.Kind == SymbolTable) is not { Size: > 0 } symbols)
        {
            yield break;
        }

        var text = sections[symbols.Link].Offset;
        for (var at = symbols.Offset; at < symbols.Offset + symbols.Size; at += SymbolLength)
        {
            var start = text + Number(program, at);
            yield return (Encoding.ASCII.GetString(program, start, program.AsSpan(start).IndexOf((byte)0)),
                BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at + 4)), Number(program, at + 8));
        }
    }

    private static List<(string Name, bool IsPerGame)>? Names(byte[] program)
    {
        var names = new Dictionary<uint, string>();
        (uint Address, int Size)? table = null;
        foreach (var (name, address, size) in Symbols(program))
        {
            if (name == Table)
            {
                table = (address, size);
            }
            else if (name.EndsWith(After, StringComparison.Ordinal) && name.IndexOf(Before, StringComparison.Ordinal) is >= 0 and var start)
            {
                names[address] = name[(start + Before.Length)..^After.Length].Replace('_', ' ').ToUpperInvariant();
            }
        }

        if (table is not { Size: > 0 and <= MostRows * RowLength } rows || rows.Size % RowLength != 0
            || Sections(program).FirstOrDefault(section => section.Kind == HasData && rows.Address >= section.Address && rows.Address + rows.Size <= section.Address + section.Size) is not { Size: > 0 } data)
        {
            return null;
        }

        var begin = data.Offset + (int)(rows.Address - data.Address);
        var found = Enumerable.Range(0, rows.Size / RowLength).Select(index => begin + (index * RowLength))
            .Select(at => (Name: names.GetValueOrDefault(BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at))), IsPerGame: BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at + 8)) == PerGame)).ToList();
        return found.All(row => row.Name is not null) ? found.Select(row => (row.Name!, row.IsPerGame)).ToList() : null;
    }

    /// <summary>Where the counts are in what <see cref="Unpack"/> gives.</summary>
    internal static IReadOnlyList<MappedValue> Counters(IReadOnlyList<(string Name, bool IsPerGame)> names) => names
        .Select((one, index) => new MappedValue("Audits", one.Name, ValueCoding.Whole, Bytes((uint)((index * RecordLength) + (one.IsPerGame ? GameOffset : 0)))) { IsPerGame = one.IsPerGame })
        .Skip(1).DistinctBy(value => value.Label).ToList();

    // The highest byte is the last one in memory.
    private static uint[] Bytes(uint at) => [at + 3, at + 2, at + 1, at];

    internal static int LengthOf(int records) => records * RecordLength;

    /// <summary>Takes the newest records out of the emulator's file. Null when it has none, or a different number of them.</summary>
    internal static byte[]? Unpack(byte[] file, int records)
    {
        (string Name, byte[] Records)? newest = null;
        var length = LengthOf(records);
        for (var at = file.AsSpan().IndexOf("NMEM"u8); at >= 0;)
        {
            if (at + BlockHeader + length <= file.Length && BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 12)) == RecordLength
                && BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 16)) == records && NameBefore(file, at) is { } name
                && file.AsSpan(at + BlockHeader, length).ToArray() is var found && AreWhole(found)
                && (newest is null || string.CompareOrdinal(name, newest.Value.Name) > 0))
            {
                newest = (name, found);
            }

            var next = file.AsSpan(at + 4).IndexOf("NMEM"u8);
            at = next < 0 ? -1 : at + 4 + next;
        }

        return newest?.Records;
    }

    /// <summary>
    /// The scores of all games that were played to their end, added up, and how many scores that is. The machine saves them
    /// for its average score, and no single score. Null when there is no such total, or none that is whole.
    /// </summary>
    internal static ScoreTotal? Total(byte[] file)
    {
        // A block has these letters, the length of the rest, the sum of its name, and the length of what it holds:
        // the scores, how many there are, and what is missing in the sum of those bytes to fill 16 bits.
        ReadOnlySpan<byte> mark = [.. "NDAT"u8, 24, 0, 0, 0, 0xED, 0x0A, 0xCB, 0xC2, 16, 0, 0, 0];
        (string Name, ScoreTotal Total)? newest = null;
        for (var at = file.AsSpan().IndexOf(mark); at >= 0;)
        {
            var begin = at + mark.Length;
            if (begin + 16 <= file.Length && NameBefore(file, at) is { } name && (newest is null || string.CompareOrdinal(name, newest.Value.Name) > 0))
            {
                var held = file.AsSpan(begin, 16);
                var sum = 0;
                foreach (var one in held[..12])
                {
                    sum += one;
                }

                var (scores, count) = (BinaryPrimitives.ReadInt64LittleEndian(held), BinaryPrimitives.ReadInt32LittleEndian(held[8..]));
                if (sum + BinaryPrimitives.ReadUInt16LittleEndian(held[12..]) == 0xFFFF && scores >= 0 && count >= 0)
                {
                    newest = (name, new ScoreTotal(scores, count));
                }
            }

            var next = file.AsSpan(begin).IndexOf(mark);
            at = next < 0 ? -1 : begin + next;
        }

        return newest?.Total;
    }

    /// <summary>The machine writes a new file each time and counts up in its name. The path of a file stands right before what is in it.</summary>
    private static string? NameBefore(byte[] file, int at)
    {
        var start = file.AsSpan(0, at).LastIndexOf("/data/"u8);
        return start >= 2 && BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(start - 2)) is var length && start + length <= at
            ? Encoding.ASCII.GetString(file, start, length) : null;
    }

    /// <summary>The two totals agree in every record, and the sum is what is missing to fill all the bits.</summary>
    private static bool AreWhole(byte[] records)
    {
        // The first record belongs to no count, and the machine leaves it empty.
        for (var at = RecordLength; at < records.Length; at += RecordLength)
        {
            var (total, game, again, sum) = (Word(at), Word(at + 4), Word(at + 8), Word(at + 12));
            if (total != again || ((total + game + again + sum) & 0xFFFF) != 0xFFFF)
            {
                return false;
            }
        }

        return true;

        uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(records.AsSpan(at));
    }
}

/// <summary>The scores of all finished games together.</summary>
/// <param name="Count">How many scores that is: one for each player of each game.</param>
public sealed record ScoreTotal(long Scores, int Count);
