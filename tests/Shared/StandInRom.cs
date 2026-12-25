using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine that describes its settings in its own ROM, the way one family of machines does: a table of
/// places and limits in the program ROM, and the names and words in the display ROM, in the same order.
/// </summary>
public static class StandInRom
{
    public const string Rom = "wzzl_200";
    private const int Start = 0x1E00, Length = 0x40, Check = 0x1FD0;

    /// <summary>How the display ROM keeps the places of its names.</summary>
    public enum Layout
    {
        Paged,
        Near,
        Wide,
    }

    public const string Platform = """{ "endian": "big", "memory_layout": [ { "address": 0, "size": 8192, "type": "nvram" } ] }""";
    public const string Map = """
        { "_fileformat": 0.9, "_metadata": { "platform": "whitestar",
          "validation": { "checksum": [ { "label": "Adjustments", "start": "0x1E00", "end": "0x1E3F", "checksum": "0x1FD0", "complement": false } ] } } }
        """;

    /// <summary>Name, place, kind, lowest and highest value as the ROM writes them, the number of its word list, and what the factory put there.</summary>
    private static readonly (string Name, int At, byte Kind, byte Low, byte High, byte List, byte[] Factory)[] Settings =
    [
        ("REPLAY/MANUAL", 0x01, 0x0C, 0x00, 0x50, 0, [0x10]),
        ("REPLAY LEVELS", 0x02, 0x0C, 0x00, 0x04, 0, [0x01]),
        ("REPLAY AWARD", 0x03, 0x0C, 0x00, 0x03, 8, [0x02]),
        ("GAME DIFFICULTY", 0x04, 0x0C, 0x00, 0x04, 2, [0x02]),
        ("AUDITS RESET", 0x05, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("RESTORE HISCORES", 0x06, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("MATCH PERCENT", 0x07, 0x0C, 0x00, 0x11, 0, [0x08]),
        ("BALLS PER GAME", 0x08, 0x0C, 0x02, 0x05, 0, [0x03]),
        ("TILT WARNINGS", 0x09, 0x2C, 0x00, 0x03, 0, [0x01]),
        ("REPLAY BOOST", 0x0A, 0x0C, 0x00, 0x01, 5, [0x01]),
        ("CREDIT LIMIT", 0x0B, 0x0C, 0x04, 0x50, 0, [0x30]),
        ("HIGH SCORE #4 AWARDS", 0x0C, 0x0C, 0x00, 0x01, 0, [0x01]),
        ("DEFAULT HIGH SCORE #1", 0x0D, 0x2F, 0x24, 0x99, 0, [0x02, 0x50, 0x00, 0x00, 0x00]),
        ("DEFAULT HIGH SCORE #2", 0x12, 0x2F, 0x21, 0x99, 0, [0x02, 0x00, 0x00, 0x00, 0x00]),
        ("HSTD RESET COUNT", 0x17, 0x0D, 0x00, 0x99, 0, [0x20, 0x00]),
        ("FREE PLAY", 0x19, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("CUSTOM MESSAGE", 0x1A, 0x0C, 0x00, 0x02, 1, [0x01]),
        ("ATTRACT MODE MUSIC", 0x1B, 0x0C, 0x00, 0x01, 1, [0x01]),
        ("TIMED PLUNGER", 0x1C, 0x4C, 0x15, 0x60, 0, [0x00]),
        ("KNOCKER VOLUME", 0x1D, 0x0C, 0x00, 0x02, 9, [0x02]),
        ("LOCATION ID", 0x1E, 0x2D, 0x00, 0x00, 0, [0x00, 0x00]),
    ];

    /// <summary>The game's own settings, which come after places left empty in the list of names and lie past what the sum covers.</summary>
    private static readonly (string Name, int At, byte Kind, byte Low, byte High, byte List, byte[] Factory)[] Own =
    [
        ("WOZZLE CRITERION", 0x80, 0x0C, 0x00, 0x04, 2, [0x03]),
        ("WOZZLE EB MEMORY", 0x81, 0x0C, 0x00, 0x01, 5, [0x01]),
        ("WOZZLE HITS", 0x82, 0x0C, 0x01, 0x20, 0, [0x05]),
    ];

    private static readonly string[][] Lists =
    [
        ["OFF", "ON", "CHANGE"],
        ["EXTRA EASY", "EASY", "MODERATE", "HARD", "EXTRA HARD"],
        ["NONE", "EXTRA BALL", "CREDIT", "SPECIAL"],
    ];

    public static byte[] Memory(params (int At, byte Value)[] changes)
    {
        var data = new byte[0x2000 + 46];
        foreach (var setting in Settings.Concat(Own))
        {
            setting.Factory.CopyTo(data, Start + setting.At);
        }

        foreach (var (at, value) in changes)
        {
            data[Start + at] = value;
        }

        data[Check] = Sum(data);
        return data;
    }

    public static byte Sum(byte[] memory) => (byte)memory.AsSpan(Start, Length).ToArray().Sum(value => value);

    public static byte StoredSum(byte[] memory) => memory[Check];

    /// <summary>Writes the machine's map into a stand-in install and its ROM archive beside a table.</summary>
    public static void Write(string program, string tableFolder, Layout layout = Layout.Paged, Action<Dictionary<string, byte[]>>? change = null)
    {
        var maps = Path.Combine(Path.GetDirectoryName(program)!, "plugins", "pinmame", "memmaps");
        Directory.CreateDirectory(Path.Combine(maps, "platforms"));
        File.WriteAllText(Path.Combine(maps, "index.json"), $$"""{ "{{Rom}}": "rom.map.json" }""");
        File.WriteAllText(Path.Combine(maps, "rom.map.json"), Map);
        File.WriteAllText(Path.Combine(maps, "platforms", "whitestar.json"), Platform);

        var files = new Dictionary<string, byte[]> { ["cpu.bin"] = Program(longRows: layout == Layout.Near) };
        var display = Display(layout);
        if (layout == Layout.Wide)
        {
            // Every other byte is in another chip.
            files["display0.bin"] = Half(display, 0);
            files["display1.bin"] = Half(display, 1);
        }
        else
        {
            files["display.bin"] = display;
        }

        change?.Invoke(files);
        var folder = Directory.CreateDirectory(Path.Combine(tableFolder, "pinmame", "roms")).FullName;
        File.Delete(Path.Combine(folder, Rom + ".zip"));
        using var zip = ZipFile.Open(Path.Combine(folder, Rom + ".zip"), ZipArchiveMode.Create);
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

    private static byte[] Program(bool longRows)
    {
        var rom = new byte[0x10000];
        rom.AsSpan().Fill(0xFF);
        Memory().AsSpan(Start, Length).CopyTo(rom.AsSpan(0x5123));
        var at = 0x6200;

        // Rows of the machine's books come first, and are written another way.
        foreach (var row in new byte[][] { [0x03, 0x1B, 0xD8, 0x00, 0x00], [0x03, 0x1B, 0xDC, 0x00, 0x00] })
        {
            at += Put(rom, at, longRows ? [0, .. row] : row);
        }

        foreach (var setting in Settings.Concat(Own))
        {
            byte[] row = [setting.Kind, 0x1E, (byte)setting.At, setting.Low, setting.High];
            at += Put(rom, at, longRows ? [setting.List, .. row] : row);
        }

        Put(rom, at, longRows ? [0, 0x9F, 0x77, 0x1E, 0x00, 0x00] : [0x9F, 0x77, 0x1E, 0x00, 0x00]);
        return rom;
    }

    private static int Put(byte[] rom, int at, byte[] data)
    {
        data.CopyTo(rom, at);
        return data.Length;
    }

    private static byte[] Display(Layout layout)
    {
        var rom = new byte[0x20000];
        var page = layout == Layout.Paged ? 0x14000 : 0x4000;
        var text = page + 0x100;
        int Say(string words)
        {
            var at = text;
            text += Put(rom, at, [.. Encoding.ASCII.GetBytes(words), 0]);
            return at;
        }

        var names = new List<string> { "BOOKS ONE", "BOOKS TWO" };
        names.AddRange(Settings.Select(setting => setting.Name));
        names.AddRange(["ADJ. NOT DEFINED", "REQUEST INSTALLED"]);
        names.AddRange(Own.Select(setting => setting.Name));
        names.AddRange(["PRINTER INTERFACE", "PROPRIETARY", "PROPRIETARY"]);
        rom[text - 1] = 0;
        var places = names.Select(Say).ToList();
        var entry = layout == Layout.Paged ? 0x10800 : page + 0x3000;
        foreach (var place in places)
        {
            var near = (place & 0x3FFF) | 0x4000;
            entry += Put(rom, entry, layout switch
            {
                Layout.Paged => [(byte)(near >> 8), (byte)near, (byte)(place / 0x4000)],
                Layout.Near => [(byte)near, (byte)(near >> 8), 0x5A, 0x69],
                _ => [0, (byte)(place >> 16), (byte)(place >> 8), (byte)place],
            });
        }

        foreach (var list in Lists)
        {
            text += text & 1;
            var (at, pointer) = (text, layout == Layout.Wide ? 4 : 2);
            var count = list.Length + (layout == Layout.Near ? 1 : 0);
            text += (count * pointer) + (layout == Layout.Wide ? 0 : 1);
            var words = list.Select(Say).ToList();
            if (layout == Layout.Near)
            {
                words.Add(words[0]);
            }

            if (layout != Layout.Wide)
            {
                rom[at++] = (byte)count;
            }

            foreach (var word in words)
            {
                var near = (word & 0x3FFF) | 0x4000;
                at += Put(rom, at, layout switch
                {
                    Layout.Paged => [(byte)(near >> 8), (byte)near],
                    Layout.Near => [(byte)near, (byte)(near >> 8)],
                    _ => [0, (byte)(word >> 16), (byte)(word >> 8), (byte)word],
                });
            }
        }

        return rom;
    }
}
