using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine whose map says nothing of what it counts. Its program ROM has the place of every count, and
/// its display ROM the names in the same order.
/// </summary>
public static class StandInCounts
{
    public const int First = 0x1800;

    /// <summary>The kind of its row says whether a name belongs to a count or to an average.</summary>
    public static readonly IReadOnlyList<(string Name, byte Kind)> Names =
    [
        ("TOTAL PAID CREDITS", 0x9F), ("COINS LEFT", 3), ("COINS CENTER", 3), ("COINS RIGHT", 3), ("TOTAL COINS", 3), ("TOTAL EARNINGS", 0x1F), ("FREE GAME PERCENT", 1),
        ("AVERAGE BALL TIME", 1), ("AVERAGE GAME TIME", 1), ("TOTAL BALLS PLAYED", 3), ("TOTAL EXTRA BALLS", 3), ("EXTRA BALL PERCENT", 1), ("REPLAY 1 AWARDS", 3), ("REPLAY 2 AWARDS", 3),
        ("TOTAL REPLAYS", 3), ("REPLAY PERCENT", 1), ("TOTAL SPECIALS", 3), ("SPECIAL PERCENT", 1), ("TOTAL MATCHES", 3), ("HIGH SCORE WINS", 3), ("HIGH SCORE PERCENT", 1), ("TOTAL FREE PLAYS", 3),
        ("TOTAL PLAYS", 3), ("SMALL SCORES", 3), ("LARGE SCORES", 3), ("AVERAGE SCORES", 0x33), ("LEFT DRAINS", 3), ("RIGHT DRAINS", 3), ("AUDIT NOT DEFINED", 3), ("WOZZLE LANES", 3), ("WOZZLE HATCHES", 3),
        ("WOZZLE RAMPS", 3), ("WOZZLE PITS", 3), ("WOZZLE GATES", 3), ("WOZZLE LOOPS", 3), ("WOZZLE HUNTS", 3), ("WOZZLE FEASTS", 3), ("WOZZLE NAPS", 3), ("WOZZLE JACKPOTS", 3), ("WOZZLE PARADES", 3), ("GRAND WOZZLE", 3),
    ];

    /// <summary>Where a count is kept.</summary>
    public static int AddressOf(string name) => First + (4 * Names.ToList().FindIndex(one => one.Name == name));

    /// <summary>Writes the ROM archive. Rows of three bytes leave out what is not defined; the others have five, or six with a number in front. Places that are not used all have one name that belongs to something else.</summary>
    public static void Write(string archive, StandInRom.Layout layout, int rowSize, IReadOnlyDictionary<string, byte>? kinds = null, int unused = 0)
    {
        var program = new byte[0x10000];
        program.AsSpan().Fill(0xFF);
        var at = 0x6200;
        foreach (var (name, kind) in Names.Where(one => rowSize != 3 || one.Name != "AUDIT NOT DEFINED"))
        {
            var row = program.AsSpan(at, rowSize);
            row.Clear();
            row = rowSize == 6 ? row[1..] : row;
            row[0] = kinds?.GetValueOrDefault(name, kind) ?? kind;
            BinaryPrimitives.WriteUInt16BigEndian(row[1..], (ushort)AddressOf(name));
            at += rowSize;
        }

        var files = new Dictionary<string, byte[]> { ["cpu.bin"] = program };
        var display = Display(layout, unused);
        if (layout == StandInRom.Layout.Wide)
        {
            // Every other byte is in another chip.
            files["display0.bin"] = Half(display, 0);
            files["display1.bin"] = Half(display, 1);
        }
        else
        {
            files["display.bin"] = display;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        File.Delete(archive);
        using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);
        foreach (var (name, data) in files)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(data);
        }
    }

    private static byte[] Half(byte[] whole, int from)
    {
        var half = new byte[0x80000];
        for (var at = 0; at < whole.Length / 2; at++)
        {
            half[at] = whole[(2 * at) + from];
        }

        return half;
    }

    private static byte[] Display(StandInRom.Layout layout, int unused)
    {
        var rom = new byte[0x20000];
        var isPaged = layout == StandInRom.Layout.Paged;
        var (text, entry) = isPaged ? (0x14100, 0x10800) : (0x4100, 0x7000);
        foreach (var (name, index) in Names.Select((one, index) => (one.Name, index)))
        {
            if (isPaged && name == "WOZZLE RAMPS")
            {
                // The rest of the names are on the next page.
                text = 0x18100;
            }

            Encoding.ASCII.GetBytes(name).CopyTo(rom, text);
            var near = (text & 0x3FFF) | 0x4000;
            byte[] place = layout switch
            {
                StandInRom.Layout.Paged => [(byte)(text / 0x4000), (byte)(near >> 8), (byte)near],
                StandInRom.Layout.Near => [(byte)near, (byte)(near >> 8), 0x5A, 0x69],
                _ => [0, (byte)(text >> 16), (byte)(text >> 8), (byte)text],
            };
            place.CopyTo(rom, entry + (index * place.Length));
            text += name.Length + 1;
        }

        if (isPaged && unused > 0)
        {
            "TEST THE WOZZLE"u8.CopyTo(rom.AsSpan(text));
            for (var index = Names.Count; index < Names.Count + unused; index++)
            {
                byte[] place = [(byte)(text / 0x4000), (byte)(((text >> 8) & 0x3F) | 0x40), (byte)text];
                place.CopyTo(rom, entry + (index * place.Length));
            }
        }

        return rom;
    }
}
