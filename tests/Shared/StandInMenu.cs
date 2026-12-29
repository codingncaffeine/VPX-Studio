using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace VpxStudio.Tests.Shared;

/// <summary>
/// A made-up machine whose settings menu is code: a routine for each setting to show it, to step it up and to step
/// it down, and one to go to the next setting. The words are in the display ROM. Everything here is written for
/// the tests.
/// </summary>
public static class StandInMenu
{
    public const string Rom = "mnuu_300";
    public const int Page = 0xD00, Credits = 0x16, MemorySize = 0x2000 + 46;

    /// <summary>What kind of thing a setting holds: a score, a word from a list, a number in decimal digits, or a country's prices.</summary>
    private enum Kind
    {
        Score,
        Words,
        Number,
        Hundreds,
        Prices,
    }

    /// <summary>The settings in the menu's order: name, place in the page, kind, first word of its list, lowest and highest value, and what the factory put there.</summary>
    private static readonly (string Name, int At, Kind Kind, byte Word, byte Low, byte High, byte Factory)[] Settings =
    [
        ("FIRST REPLAY LEVEL", 0x00, Kind.Score, 0, 0, 0, 0),
        ("GAME PRICING", 0x08, Kind.Prices, 0, 0, 3, 1),
        ("COIN METER", 0x09, Kind.Words, 2, 0, 1, 0),
        ("BALLS PER GAME", 0x0A, Kind.Number, 0, 1, 5, 3),
        ("TILT WARNINGS", 0x0B, Kind.Number, 0, 0, 3, 2),
        ("GAME MODE", 0x0C, Kind.Words, 10, 0, 2, 0),
        ("GAME PERCENT PAYOUT", 0x0D, Kind.Number, 0, 0, 0x99, 0x24),
        ("FREE PLAY", 0x0E, Kind.Words, 2, 0, 1, 0),
        ("HIGH GAMES RESET", 0x0F, Kind.Hundreds, 0, 0, 0x99, 0x15),
        ("ATTRACT SOUND", 0x10, Kind.Words, 2, 0, 1, 1),
        ("GAME DIFFICULTY", 0x11, Kind.Words, 20, 0, 3, 1),
        ("WOZZLE TIME", 0x12, Kind.Words, 20, 0, 2, 1),
        ("WOZZLE EXTRA BALL", 0x13, Kind.Words, 2, 0, 1, 1),
    ];

    private static readonly Dictionary<(byte Group, byte Number), string> Texts = new()
    {
        [(0x31, 2)] = "OFF", [(0x31, 3)] = "ON",
        [(0x31, 10)] = "REPLAY", [(0x31, 11)] = "ADD A BALL", [(0x31, 12)] = "NOVELTY",
        [(0x31, 20)] = "EASY", [(0x31, 21)] = "MEDIUM", [(0x31, 22)] = "HARD", [(0x31, 23)] = "FINE-TUNE",
        [(0x32, 0)] = "Australia 1", [(0x32, 1)] = "1/3x20\u009B, 2/$1",
        [(0x32, 2)] = "United States", [(0x32, 3)] = "1/50\u009B",
        [(0x32, 4)] = "Universal", [(0x32, 5)] = "1/1 coin",
        [(0x32, 6)] = "CUSTOM", [(0x32, 7)] = "",
    };

    /// <summary>
    /// The machine's bookkeeping list, numbered from 1: the usual counts, then the machine's own. The first is worked
    /// out and kept nowhere, and two of the others share a place that is two counts long.
    /// </summary>
    public static IReadOnlyList<string> Book { get; } =
    [
        "LEFT CHUTE COINS", "TOTAL PLAYS", "BALL TIME", "GAME TIME", "TOTAL EXTRA BALLS", "TOTAL REPLAYS", "TOTAL TILTS", "SERVICE CREDITS", "TOTAL PLAYS PAID",
        "CHUTE 1 COINS (L)", "CHUTE 2 COINS (R)", "NOT USED", "0.0- 24.9M SCORES", "25.0M+ SCORES", "% L OUTLANE DRAINS", "% R OUTLANE DRAINS",
        "WOZZLE ROUNDS", "WOZZLES WON", "MULTIBALLS PLAYED", "JACKPOTS COLLECTED", "SUPER JACKPOTS", "1 WOZZLE", "2 WOZZLES", "3 WOZZLES",
    ];

    /// <summary>Where the counts begin in the machine's memory, and how long they are with the byte that checks them.</summary>
    public const int BookAt = 0x900;
    public static int BookLength => (3 * (Book.Count - 1)) + 1;

    /// <summary>Where the count with a name is kept.</summary>
    public static int BookPlace(string name) => BookAt + BookTable()[Book.ToList().IndexOf(name) - 1];

    private static byte[] BookTable() => [.. Enumerable.Range(0, Book.Count).Select(index => (byte)(3 * (index == 3 ? 2 : index)))];

    /// <summary>Writes the ROM's archive.</summary>
    /// <param name="withBook">Whether the ROM has a bookkeeping list, a table of how far into the counts each entry is, and the routine that uses it.</param>
    /// <param name="withLetters">Whether the list's names are in the program, as on a machine with letters, and not with the display's words.</param>
    public static void WriteArchive(string path, bool withMenu = true, bool withBook = false, bool withLetters = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        var program = withMenu ? Program() : new byte[0x10000];
        if (withBook)
        {
            // The table, then looking a place up in it and clearing it in each of the three copies.
            var (second, third) = (BookAt + (2 * BookLength) - 1, BookAt + (3 * BookLength) - 1);
            BookTable().AsSpan(0, Book.Count - 1).CopyTo(program.AsSpan(0xF000));
            new byte[] { 0xBD, 0x00, 0xF0, 0xAA, 0xA9, 0x00, 0x20, 0x00, 0xF2 }.CopyTo(program, 0xF100);
            new byte[] { 0x9D, BookAt & 0xFF, BookAt >> 8, 0x9D, (byte)second, (byte)(second >> 8), 0x9D, (byte)third, (byte)(third >> 8), 0x60 }.CopyTo(program, 0xF200);
        }

        if (withBook && withLetters)
        {
            // The names one after another, each ended by FF, and the same list in German after them.
            byte[] names = [0x12, 0x34, .. Book.SelectMany(name => Encoding.Latin1.GetBytes(name).Append((byte)0xFF)), .. Encoding.Latin1.GetBytes("MUENZEINWURF LINKS"), 0xFF];
            names.CopyTo(program, 0xE000);
        }

        foreach (var (name, data) in new[] { ("program.bin", program), ("display.bin", Display(withBook && !withLetters)) })
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    /// <summary>Writes the machine's map into a stand-in Visual Pinball install, and an empty file where the emulator's library would be.</summary>
    /// <param name="program">The stand-in program.</param>
    /// <param name="balls">Where the map says the balls for each game are.</param>
    public static void WriteMaps(string program, string balls = "0x0D0A", bool withBook = false)
    {
        var plugin = Path.Combine(Path.GetDirectoryName(program)!, "plugins", "pinmame");
        var folder = Path.Combine(plugin, "memmaps");
        Directory.CreateDirectory(Path.Combine(folder, "maps"));
        Directory.CreateDirectory(Path.Combine(folder, "platforms"));
        File.WriteAllText(Path.Combine(folder, "index.json"), JsonSerializer.Serialize(new Dictionary<string, string> { [Rom] = "maps/menu.map.json" }));
        File.WriteAllText(Path.Combine(folder, "platforms", "gottlieb-system3.json"), """{ "endian": "big", "memory_layout": [ { "address": 0, "size": 8192, "type": "nvram" } ] }""");
        File.WriteAllText(Path.Combine(folder, "maps", "menu.map.json"), """
            { "_fileformat": 0.9, "_metadata": { "platform": "gottlieb-system3"BOOK },
              "game_state": { "ball_count": { "label": "Balls", "encoding": "int", "start": "BALLS" }, "credits": { "label": "Credits", "encoding": "bcd", "start": 22 } } }
            """.Replace("BALLS", balls, StringComparison.Ordinal).Replace("BOOK", withBook
                ? $$""", "validation": { "mirror": [ { "label": "Working Memory", "length": "0x{{BookLength:X}}", "offsets": [ "0x900", "0xA00", "0xB00" ] } ] }"""
                : "", StringComparison.Ordinal));
        foreach (var library in new[] { "libpinmame.so", "pinmame64.dll", "libpinmame.dylib" })
        {
            File.WriteAllBytes(Path.Combine(plugin, library), []);
        }
    }

    public static string Script() => $"LoadVPM \"01560000\", \"gts3.vbs\", 3.02\r\nConst cGameName = \"{Rom}\"\r\n";

    /// <summary>The machine's memory after its first setup: three equal copies of the settings.</summary>
    public static byte[] Memory()
    {
        var data = new byte[MemorySize];
        foreach (var copy in new[] { Page, Page + 0x100, Page + 0x200 })
        {
            Factory().CopyTo(data, copy);
        }

        return data;
    }

    private static byte[] Factory()
    {
        var data = new byte[0x14];
        (data[1], data[2]) = (0x01, 0x50);
        foreach (var setting in Settings.Where(setting => setting.Kind != Kind.Score))
        {
            data[setting.At] = setting.Factory;
        }

        return data;
    }

    /// <summary>The program ROM, put together a routine at a time.</summary>
    private static byte[] Program()
    {
        var rom = new byte[0x10000];
        var at = 0x4000;
        int Put(params byte[] code)
        {
            var start = at;
            code.CopyTo(rom, at);
            at += code.Length;
            return start;
        }

        static byte Low(int address) => (byte)address;
        static byte High(int address) => (byte)(address >> 8);

        // Sending a byte to the display and waiting for a button never return here: the reader answers for them.
        var send = Put(0x4C, 0x00, 0x40);
        var wait = Put(0x4C, 0x03, 0x40);
        var store = Put(0x9D, 0x00, 0x0D, 0x9D, 0x00, 0x0E, 0x9D, 0x00, 0x0F, 0x60);
        var done = Put(0xA9, 0x30, 0x20, Low(wait), High(wait), 0xA9, 0x40, 0x20, Low(wait), High(wait), 0x60);

        // Sends the instruction for a setting's name.
        var name = Put(0xA9, 0xBB, 0x20, Low(send), High(send), 0xA9, 0x21, 0x20, Low(send), High(send), 0xAD, 0x09, 0x02, 0x4C, Low(send), High(send));
        byte[] Send(byte value) => [0xA9, value, 0x20, Low(send), High(send)];

        var shows = new List<int>();
        var ups = new List<int>();
        var downs = new List<int>();
        foreach (var setting in Settings)
        {
            byte[] begin = [0x20, Low(name), High(name), .. Send(0xBB)];
            shows.Add(setting.Kind switch
            {
                Kind.Score => Put([.. begin, .. Send(0x1D), 0xB2, 0x17, 0x4C, Low(send), High(send)]),
                Kind.Words => Put([.. begin, .. Send(0x1C), 0xB2, 0x17, 0x18, 0x69, setting.Word, 0x4C, Low(send), High(send)]),
                Kind.Prices => Put([.. begin, .. Send(0x1F), 0xB2, 0x17, 0x4C, Low(send), High(send)]),
                _ => Put([.. begin, .. Send(0x1E), 0xB2, 0x17, 0x20, Low(send), High(send), 0xA9, (byte)(setting.Kind == Kind.Hundreds ? 2 : 0), 0x4C, Low(send), High(send)]),
            });
            byte[] end = [0xA6, 0x17, 0x20, Low(store), High(store), 0x4C, Low(done), High(done)];
            if (setting.Kind == Kind.Score)
            {
                // A million more or less, in decimal digits, in the third byte.
                ups.Add(Put([0xA0, 0x02, 0xB1, 0x17, 0xF8, 0x18, 0x69, 0x01, 0xD8, 0xA6, 0x17, 0xE8, 0xE8, 0x20, Low(store), High(store), 0x4C, Low(done), High(done)]));
                downs.Add(Put([0xA0, 0x02, 0xB1, 0x17, 0xF8, 0x38, 0xE9, 0x01, 0xD8, 0xA6, 0x17, 0xE8, 0xE8, 0x20, Low(store), High(store), 0x4C, Low(done), High(done)]));
                continue;
            }

            // Stops at the limits. The prize for a replay sets the share of games that win one along with it.
            byte[] along = setting.Name == "GAME MODE" ? [0xA9, 0x00, 0xA2, 0x0D, 0x20, Low(store), High(store)] : [];
            ups.Add(Put([0xB2, 0x17, 0xC9, setting.High, 0xD0, 0x03, 0x4C, Low(done), High(done), 0xF8, 0x18, 0x69, 0x01, 0xD8, 0xA6, 0x17, 0x20, Low(store), High(store), .. along, 0x4C, Low(done), High(done)]));
            downs.Add(Put([0xB2, 0x17, 0xC9, setting.Low, 0xD0, 0x03, 0x4C, Low(done), High(done), 0xF8, 0x38, 0xE9, 0x01, 0xD8, .. end]));
        }

        // The lists of routines, with the Start button's between the first two.
        var number = Numbers();
        var most = number[^1];
        int Table(Func<int, int> routine)
        {
            var start = at;
            for (var index = 1; index <= most; index++)
            {
                var place = Array.IndexOf(number, index);
                Put(place < 0 ? [Low(done), High(done)] : [Low(routine(place)), High(routine(place))]);
            }

            return start;
        }

        var tables = new[] { Table(place => shows[place]), Table(_ => done), Table(place => ups[place]), Table(place => downs[place]) };
        Put(0xAD, 0x09, 0x02, 0x0A, 0xAA, 0x7C, Low(tables[0] - 2), High(tables[0] - 2), 0x7C, Low(tables[0]), High(tables[0]));
        foreach (var table in tables[1..])
        {
            Put(0xAD, 0x09, 0x02, 0x3A, 0x0A, 0xAA, 0x7C, Low(table), High(table));
        }

        // The next setting: the prices' own numbers are passed over, and so is what only counts with "fine-tune".
        var places = at;
        for (var before = 0; before < most; before++)
        {
            Put(Array.IndexOf(number, before + 1) is >= 0 and var place ? (byte)Settings[place].At : (byte)0x07);
        }

        var hidden = number[Array.FindIndex(Settings, setting => setting.Name == "WOZZLE TIME")];
        Put(0xA9, 0x0D, 0x85, 0x18, 0x64, 0x17);
        Put(0xAE, 0x09, 0x02, 0xE0, 0x09, 0xD0, 0x05, 0xA2, 0x11, 0x8E, 0x09, 0x02);
        Put(0xE0, (byte)(hidden - 1), 0xD0, 0x0B, 0xAD, 0x11, 0x0D, 0xC9, 0x03, 0xF0, 0x04, 0xE8, 0x8E, 0x09, 0x02);
        Put(0xE0, (byte)most, 0x90, 0x05, 0x9C, 0x09, 0x02, 0xA2, 0x00);
        Put(0xBD, Low(places), High(places), 0x85, 0x17, 0xEE, 0x09, 0x02, 0x4C, Low(done), High(done));

        Factory().CopyTo(rom, 0xD000);
        return rom;
    }

    /// <summary>Each setting's number in the menu. The prices are always number 9, and what they are made of comes after them.</summary>
    private static int[] Numbers() => Settings.Select((_, index) => index switch { 0 => 1, 1 => 9, _ => 16 + index }).ToArray();

    /// <summary>The display ROM: a list of eight bytes for each text, and the texts in three languages.</summary>
    private static byte[] Display(bool withBook = false)
    {
        var rom = new byte[0x20000];
        var (entry, text) = (0x100, 0x8100);
        var numbers = Numbers();
        var book = withBook ? Book.Select((name, index) => KeyValuePair.Create(((byte)0x35, (byte)(index + 1)), name)) : [];
        foreach (var ((group, number), words) in Texts.Concat(Settings.Select((setting, index) => KeyValuePair.Create(((byte)0x34, (byte)numbers[index]), setting.Name))).Concat(book))
        {
            byte[] record = [3, 0, 0, .. Encoding.Latin1.GetBytes(words), 0, .. "XX"u8, 0, .. "YY"u8, 0];
            record.CopyTo(rom, text);
            byte[] about = [number, group, (byte)text, (byte)((text & 0x3FFF) >> 8 | 0x40), (byte)(text >> 14), 0, (byte)record.Length, 0];
            about.CopyTo(rom, entry);
            entry += 8;
            text += record.Length;
        }

        rom[entry + 7] = 0xFF;
        return rom;
    }
}
