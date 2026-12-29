using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VpxStudio.Core.Firmware;

/// <summary>One of the settings in a Gottlieb System 3 machine's menu, with everything the menu lets it be.</summary>
/// <param name="Number">Its number in the menu.</param>
/// <param name="Address">Where the machine keeps it.</param>
/// <param name="Label">What the menu calls it.</param>
/// <param name="Value">What it is set to, as stored.</param>
/// <param name="Choices">What it can be set to, in the menu's words. Empty for a score, which is typed in, in millions.</param>
internal sealed record MenuSetting(int Number, int Address, string Label, int Value, IReadOnlyList<(int Value, string Text)> Choices)
{
    /// <summary>What the maker set it to, when that is known.</summary>
    public int? Factory { get; init; }

    /// <summary>True for a setting that belongs to this one game: those come after the one for how hard it is.</summary>
    public bool IsOwn { get; init; }

    public bool IsScore => Choices.Count == 0;
}

/// <summary>
/// The settings menu of a Gottlieb System 3 machine, used without starting the machine. It finds out what each
/// setting can be and makes changes the way the menu does, on a copy of the saved memory, so that whatever
/// belongs to a setting changes along with it. The ROM is only read, and nothing from it is kept.
/// </summary>
internal sealed class GottliebMenu
{
    internal const int RomSize = 0x10000;
    private const int MostEntries = 0x2000;
    private const int MostSteps = 128;
    private const long MostBytes = 16 * 1024 * 1024;

    /// <summary>Where the menu keeps the number of the setting on the display, and where that setting is.</summary>
    private const int NumberAt = 0x0209, PointerAt = 0x17;

    /// <summary>A score is kept in millions, in the second and third byte of its place.</summary>
    public const long ScoreUnit = 1_000_000;

    /// <summary>What begins each instruction to the display board, and what asks for a word.</summary>
    private const byte Instruction = 0xBB;

    private readonly Cpu65C02 _machine;
    private readonly Words _words;
    private readonly int _step, _stepDone, _show, _up, _down, _emit, _wait, _page;
    private readonly int[] _copies;

    /// <summary>How long one copy of the settings is: the copies lie side by side.</summary>
    private readonly int _size;
    private byte[] _memory;

    private GottliebMenu(byte[] rom, Words words, byte[] memory, int step, int stepDone, int show, int up, int down, int emit, int wait, int page, int[] copies)
    {
        _machine = new Cpu65C02(rom);
        _words = words;
        _memory = memory;
        (_step, _stepDone, _show, _up, _down, _emit, _wait, _page, _copies) = (step, stepDone, show, up, down, emit, wait, page, copies);
        _size = Math.Min(0x100, copies.Order().Zip(copies.Order().Skip(1), (one, next) => next - one).Min());
        Settings = WithFactory(rom, ReadSettings());
    }

    /// <summary>
    /// Adds what the maker set each setting to. The ROM has that for a few countries, laid out as the memory is: the
    /// one most of the settings still agree with is meant. Scores, names and what a price is made of are left out of the comparison.
    /// </summary>
    private List<MenuSetting> WithFactory(byte[] rom, List<MenuSetting> settings)
    {
        var compared = settings.Where(setting => !setting.IsScore).Select(setting => (Offset: setting.Address - _page, Value: (byte)setting.Value)).ToList();
        var most = compared.Count / 3;
        int? at = null;
        for (var start = 0; compared.Count > 0 && start + _size <= rom.Length; start++)
        {
            var differ = 0;
            foreach (var (offset, value) in compared)
            {
                if (rom[start + offset] != value && ++differ > most)
                {
                    break;
                }
            }

            if (differ <= most)
            {
                (at, most) = (start, differ - 1);
                if (differ == 0)
                {
                    break;
                }
            }
        }

        var difficulty = settings.Find(setting => setting.Label == "GAME DIFFICULTY")?.Number ?? int.MaxValue;
        return settings.ConvertAll(setting => setting with
        {
            Factory = at is not { } from ? null : setting.IsScore ? Score(rom, from + setting.Address - _page) : rom[from + setting.Address - _page],
            IsOwn = setting.Number > difficulty,
        });
    }

    public IReadOnlyList<MenuSetting> Settings { get; }

    /// <summary>The memory with every change made so far.</summary>
    public ReadOnlySpan<byte> Memory => _memory;

    /// <summary>The menu of the machine a ROM archive is for, or null when it is of another kind or cannot be made sense of.</summary>
    /// <param name="archive">The ROM's archive.</param>
    /// <param name="memory">The machine's saved memory, without what the emulator adds to it.</param>
    public static GottliebMenu? Read(string archive, ReadOnlySpan<byte> memory)
    {
        if (memory.Length != 0x2000)
        {
            return null;
        }

        var files = Files(archive);
        if (Only(files.Where(file => file.Data.Length == RomSize && IsMenu(file.Data))) is not { } rom || Only(files.Where(file => Words.Find(file.Data) is not null)) is not { } display)
        {
            return null;
        }

        // The step to the next setting begins with a look at whether this is number 9, the prices, and ends by counting on.
        var step = rom.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xAE, 0x09, 0x02, 0xE0, 0x09, 0xD0]);
        var counts = rom.AsSpan(step).IndexOf((ReadOnlySpan<byte>)[0x85, PointerAt, 0xEE, 0x09, 0x02]);

        // The settings are in the page the menu puts in the high byte of their place just before that.
        var page = rom.AsSpan(Math.Max(0, step - 0x40), Math.Min(step, 0x40)).LastIndexOf((ReadOnlySpan<byte>)[0x85, PointerAt + 1]);
        var tables = Tables(rom);
        if (counts < 0 || page < 2 || tables.Count != 3)
        {
            return null;
        }

        var pageNumber = rom[step - Math.Min(step, 0x40) + page - 1];
        var copies = Copies(rom, pageNumber << 8);
        var emit = MostCalledWith(rom, null, Instruction);
        var wait = MostCalledWith(rom, emit, 0x30, 0x40);
        if (copies is null || emit is null || wait is null)
        {
            return null;
        }

        var menu = new GottliebMenu(rom, Words.Find(display)!, memory.ToArray(), step, step + counts + 5, tables[0], tables[1], tables[2], emit.Value, wait.Value, pageNumber << 8, copies);
        return menu.Settings.Count >= 10 ? menu : null;
    }

    /// <summary>Changes a setting the way the menu does, with whatever the machine changes along with it. False when the menu doesn't get there.</summary>
    public bool Change(MenuSetting setting, int value)
    {
        var before = _memory;
        if (setting.IsScore)
        {
            if (value is < 1 or > 9999)
            {
                return false;
            }

            var digits = Convert.ToInt32(value.ToString(System.Globalization.CultureInfo.InvariantCulture), 16);
            _memory = (byte[])_memory.Clone();
            foreach (var copy in _copies)
            {
                BinaryPrimitives.WriteUInt16BigEndian(_memory.AsSpan(copy + setting.Address - _page + 1), (ushort)digits);
            }

            return true;
        }

        foreach (var routine in new[] { _up, _down })
        {
            for (var step = 0; step < MostSteps; step++)
            {
                if (_memory[setting.Address] == value)
                {
                    return true;
                }

                if (Press(routine, setting.Number, setting.Address) is not { } after || after[setting.Address] == _memory[setting.Address])
                {
                    break;
                }

                _memory = after;
            }

            _memory = before;
        }

        return false;
    }

    /// <summary>What a setting is now, after the changes made so far.</summary>
    public int? ValueOf(MenuSetting setting) => setting.IsScore ? Score(_memory, setting.Address) : _memory[setting.Address];

    private List<MenuSetting> ReadSettings()
    {
        var settings = new List<MenuSetting>();

        // The machine compares the copies at power-up and goes by the majority: it is only certain what it will do when they agree.
        for (var (number, address) = (0, _page); Next(number, address) is { } next && next.Number > number && next.Number <= MostSteps; (number, address) = next)
        {
            if (next.Address < _page || next.Address >= _page + _size)
            {
                return [];
            }

            if (_copies.Any(copy => _memory[copy + next.Address - _page] != _memory[next.Address]))
            {
                return [];
            }

            if (_words.Name(next.Number) is { } label && Setting(next.Number, next.Address, label) is { } setting)
            {
                settings.Add(setting);
            }
        }

        return settings;
    }

    private MenuSetting? Setting(int number, int address, string label)
    {
        var value = _memory[address];
        var shown = Show(number, address, _memory);
        if (shown is null)
        {
            return null;
        }

        if (_words.Text(shown, value) is not { } text)
        {
            return ScoreAt(number, address) is { } score ? new MenuSetting(number, address, label, score, []) : null;
        }

        // Down to where the menu stops, or comes back to where it began, then up from there.
        var memory = _memory;
        var seen = new HashSet<int> { value };
        for (var step = 0; step < MostSteps && Press(_down, number, address, memory) is { } after && seen.Add(after[address]); step++)
        {
            memory = after;
        }

        var choices = new List<(int, string)>();
        seen = [];
        while (memory is not null && seen.Add(memory[address]))
        {
            if (seen.Count > MostSteps || Show(number, address, memory) is not { } display || _words.Text(display, memory[address]) is not { } word)
            {
                return null;
            }

            if (word != "CUSTOM" || memory[address] == value)
            {
                // Prices of one's own are set further on in the menu, which only then shows where.
                choices.Add((memory[address], word));
            }

            memory = Press(_up, number, address, memory);
        }

        return choices.Count > 1 && choices.Any(choice => choice.Item1 == value) && text.Length > 0 ? new MenuSetting(number, address, label, value, choices) : null;
    }

    /// <summary>A score to win something at, in millions. Null for anything else, and for the scores to beat, which are the players' own.</summary>
    private int? ScoreAt(int number, int address)
    {
        if (number > 3 || address + 2 >= _page + _size)
        {
            return null;
        }

        return Score(_memory, address) is > 0 and < 9999 and var now && Press(_up, number, address) is { } after && Score(after, address) == now + 1 ? now : null;
    }

    private static int? Score(byte[] memory, int address) => Digits(memory[address + 1]) is { } high && Digits(memory[address + 2]) is { } low ? (high * 100) + low : null;

    private static int? Digits(byte value) => (value >> 4) < 10 && (value & 15) < 10 ? ((value >> 4) * 10) + (value & 15) : null;

    /// <summary>The setting after one in the menu, which leaves out those that don't matter as the machine is set. Null when the menu starts over.</summary>
    private (int Number, int Address)? Next(int number, int address)
    {
        Prepare(_memory, number, address);
        if (!_machine.Run(_step, _stepDone, target => target == _wait ? CallAction.Stop : CallAction.Enter))
        {
            return null;
        }

        return (_machine.Memory[NumberAt], BinaryPrimitives.ReadUInt16LittleEndian(_machine.Memory[PointerAt..]));
    }

    /// <summary>What the machine sends to its display to show a setting.</summary>
    private byte[]? Show(int number, int address, byte[] memory)
    {
        var sent = new List<byte>();
        return Do(_show, number, address, memory, sent) ? sent.ToArray() : null;
    }

    /// <summary>The memory after one press of a flipper button, or null when the routine cannot be followed.</summary>
    private byte[]? Press(int table, int number, int address, byte[]? memory = null)
    {
        memory ??= _memory;
        if (!Do(table, number, address, memory, []))
        {
            return null;
        }

        // Only the settings and their copies count: the rest is the menu's own notes.
        var after = (byte[])memory.Clone();
        foreach (var copy in _copies)
        {
            _machine.Memory.Slice(copy, _size).CopyTo(after.AsSpan(copy));
        }

        return after;
    }

    private bool Do(int table, int number, int address, byte[] memory, List<byte> sent)
    {
        Prepare(memory, number, address);
        var routine = BinaryPrimitives.ReadUInt16LittleEndian(_machine.Rom(table + ((number - 1) * 2), 2));
        return _machine.Run(routine, -1, target =>
        {
            if (target == _wait)
            {
                return CallAction.Stop;
            }

            if (target != _emit)
            {
                return CallAction.Enter;
            }

            sent.Add(_machine.A);
            return CallAction.Skip;
        });
    }

    private void Prepare(byte[] memory, int number, int address)
    {
        memory.CopyTo(_machine.Memory);
        _machine.Memory[NumberAt] = (byte)number;
        BinaryPrimitives.WriteUInt16LittleEndian(_machine.Memory[PointerAt..], (ushort)address);
    }

    private static bool IsMenu(byte[] rom) =>
        rom.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xAE, 0x09, 0x02, 0xE0, 0x09, 0xD0]) >= 0x4000 && Tables(rom).Count == 3;

    /// <summary>
    /// The lists of routines, one for each setting: to show it, to step it up, and to step it down. They follow
    /// each other in the ROM, with the Start button's between the first two.
    /// </summary>
    private static List<int> Tables(byte[] rom)
    {
        var tables = new List<int>();
        ReadOnlySpan<byte> jump = [0x3A, 0x0A, 0xAA, 0x7C];
        for (var at = 0x4000; at + 6 <= rom.Length && rom.AsSpan(at).IndexOf(jump) is >= 0 and var ahead; at += ahead + 1)
        {
            if (at + ahead + 6 <= rom.Length)
            {
                tables.Add(BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + ahead + 4)));
            }
        }

        if (tables.Count != 3)
        {
            return [];
        }

        var length = tables[2] - tables[1];
        if (length is <= 0 or >= 0x100 || tables[1] - tables[0] != length)
        {
            return [];
        }

        // The first list can be a few entries shorter than the others. A jump through it tells where it begins.
        for (var at = 0x4000; at + 3 <= rom.Length; at++)
        {
            if (rom[at] == 0x7C && BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + 1)) is var show && show < tables[0] && show >= tables[0] - length)
            {
                return [show, tables[1], tables[2]];
            }
        }

        return [];
    }

    /// <summary>Where the three copies of the settings begin: the routine that stores one writes them all.</summary>
    private static int[]? Copies(byte[] rom, int page)
    {
        for (var at = 0x4000; at + 10 <= rom.Length; at++)
        {
            if (rom[at] == 0x9D && rom[at + 3] == 0x9D && rom[at + 6] == 0x9D && rom[at + 9] == 0x60)
            {
                int[] copies = [.. new[] { 1, 4, 7 }.Select(offset => (int)BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + offset)))];
                if (copies.Contains(page) && copies.Distinct().Count() == 3 && copies.All(copy => copy is >= 0x400 and <= 0x1F00))
                {
                    return copies;
                }
            }
        }

        return null;
    }

    /// <summary>The routine that is called most often with one of some values, leaving out one that is known already.</summary>
    private static int? MostCalledWith(byte[] rom, int? known, params ReadOnlySpan<byte> values)
    {
        var calls = new Dictionary<int, int>();
        for (var at = 0x4000; at + 5 <= rom.Length; at++)
        {
            if (rom[at] == 0xA9 && rom[at + 2] == 0x20 && values.Contains(rom[at + 1]) && BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + 3)) is var target && target != known)
            {
                calls[target] = calls.GetValueOrDefault(target) + 1;
            }
        }

        return calls.Count == 0 ? null : calls.MaxBy(call => call.Value).Key;
    }

    /// <summary>The one file that fits. Archives that hold several versions keep the others in folders of their own.</summary>
    private static byte[]? Only(IEnumerable<(string Name, byte[] Data)> files)
    {
        var fitting = files.ToList();
        var outside = fitting.Where(file => !file.Name.Contains('/') && !file.Name.Contains('\\')).ToList();
        return (outside.Count > 0 ? outside : fitting) is [{ Data: var data }] ? data : null;
    }

    internal static List<(string Name, byte[] Data)> Files(string archive)
    {
        var files = new List<(string, byte[])>();
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        foreach (var entry in zip.Entries.Where(entry => entry.Length is >= RomSize and <= 0x100000))
        {
            // An archive can claim any size: what is read is limited, whatever it says.
            total += entry.Length;
            if (total > MostBytes)
            {
                break;
            }

            var data = new byte[entry.Length];
            using var stream = entry.Open();
            if (stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) == data.Length)
            {
                files.Add((entry.FullName, data));
            }
        }

        return files;
    }

    /// <summary>
    /// The texts in a display ROM. A list has eight bytes for each: its number and the group it belongs to, its
    /// place within a 16 KB page, the page, and its length. A text is kept in up to three languages, English first.
    /// </summary>
    internal sealed class Words
    {
        private readonly Dictionary<(int Group, int Number), string> _texts;
        private readonly int _names, _choices, _prices;

        private Words(Dictionary<(int, int), string> texts, int names, int choices, int prices) =>
            (_texts, _names, _choices, _prices) = (texts, names, choices, prices);

        public static Words? Find(byte[] rom)
        {
            var name = rom.AsSpan().IndexOf("BALLS PER GAME\0"u8) - 3;
            if (name < 0)
            {
                return null;
            }

            // The list is found by its entry for a name every one of these machines has.
            var (place, page) = ((name & 0x3FFF) | 0x4000, name >> 14);
            for (var at = 2; at + 6 <= Math.Min(rom.Length, 0x8000); at++)
            {
                if (rom[at] == (byte)place && rom[at + 1] == place >> 8 && rom[at + 2] == page && rom[at + 3] == 0
                    && Read(rom, at - 2) is { } words)
                {
                    return words;
                }
            }

            return null;
        }

        private static Words? Read(byte[] rom, int entry)
        {
            var texts = new Dictionary<(int, int), string>();
            bool Add(int at)
            {
                if (at < 0 || at + 8 > rom.Length || rom[at + 3] is < 0x40 or > 0x7F || rom[at + 5] != 0 || rom[at + 7] >= 0x40)
                {
                    return false;
                }

                var text = (rom[at + 4] << 14) + (BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + 2)) & 0x3FFF);
                if (text + 4 < rom.Length && rom[text] == 3 && rom.AsSpan(text + 3, Math.Min(40, rom.Length - text - 3)) is var letters && letters.IndexOf((byte)0) is > 0 and var length)
                {
                    texts.TryAdd((rom[at + 1], rom[at]), Letters(letters[..length]));
                }

                return true;
            }

            for (var at = entry; Add(at) && entry - at < MostEntries * 8; at -= 8)
            {
            }

            for (var at = entry + 8; Add(at) && at - entry < MostEntries * 8; at += 8)
            {
            }

            int? Group(int number, string text) => texts.Where(pair => pair.Key.Item2 == number && pair.Value == text).Select(pair => (int?)pair.Key.Item1).FirstOrDefault();
            return Group(2, "OFF") is { } choices && Group(3, "ON") == choices && Group(1, "FIRST REPLAY LEVEL") is { } names && Group(0, "Australia 1") is { } prices
                ? new Words(texts, names, choices, prices)
                : null;
        }

        private static string Letters(ReadOnlySpan<byte> letters)
        {
            var text = new StringBuilder();
            foreach (var letter in letters)
            {
                text.Append(letter switch { 0x9B => '¢', 0x9C => '£', >= 32 and < 127 => (char)letter, _ => ' ' });
            }

            return text.ToString().Trim();
        }

        public string? Name(int number) => _texts.GetValueOrDefault((_names, number));

        /// <summary>The words that are numbered together with a given one, in the order of their numbers. Null when no word is that one.</summary>
        public IReadOnlyList<(int Number, string Text)>? GroupWith(string text)
        {
            var groups = _texts.Where(pair => pair.Value == text).Select(pair => pair.Key.Group).Distinct().ToList();
            return groups is [var group] ? _texts.Where(pair => pair.Key.Group == group).OrderBy(pair => pair.Key.Number).Select(pair => (pair.Key.Number, pair.Value)).ToList() : null;
        }

        /// <summary>What an instruction to the display puts there for a setting: a number, a word, or a country's prices. Null for a score and anything else.</summary>
        public string? Text(byte[] sent, int stored)
        {
            // Clearing the display, or marking a setting as standing for something else now, comes first.
            // The newer machines add how many zeros follow a number: 15 and two zeros are 1,500 games.
            var (what, number, zeros) = sent switch
            {
                [.., Instruction, 0x1E, var count, var more and < 10] => ((byte)0x1E, count, (int)more),
                [.., Instruction, var kind, var shown] => (kind, shown, 0),
                _ => ((byte)0, (byte)0, 0),
            };

            return what switch
            {
                0x1C => _texts.GetValueOrDefault((_choices, number)),
                0x1E when number == stored && Digits((byte)stored) is { } count => (count * Math.Pow(10, zeros)).ToString("N0", System.Globalization.CultureInfo.CurrentCulture),
                0x1F when number == stored => Prices(stored),
                _ => null,
            };
        }

        /// <summary>A country, with what a game costs there when the ROM has that right after it.</summary>
        private string? Prices(int number)
        {
            if (_texts.GetValueOrDefault((_prices, 1)) is not { Length: > 0 } second || !char.IsAsciiDigit(second[0]))
            {
                return _texts.GetValueOrDefault((_prices, number));
            }

            var country = _texts.GetValueOrDefault((_prices, number * 2));
            return country is not null && _texts.GetValueOrDefault((_prices, (number * 2) + 1)) is { Length: > 0 } amounts ? $"{country}: {amounts}" : country;
        }
    }
}
