using System.Globalization;
using System.Text.Json;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

/// <summary>Which part of a stored byte counts: machines with 4-bit memory use one half of each.</summary>
public enum Nibble
{
    Both,
    Low,
    High,
}

/// <summary>A run of a machine's battery-backed memory, and where it sits in the file the emulator saves.</summary>
public sealed record SavedRegion(uint Address, int Size, int FileOffset, Nibble Nibble);

/// <summary>A sum over a run of memory that the machine checks at power-up. A run with a wrong sum is thrown away.</summary>
public sealed record MemorySum(uint Start, int Length, uint StoredAt, int StoredBytes, int Bits, bool Complement);

/// <summary>Copies of the same memory that the machine compares with each other at power-up.</summary>
public sealed record MemoryMirror(IReadOnlyList<uint> Starts, int Length);

public enum ValueKind
{
    Choice,
    Number,
}

public enum TimeUnit
{
    None,
    Seconds,
    Minutes,
}

/// <summary>One of a machine's settings as its map describes it: where it is stored, how, and what it may be.</summary>
public sealed record MappedSetting(
    string Group,
    string Label,
    ValueKind Kind,
    uint Start,
    int Length,
    bool Decimal,
    bool BigEndian,
    long? Minimum,
    long? Maximum,
    long Step,
    long? Default,
    long Scale,
    long Offset,
    string Prefix,
    string Suffix,
    TimeUnit Time,
    IReadOnlyList<string> Values,
    IReadOnlyDictionary<long, string> SpecialValues)
{
    /// <summary>
    /// True for a setting read from the machine's own ROM. Some lie outside the memory its sum covers, but the
    /// machine puts them all back to the factory's when that sum is wrong, and keeps them all when it is right.
    /// </summary>
    public bool IsProven { get; init; }
}

/// <summary>Switches on a machine's circuit board that set one thing together. The first switch counts the most.</summary>
public sealed record MappedSwitches(string Label, IReadOnlyList<int> Switches, IReadOnlyList<string> Values);

/// <summary>
/// The map of one machine's saved memory. Visual Pinball ships these maps with its PinMAME plugin: they say
/// where a machine keeps each of its settings, and which sums and copies have to agree for the machine to
/// believe them. The app reads them from the install and carries none of its own.
/// </summary>
public sealed class MemoryMap
{
    /// <summary>The bytes the emulator adds after the memory itself: 40 for moving parts, then 6 for the switches.</summary>
    public const int Trailer = 46;

    private MemoryMap(IReadOnlyList<SavedRegion> regions, IReadOnlyList<MemorySum> sums, IReadOnlyList<MemoryMirror> mirrors,
        IReadOnlyList<MappedSetting> settings, IReadOnlyList<MappedSwitches> switches, string platform, bool bigEndian)
    {
        Regions = regions;
        Sums = sums;
        Mirrors = mirrors;
        Settings = settings;
        Switches = switches;
        Platform = platform;
        BigEndian = bigEndian;
    }

    public IReadOnlyList<SavedRegion> Regions { get; }
    public IReadOnlyList<MemorySum> Sums { get; }
    public IReadOnlyList<MemoryMirror> Mirrors { get; }
    public IReadOnlyList<MappedSetting> Settings { get; private init; }
    public IReadOnlyList<MappedSwitches> Switches { get; }
    public string Platform { get; }
    public bool BigEndian { get; }

    /// <summary>
    /// True for the oldest machines of one family, which believe whatever is in their memory: they keep neither a sum
    /// nor a copy. Their maps cover every setting, so the settings themselves show whether the map fits.
    /// </summary>
    public bool IsUnchecked => Platform == "dataeast" && Sums.Count == 0 && Mirrors.Count == 0 && Settings.Count >= 40;

    /// <summary>Where the machine keeps how many balls a game has, and how many credits there are, when the map says.</summary>
    public uint? BallsAt { get; private init; }
    public uint? CreditsAt { get; private init; }

    /// <summary>Where the machine keeps its scores and what it counts.</summary>
    public MappedPlay Play { get; private init; } = MappedPlay.None;

    /// <summary>The parts of the whole memory, saved or not, where only half of each byte is used.</summary>
    internal IReadOnlyList<SavedRegion> Halves { get; private init; } = [];

    /// <summary>The same map with settings found another way.</summary>
    public MemoryMap With(IReadOnlyList<MappedSetting> settings) => new(Regions, Sums, Mirrors, settings, Switches, Platform, BigEndian) { BallsAt = BallsAt, CreditsAt = CreditsAt, Play = Play, Halves = Halves };

    /// <summary>
    /// The map for a ROM of a table. Some maps leave out what the machine counts. Then it is known for that machine, or
    /// it is read from the ROM itself, which is beside the table.
    /// </summary>
    public static MemoryMap? For(string? program, LocalTable table, string rom)
    {
        var map = Load(program, rom) ?? KnownMachines.Of(program, rom);
        if (map is { Play.Counters.Count: 0 } && KnownCounters.Of(rom) is { Count: > 0 } known)
        {
            return map.With(known);
        }

        if (map is not null && (map.Play.Counters.Count > 0 || !(RomSettings.CanRead(map.Platform) || RomRecords.CanRead(map.Platform) || GottliebBook.CanRead(map.Platform))))
        {
            return map;
        }

        try
        {
            var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
            if (map is null)
            {
                return File.Exists(archive) && ProgramRecords.Program(archive) is { } game && ProgramRecords.Read(game) is { } names ? OfRecords(names, LiveOf(game, rom)) : null;
            }

            return !File.Exists(archive) ? map
                : map.With(RomRecords.CanRead(map.Platform) ? RomRecords.ReadCounters(archive, map) : GottliebBook.CanRead(map.Platform) ? GottliebBook.ReadCounters(archive, map) : RomSettings.ReadCounters(archive, map));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return map;
        }
    }

    private MemoryMap With(IReadOnlyList<MappedValue> counters) => new(Regions, Sums, Mirrors, Settings, Switches, Platform, BigEndian)
    {
        BallsAt = BallsAt, CreditsAt = CreditsAt, Play = Play with { Counters = counters }, Halves = Halves,
    };

    /// <summary>A map that was not read from a file.</summary>
    internal static MemoryMap Of(IReadOnlyList<SavedRegion> regions, MappedPlay play) => new(regions, [], [], [], [], "", bigEndian: true) { Play = play };

    /// <summary>The same memory with nothing known about it but what is said here.</summary>
    internal MemoryMap Bare(MappedPlay play) => new(Regions, [], [], [], [], "", BigEndian) { Play = play, Halves = Halves };

    /// <summary>The map of a machine that has none, made from the counts its program names.</summary>
    internal static MemoryMap OfRecords(IReadOnlyList<(string Name, bool IsPerGame)> names, ProgramMemory? live = null) =>
        new([new SavedRegion(0, ProgramRecords.LengthOf(names.Count), 0, Nibble.Both)], [], [], [], [], "", bigEndian: false)
        {
            Records = names.Count, IsProgram = true, Program = live, Play = MappedPlay.None with { Counters = ProgramRecords.Counters(names) },
        };

    private static ProgramMemory? LiveOf(byte[] program, string rom)
    {
        try
        {
            return ProgramMemory.Read(program, rom);
        }
        catch (Exception error) when (error is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            // Its saved file can be read all the same.
            return null;
        }
    }

    /// <summary>How many records have to be taken out of the emulator's file first. Zero when the file is the memory itself.</summary>
    internal int Records { get; private init; }

    /// <summary>True for a machine that runs its game as a program and saves files of its own.</summary>
    internal bool IsProgram { get; private init; }

    /// <summary>What can be read of such a machine while it runs, which is not what it saves.</summary>
    internal ProgramMemory? Program { get; private init; }

    /// <summary>True when only the saved file says anything, and nothing can be read while the machine runs.</summary>
    public bool IsFileOnly => IsProgram && Program is null;

    /// <summary>The map to go by while the machine runs. Null when nothing can be read then.</summary>
    internal MemoryMap? Live => !IsProgram ? this : Program is { } live ? new([], [], [], [], [], "", bigEndian: false) { Play = live.Play, Program = live } : null;

    /// <summary>
    /// How far from its place in the map the memory is found while the machine runs. This platform's memory shows up at four
    /// places, and the emulator only gives out what is in it at the second.
    /// </summary>
    internal uint LiveOffset => Platform == "zaccaria-gen2" ? 0x2000u : 0;

    /// <summary>How long the emulator's file for this machine is. A file of any other length is not what the map describes.</summary>
    public int FileLength => Regions.Sum(region => region.Size) + Trailer;

    /// <summary>Where the maps are in a Visual Pinball install, given the install's program.</summary>
    public static string FolderFor(string program) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "plugins", "pinmame", "memmaps");

    /// <summary>The map for a ROM, or null when the install has none for it or it cannot be understood.</summary>
    public static MemoryMap? Load(string? program, string rom)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(program))
            {
                return null;
            }

            var folder = FolderFor(program);
            var index = Path.Combine(folder, "index.json");
            if (!File.Exists(index))
            {
                return null;
            }

            using var names = Read(index);
            if (names.RootElement.ValueKind != JsonValueKind.Object || Text(names.RootElement, rom.ToLowerInvariant()) is not { } file || Inside(folder, file) is not { } path)
            {
                return null;
            }

            using var map = Read(path);
            if (!map.RootElement.TryGetProperty("_metadata", out var about) || Text(about, "platform") is not { } platform
                || Inside(folder, Path.Combine("platforms", platform + ".json")) is not { } platformPath)
            {
                return null;
            }

            using var machine = Read(platformPath);
            return Parse(map.RootElement, machine.RootElement, platform);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or FormatException or OverflowException
            or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }

    private static JsonDocument Read(string path)
    {
        using var file = File.OpenRead(path);
        return JsonDocument.Parse(file);
    }

    /// <summary>A path the maps' index names, only when it stays inside the maps' folder and is there.</summary>
    private static string? Inside(string folder, string relative)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    internal static MemoryMap Parse(JsonElement map, JsonElement machine, string platform)
    {
        var bigEndian = Text(machine, "endian") != "little";
        var regions = new List<SavedRegion>();
        var halves = new List<SavedRegion>();
        var offset = 0;
        foreach (var region in machine.GetProperty("memory_layout").EnumerateArray())
        {
            var nibble = Text(region, "nibble") switch { "low" => Nibble.Low, "high" => Nibble.High, _ => Nibble.Both };
            if (nibble != Nibble.Both)
            {
                halves.Add(new SavedRegion(Address(region.GetProperty("address")), checked((int)Number(region.GetProperty("size"))), 0, nibble));
            }

            if (Text(region, "type") == "nvram")
            {
                var size = checked((int)Number(region.GetProperty("size")));
                regions.Add(new SavedRegion(Address(region.GetProperty("address")), size, offset, nibble));
                offset += size;
            }
        }

        var about = map.GetProperty("_metadata");
        var (sums, mirrors) = Validation(about);
        var shared = about.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object ? values : default;
        var settings = new List<MappedSetting>();
        if (map.TryGetProperty("game_state", out var state) && state.ValueKind == JsonValueKind.Object
            && state.TryGetProperty("volume", out var volume) && volume.ValueKind == JsonValueKind.Object
            && Setting("", volume, shared, bigEndian) is { } loudness)
        {
            settings.Add(loudness);
        }

        if (map.TryGetProperty("adjustments", out var groups) && groups.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in groups.EnumerateObject().Where(group => !group.Name.StartsWith('_') && group.Value.ValueKind == JsonValueKind.Object))
            {
                foreach (var entry in group.Value.EnumerateObject().Where(entry => !entry.Name.StartsWith('_') && entry.Value.ValueKind == JsonValueKind.Object))
                {
                    if (Setting(group.Name, entry.Value, shared, bigEndian) is { } setting)
                    {
                        settings.Add(setting);
                    }
                }
            }
        }

        // Only what the emulator saves can be changed in its file.
        settings.RemoveAll(setting => !regions.Any(region => setting.Start >= region.Address && setting.Start + setting.Length <= region.Address + (uint)region.Size));

        var switches = new List<MappedSwitches>();
        if (map.TryGetProperty("dip_switches", out var dips) && dips.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in dips.EnumerateObject().Where(entry => !entry.Name.StartsWith('_') && entry.Value.ValueKind == JsonValueKind.Object))
            {
                if (Text(entry.Value, "label") is { } label && entry.Value.TryGetProperty("offsets", out var numbers) && Names(entry.Value, shared) is { Count: > 1 } names)
                {
                    var used = numbers.EnumerateArray().Select(number => checked((int)Number(number))).ToList();
                    if (used.Count is > 0 and <= 8 && used.All(number => number is >= 1 and <= 48))
                    {
                        switches.Add(new MappedSwitches(label, used, names));
                    }
                }
            }
        }

        return new MemoryMap(regions, sums, mirrors, settings, switches, platform, bigEndian) { BallsAt = Place(map, "ball_count"), CreditsAt = Place(map, "credits"), Play = PlayOf(map, bigEndian), Halves = halves };
    }

    /// <summary>Where one of the things that change during a game is kept.</summary>
    private static uint? Place(JsonElement map, string name) =>
        map.TryGetProperty("game_state", out var state) && state.ValueKind == JsonValueKind.Object && state.TryGetProperty(name, out var entry)
        && entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("start", out var start) ? Address(start) : null;

    private static MappedPlay PlayOf(JsonElement map, bool bigEndian)
    {
        var state = map.TryGetProperty("game_state", out var found) && found.ValueKind == JsonValueKind.Object ? found : default;
        MappedValue? One(string name) => state.ValueKind == JsonValueKind.Object && state.TryGetProperty(name, out var entry) ? Value("", entry, bigEndian) : null;
        List<MappedValue> Several(string name) => state.ValueKind == JsonValueKind.Object && state.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(entry => Value("", entry, bigEndian)).OfType<MappedValue>().ToList() : [];

        var counters = new List<MappedValue>();
        if (map.TryGetProperty("audits", out var groups) && groups.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in groups.EnumerateObject().Where(group => !group.Name.StartsWith('_') && group.Value.ValueKind == JsonValueKind.Object))
            {
                counters.AddRange(group.Value.EnumerateObject().Where(entry => !entry.Name.StartsWith('_'))
                    .Select(entry => Value(group.Name, entry.Value, bigEndian)).OfType<MappedValue>().Where(value => value.Label.Length > 0));
            }
        }

        // Some machines have letters of their own, which the app does not read.
        var ownLetters = map.TryGetProperty("_metadata", out var about) && about.ValueKind == JsonValueKind.Object && about.TryGetProperty("char_map", out _);
        var best = new List<MappedPlace>();
        if (map.TryGetProperty("high_scores", out var places) && places.ValueKind == JsonValueKind.Array)
        {
            foreach (var place in places.EnumerateArray())
            {
                if (place.ValueKind == JsonValueKind.Object && place.TryGetProperty("score", out var score) && Value("", score, bigEndian) is { } value)
                {
                    // Games with bought balls have a list of their own on some machines.
                    var label = Text(place, "label")?.Trim() ?? "";
                    if (!label.StartsWith("Buy-In", StringComparison.OrdinalIgnoreCase))
                    {
                        best.Add(new MappedPlace(value with { Label = label }, !ownLetters && place.TryGetProperty("initials", out var initials) ? Letters(initials) : []));
                    }
                }
            }
        }

        return new MappedPlay(Several("scores"), Several("final_scores"), One("player_count"), One("game_over"), One("ball_count"), counters, best) { HidesScores = Several("final_scores").Count == 0 ? One("ignore_scores") : null };
    }

    private static List<MappedValue> Letters(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object || Text(entry, "encoding") != "ch")
        {
            return [];
        }

        var addresses = new List<uint>();
        if (entry.TryGetProperty("offsets", out var places) && places.ValueKind == JsonValueKind.Array)
        {
            addresses.AddRange(places.EnumerateArray().Select(Address));
        }
        else if (entry.TryGetProperty("start", out var at) && Address(at) is var start)
        {
            addresses.AddRange(Enumerable.Range(0, Math.Clamp(LengthOf(entry, start), 0, 16)).Select(index => start + (uint)index));
        }

        var mask = entry.TryGetProperty("mask", out var bits) ? (int)Number(bits) : 255;
        return addresses.Select(address => new MappedValue("", "", ValueCoding.Whole, [address]) { Mask = mask }).ToList();
    }

    /// <summary>A number the machine keeps, or null for an entry that is none or is stored in a way the app does not read.</summary>
    private static MappedValue? Value(string group, JsonElement entry, bool bigEndian)
    {
        if (entry.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        ValueCoding? coding = Text(entry, "encoding") switch
        {
            "bcd" => ValueCoding.Decimal,
            "int" => ValueCoding.Whole,
            "bool" => ValueCoding.Flag,
            "dipsw" => ValueCoding.Switches,
            _ => null,
        };
        if (coding is not { } known)
        {
            return null;
        }

        List<uint> addresses;
        if (entry.TryGetProperty("offsets", out var places) && places.ValueKind == JsonValueKind.Array)
        {
            addresses = places.EnumerateArray().Select(Address).ToList();
        }
        else if (entry.TryGetProperty("start", out var at))
        {
            var start = Address(at);
            addresses = Enumerable.Range(0, Math.Clamp(LengthOf(entry, start), 0, 17)).Select(index => start + (uint)index).ToList();
        }
        else
        {
            return null;
        }

        if (addresses.Count is 0 or > 16)
        {
            return null;
        }

        if (known != ValueCoding.Switches && (Text(entry, "endian") is { } order ? order == "little" : !bigEndian))
        {
            addresses.Reverse();
        }

        long Optional(string name, long otherwise) => entry.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Number or JsonValueKind.String ? Number(value) : otherwise;
        var choices = known == ValueCoding.Switches && entry.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : -1).ToList() : [];
        return new MappedValue(group, Text(entry, "label")?.Trim() ?? "", known, addresses)
        {
            Mask = (int)Optional("mask", 255),
            Half = Text(entry, "nibble") switch { "low" => Nibble.Low, "high" => Nibble.High, _ => Nibble.Both },
            Scale = Optional("scale", 1),
            Offset = Optional("offset", 0),
            Inverted = entry.TryGetProperty("invert", out var invert) && invert.ValueKind == JsonValueKind.True,
            Choices = choices,
        };
    }

    private static (List<MemorySum>, List<MemoryMirror>) Validation(JsonElement about)
    {
        var sums = new List<MemorySum>();
        var mirrors = new List<MemoryMirror>();
        if (!about.TryGetProperty("validation", out var validation) || validation.ValueKind != JsonValueKind.Object)
        {
            return (sums, mirrors);
        }

        if (validation.TryGetProperty("checksum", out var checksums))
        {
            foreach (var sum in checksums.EnumerateArray())
            {
                var start = Address(sum.GetProperty("start"));
                var length = LengthOf(sum, start);
                var bits = sum.TryGetProperty("bits", out var size) ? checked((int)Number(size)) : 8;
                var stored = bits == 16 ? 2 : 1;
                var complement = sum.TryGetProperty("complement", out var flag) && flag.ValueKind == JsonValueKind.True;
                foreach (var shift in Repeats(sum))
                {
                    // The sum follows the memory it covers, unless the map says it is kept somewhere else.
                    var (covered, at) = sum.TryGetProperty("checksum", out var elsewhere)
                        ? (length, Address(elsewhere) + shift)
                        : (length - stored, start + shift + (uint)(length - stored));
                    if (covered > 0)
                    {
                        sums.Add(new MemorySum(start + shift, covered, at, stored, bits, complement));
                    }
                }
            }
        }

        if (validation.TryGetProperty("mirror", out var copies))
        {
            foreach (var mirror in copies.EnumerateArray())
            {
                var start = mirror.TryGetProperty("start", out var from) ? Address(from) : 0;
                var length = checked((int)Number(mirror.GetProperty("length")));
                foreach (var shift in Repeats(mirror))
                {
                    mirrors.Add(new MemoryMirror(mirror.GetProperty("offsets").EnumerateArray().Select(at => start + shift + Address(at)).ToList(), length));
                }
            }
        }

        return (sums, mirrors);
    }

    private static IEnumerable<uint> Repeats(JsonElement entry)
    {
        var (count, step) = entry.TryGetProperty("repeat", out var repeat)
            ? (Math.Clamp(Number(repeat.GetProperty("count")), 1, 65536), Number(repeat.GetProperty("step")))
            : (1, 0);
        for (long index = 0; index < count; index++)
        {
            yield return checked((uint)(index * step));
        }
    }

    private static int LengthOf(JsonElement entry, uint start) =>
        entry.TryGetProperty("length", out var length) ? checked((int)Number(length))
        : entry.TryGetProperty("end", out var end) ? checked((int)(Address(end) - start) + 1)
        : 1;

    private static MappedSetting? Setting(string group, JsonElement entry, JsonElement shared, bool bigEndian)
    {
        var encoding = Text(entry, "encoding");
        if (Text(entry, "label") is not { Length: > 0 } label || !entry.TryGetProperty("start", out var at) || entry.TryGetProperty("offsets", out _)
            || entry.TryGetProperty("mask", out _) || entry.TryGetProperty("nibble", out _) || encoding is not ("enum" or "int" or "bcd"))
        {
            return null;
        }

        var start = Address(at);
        var length = LengthOf(entry, start);
        if (length is < 1 or > 6)
        {
            return null;
        }

        var names = encoding == "enum" ? Names(entry, shared) : [];
        if (encoding == "enum" && names is not { Count: > 0 })
        {
            return null;
        }

        var special = new Dictionary<long, string>();
        if (entry.TryGetProperty("special_values", out var specials) && specials.ValueKind == JsonValueKind.Object)
        {
            foreach (var value in specials.EnumerateObject())
            {
                if (long.TryParse(value.Name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                {
                    special[number] = Words(value.Value);
                }
            }
        }

        long? Optional(string name) => entry.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Number or JsonValueKind.String ? Number(value) : null;

        // Limits are given as they are stored or as they are shown. What does not fit into the memory was meant to be shown.
        var scale = Optional("scale") ?? 1;
        var most = encoding == "bcd" ? Math.Pow(100, length) : Math.Pow(256, length);
        var shown = scale > 1 && Optional("max") >= most ? scale : 1;

        return new MappedSetting(
            group,
            label.Trim(),
            encoding == "enum" ? ValueKind.Choice : ValueKind.Number,
            start,
            length,
            encoding == "bcd",
            Text(entry, "endian") is { } order ? order != "little" : bigEndian,
            Optional("min") / shown,
            Optional("max") / shown,
            Math.Max(1, Optional("multiple_of") ?? 1),
            Optional("default") / shown,
            scale,
            Optional("offset") ?? 0,
            Text(entry, "prefix") ?? "",
            Text(entry, "suffix") ?? "",
            Text(entry, "units") switch { "seconds" => TimeUnit.Seconds, "minutes" => TimeUnit.Minutes, _ => TimeUnit.None },
            names ?? [],
            special);
    }

    /// <summary>The words for each value: a list of the entry's own, or the name of one the map shares.</summary>
    private static List<string>? Names(JsonElement entry, JsonElement shared)
    {
        if (!entry.TryGetProperty("values", out var values))
        {
            return null;
        }

        if (values.ValueKind == JsonValueKind.String && (shared.ValueKind != JsonValueKind.Object || !shared.TryGetProperty(values.GetString()!, out values)))
        {
            return null;
        }

        return values.ValueKind == JsonValueKind.Array ? values.EnumerateArray().Select(Words).ToList() : null;
    }

    private static string Words(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        _ => value.GetRawText(),
    };

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static uint Address(JsonElement value) => checked((uint)Number(value));

    /// <summary>The maps write numbers plainly or as "0x…" text.</summary>
    private static long Number(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetInt64(out var whole) ? whole : throw new FormatException("Not a whole number.");
        }

        var text = value.GetString() ?? throw new FormatException("Not a number.");
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }
}
