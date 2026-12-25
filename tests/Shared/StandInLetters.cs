using System.IO.Compression;
using System.Text;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine whose displays show letters only. It has no display ROM: its program is on two chips, with
/// words in cells of eight letters, numbered word lists, and a settings table whose rows name their settings.
/// </summary>
public static class StandInLetters
{
    public const string Rom = "wzzl_100";
    private const int Start = 0x1E00, Length = 0x40, Check = 0x1FD0, Table = 0xA000, ListTable = 0x6000;

    /// <summary>The two halves of the name, place, kind, limits as the ROM writes them, word list, and the factory's value. An underscore is a letter with its period.</summary>
    private static readonly (string Left, string Right, int At, byte Kind, byte Low, byte High, byte List, byte[] Factory)[] Settings =
    [
        ("BOOKS", "ONE", 0x100, 0x03, 0, 0, 0, []),
        ("REPLAY", "MANUAL", 0x01, 0x0C, 0x00, 0x50, 0, [0x10]),
        ("START", "REPLAY", 0x11, 0x17, 0x10, 0x99, 0, [0x04, 0x00, 0x00, 0x00]),
        ("LEVELS", "REPLAY", 0x15, 0x0C, 0x00, 0x04, 0, [0x01]),
        ("GAME", "AWARDS", 0x16, 0x0C, 0x00, 0x03, 7, [0x02]),
        ("LIMIT", "EX_ BALL", 0x17, 0x0C, 0x00, 0x09, 0, [0x03]),
        ("GAME", "RULES", 0x18, 0x0C, 0x00, 0x04, 2, [0x02]),
        ("COIN", "RESET", 0x19, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("AUDITS", "RESET", 0x1A, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("EXPAND", "ADJUSTS", 0x1B, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("MATCH", "PERCENT", 0x03, 0x0C, 0x00, 0x11, 0, [0x08]),
        ("BALLS /", "GAME", 0x0D, 0x0C, 0x02, 0x05, 0, [0x03]),
        ("WARNING", "TILT", 0x0E, 0x0C, 0x00, 0x03, 0, [0x01]),
        ("BUY IN", "ALLOWED", 0x1C, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("CREDITS", "LIMIT", 0x0F, 0x0C, 0x04, 0x50, 0, [0x30]),
        ("SCORES", "HIGHEST", 0x0B, 0x0C, 0x00, 0x01, 5, [0x01]),
        ("TODAYS 1", "AWARDS", 0x06, 0x0C, 0x00, 0x03, 0, [0x01]),
        ("BACK UP", "W RECORD", 0x1D, 0x17, 0x40, 0x99, 0, [0x07, 0x50, 0x00, 0x00]),
        ("CLEAN GA", "ME EVERY", 0x37, 0x0D, 0x00, 0x20, 0, [0x15, 0x00]),
        ("FREE", "PLAY", 0x04, 0x0C, 0x00, 0x01, 5, [0x00]),
        ("MESSAGE", "CUSTOM", 0x3E, 0x0C, 0x00, 0x02, 1, [0x01]),
        ("ATTRACT", "MUSIC", 0x02, 0x0C, 0x00, 0x01, 1, [0x01]),
        ("WOZZLE", ")ANCE", 0x64, 0x0C, 0x05, 0x30, 0, [0x12]),
        ("WOZZLE", "HATCH", 0x65, 0x0C, 0x00, 0x01, 9, [0x01]),
        ("WOZZLE", "PIT", 0x66, 0x9F, 0x00, 0x01, 0, [0x00]),
    ];

    private static readonly string[][] Lists =
    [
        ["OFF", "ON", "CHANGE"], ["EX_ HARD", "HARD", "FACTORY", "EASY", "EX_ EASY"], ["USA 1", "USA 2"], ["OFF", "OFTEN", "ON"], ["NO", "YES"],
        ["ENGLISH", "GERMAN"], ["NONE", "TICKET", "CREDIT", "SPECIAL"], ["HARD", "EASY"],
    ];

    public static byte[] Memory(params (int At, byte Value)[] changes)
    {
        var data = new byte[0x2000 + 46];
        foreach (var setting in Settings)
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
    public static void Write(string program, string tableFolder, Action<byte[]>? change = null)
    {
        var maps = Path.Combine(Path.GetDirectoryName(program)!, "plugins", "pinmame", "memmaps");
        Directory.CreateDirectory(Path.Combine(maps, "platforms"));
        File.WriteAllText(Path.Combine(maps, "index.json"), $$"""{ "{{Rom}}": "rom.map.json" }""");
        File.WriteAllText(Path.Combine(maps, "rom.map.json"), StandInRom.Map);
        File.WriteAllText(Path.Combine(maps, "platforms", "whitestar.json"), StandInRom.Platform);

        var rom = Program();
        change?.Invoke(rom);
        var folder = Directory.CreateDirectory(Path.Combine(tableFolder, "pinmame", "roms")).FullName;
        File.Delete(Path.Combine(folder, Rom + ".zip"));
        using var zip = ZipFile.Open(Path.Combine(folder, Rom + ".zip"), ZipArchiveMode.Create);
        foreach (var (name, data) in new[] { ("sound.bin", new byte[0x8000]), ("low.bin", rom[0x4000..0x8000]), ("high.bin", rom[0x8000..]) })
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(data);
        }
    }

    /// <summary>The program as the processor sees it. The first half of the first chip's half is empty.</summary>
    private static byte[] Program()
    {
        var rom = new byte[0x10000];
        rom.AsSpan(0x4000).Fill(0xFF);
        Memory().AsSpan(Start, Length).CopyTo(rom.AsSpan(0xB123));
        var text = 0x7000;
        int Say(string words)
        {
            var (at, end) = (text, text + 8);
            foreach (var letter in words)
            {
                if (letter == '_')
                {
                    // The period belongs to the letter before it.
                    rom[text - 1] += 0x40;
                    continue;
                }

                rom[text++] = (byte)letter;
            }

            rom.AsSpan(text, end - text).Fill((byte)' ');
            text = end;
            return at;
        }

        void Word(int at, int value) => (rom[at], rom[at + 1]) = ((byte)(value >> 8), (byte)value);
        var list = 0x6100;
        for (var index = 0; index < Lists.Length; index++)
        {
            Word(ListTable + (2 * index), list);
            foreach (var word in Lists[index])
            {
                Word(list, Say(word));
                list += 2;
            }
        }

        // The ninth list is not in this ROM.
        Word(ListTable + (2 * Lists.Length), 0xFF00);
        var row = Table;
        foreach (var setting in Settings)
        {
            (rom[row], rom[row + 1], rom[row + 4], rom[row + 5]) = (setting.List, setting.Kind, setting.Low, setting.High);
            Word(row + 2, Start + setting.At);
            Word(row + 6, Say(setting.Left));
            Word(row + 8, Say(setting.Right));
            row += 10;
        }

        return rom;
    }

    /// <summary>Where a setting's row is in the program, to spoil it.</summary>
    public static int RowOf(string left) => Table + (10 * Array.FindIndex(Settings, setting => setting.Left == left));
}
