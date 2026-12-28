using System.Globalization;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

/// <summary>Why a table's machine settings can or cannot be shown.</summary>
public enum SettingsState
{
    Ready,

    /// <summary>The table emulates no machine, or its script does not say which ROM it runs.</summary>
    NoMachine,

    /// <summary>The machine saves its settings when the table closes, and this table has not been played yet.</summary>
    NotPlayedYet,

    /// <summary>The machine has to be set up once before it takes coins, and this one has not been.</summary>
    NotSetUp,

    /// <summary>Nobody has mapped where this machine keeps its settings yet.</summary>
    NotMapped,

    /// <summary>The file is there but is not what the machine's map describes, or could not be read.</summary>
    NotReadable,
}

/// <summary>One thing a setting can be set to.</summary>
public sealed record SettingOption(string Text, long Value);

/// <summary>A machine's setting in plain words, with everything it can be set to.</summary>
public sealed class MachineSetting
{
    internal MachineSetting(string id, SettingText text, string label, long value)
    {
        Id = id;
        Name = text.Name;
        Explanation = text.Explanation;
        Topic = text.Topic;
        MakersLabel = label;
        Value = value;
    }

    public string Id { get; }
    public string Name { get; }

    /// <summary>What the setting does, or null when that is not known.</summary>
    public string? Explanation { get; }
    public SettingTopic Topic { get; }

    /// <summary>What the machine's own menu, or the table's author, calls it.</summary>
    public string MakersLabel { get; }

    /// <summary>What it is set to now.</summary>
    public long Value { get; }

    /// <summary>What it can be set to. Empty for a number with a wide range, which is typed in.</summary>
    public IReadOnlyList<SettingOption> Options { get; init; } = [];

    /// <summary>What the maker set it to, when that is known.</summary>
    public long? Factory { get; init; }

    /// <summary>For a number that is typed in or slid: its limits and steps, as the machine stores it.</summary>
    public long Minimum { get; init; }
    public long Maximum { get; init; }
    public long Step { get; init; } = 1;

    /// <summary>True for the volume, which is slid rather than picked.</summary>
    public bool IsSlider { get; init; }

    /// <summary>How a stored number is shown: the machines keep 5 for 5,000,000.</summary>
    public long Scale { get; init; } = 1;
    public long Offset { get; init; }

    internal MappedSetting? Mapped { get; init; }
    internal uint SwitchMask { get; init; }
    internal int? MenuNumber { get; init; }
    internal Func<long, string>? Words { get; init; }

    /// <summary>A value in words.</summary>
    public string Show(long value) => Options.FirstOrDefault(option => option.Value == value)?.Text ?? Words?.Invoke(value) ?? value.ToString("N0", CultureInfo.CurrentCulture);

    public bool Allows(long value) => Options.Count > 0
        ? Options.Any(option => option.Value == value)
        : value >= Minimum && value <= Maximum && (value - Minimum) % Step == 0;
}

/// <summary>
/// The settings a table's machine keeps in its own memory: how loud it is, what a game costs, how many balls
/// it gives. On a real machine they are changed through the coin door; here they are read from the memory
/// file the emulator saves beside the table, and written back the way the machine itself would.
/// </summary>
public sealed class MachineSettings
{
    private const int KeptCopies = 10;
    private const int MostOptions = 101;

    private readonly string _tablePath;
    private readonly byte[] _read;
    private readonly MemoryMap? _map;
    private readonly IReadOnlyList<SwitchOption> _form;
    private readonly string _archive;

    private MachineSettings(string tablePath, string memoryPath, byte[] read, MemoryMap? map, IReadOnlyList<SwitchOption> form, IReadOnlyList<MachineSetting> settings, string archive)
    {
        _archive = archive;
        _tablePath = tablePath;
        MemoryPath = memoryPath;
        _read = read;
        _map = map;
        _form = form;
        Settings = settings;
    }

    /// <summary>The file the emulator keeps the machine's memory in.</summary>
    public string MemoryPath { get; }
    public IReadOnlyList<MachineSetting> Settings { get; }

    /// <summary>The volume that is slid, when the machine keeps one.</summary>
    public MachineSetting? Volume => Settings.FirstOrDefault(setting => setting.IsSlider && setting.Topic == SettingTopic.Basics);

    /// <summary>How many coins the first coin slot takes for one credit, or 0 when the machine does not say so plainly.</summary>
    public int CoinsForCredit => CoinSlots().Select(slot => CoinsIn(slot.Show(slot.Value))).FirstOrDefault();

    /// <summary>What to save so that one coin buys one credit in every slot that takes several.</summary>
    public IReadOnlyDictionary<string, long> OneCoinForCredit() => CoinSlots()
        .Where(slot => CoinsIn(slot.Show(slot.Value)) > 1)
        .Select(slot => (slot.Id, Choice: slot.Options.FirstOrDefault(option => CoinsIn(option.Text) == 1)))
        .Where(change => change.Choice is not null)
        .ToDictionary(change => change.Id, change => change.Choice!.Value);

    private IEnumerable<MachineSetting> CoinSlots() => Settings.Where(setting => setting.Topic == SettingTopic.Credits && setting.Options.Any(option => CoinsIn(option.Text) == 1));

    /// <summary>The coins in "4 coins for 1 credit". 0 for anything that is not that many coins for a single credit.</summary>
    private static int CoinsIn(string text) =>
        System.Text.RegularExpressions.Regex.Match(text, @"^(\d+) coins? for 1 credit$") is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    /// <summary>What to save to hear the machine: the maker's own volume, or two thirds of the most when that is not known or as low.</summary>
    public IReadOnlyDictionary<string, long> AudibleVolume()
    {
        if (Volume is not { } volume)
        {
            return new Dictionary<string, long>();
        }

        var range = volume.Maximum - volume.Minimum;
        var wanted = volume.Factory is { } factory && factory > volume.Minimum + (range / 8) ? factory : volume.Minimum + (range * 2 / 3 / volume.Step * volume.Step);
        return new Dictionary<string, long> { [volume.Id] = wanted };
    }

    /// <summary>Where the copy made before each change goes.</summary>
    public string CopiesFolder => Path.Combine(Path.GetDirectoryName(MemoryPath)!, "before-changes");

    /// <summary>The file a ROM's memory is saved in for a table.</summary>
    public static string MemoryPathFor(LocalTable table, string rom) => Path.Combine(table.Folder, "pinmame", "nvram", rom + ".nv");

    /// <summary>
    /// True for a table whose machine has its options on switches on a circuit board and no menu to change them in while
    /// it plays, with choices that are known. Those are worth offering where the player will find them. A machine with a
    /// menu of its own often has a switch or two as well, for the country it was sold in, and that is not what this is for.
    /// </summary>
    public static bool HasSwitches(string? program, LocalTable table)
    {
        try
        {
            if (table.RequiredRom is null || (table.Emulator is not null && !table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            // The kinds of electronics that are known say which they are. For any other kind, a table that describes the
            // switches itself is taken at its word.
            var known = FirmwareTips.FromScript(table.HardwareScript) switch
            {
                MachineHardware.GottliebSystem1 or MachineHardware.GottliebSystem80 or MachineHardware.BallyEarly => FormOf(program, table),
                null => SwitchForm.Read(TableScript.InUse(table.TablePath)),
                _ => [],
            };
            return known.Any(option => !SettingWords.IsBlank(option.Label));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Reads a table's machine settings. Nothing is changed.</summary>
    /// <param name="program">The Visual Pinball program, whose install has the maps and the hardware scripts.</param>
    /// <param name="table">The table.</param>
    public static (SettingsState State, MachineSettings? Settings) Load(string? program, LocalTable table)
    {
        if (table.RequiredRom is not { } rom || (table.Emulator is { } emulator && !emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase)))
        {
            return (SettingsState.NoMachine, null);
        }

        try
        {
            var map = MemoryMap.Load(program, rom);
            var form = FormOf(program, table);
            if (FirstSetup.IsNeeded(map, table))
            {
                return (SettingsState.NotSetUp, null);
            }

            var fromRom = map is { Settings.Count: 0 } && RomSettings.CanRead(map.Platform);
            var fromMenu = map is not null && FirstSetup.IsFor(map);
            if (!fromRom && !fromMenu && map is not { Settings.Count: > 0 } && map is not { Switches.Count: > 0 } && !form.Any(option => !SettingWords.IsBlank(option.Label)))
            {
                return (SettingsState.NotMapped, null);
            }

            var path = MemoryPathFor(table, rom);
            if (!File.Exists(path))
            {
                return (SettingsState.NotPlayedYet, null);
            }

            var data = File.ReadAllBytes(path);
            var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
            if (fromRom && File.Exists(archive))
            {
                map = map!.With(RomSettings.Read(archive, map, data));
            }

            var memory = new SavedMemory(data, map);
            var settings = new List<MachineSetting>();
            AddMapped(settings, memory, map);
            AddSwitches(settings, memory, map, form, table);
            if (fromMenu && File.Exists(archive))
            {
                AddMenu(settings, GottliebMenu.Read(archive, data.AsSpan(0, data.Length - MemoryMap.Trailer)));
            }

            return settings.Count == 0
                ? (SettingsState.NotMapped, null)
                : (SettingsState.Ready, new MachineSettings(table.TablePath, path, data, map, form, settings, archive));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (SettingsState.NotReadable, null);
        }
    }

    /// <summary>
    /// Saves new values. The memory file is copied first, then replaced in one move. Throws
    /// <see cref="InvalidOperationException"/>, with words for the player, when the file is not what was read:
    /// a game played in the meantime has written its own.
    /// </summary>
    /// <returns>Where the copy of the old file is.</returns>
    public string Save(IReadOnlyDictionary<string, long> changes, DateTimeOffset now)
    {
        var wanted = Settings.Where(setting => changes.TryGetValue(setting.Id, out var value) && value != setting.Value)
            .Select(setting => (Setting: setting, Value: changes[setting.Id])).ToList();
        if (wanted.FirstOrDefault(change => !change.Setting.Allows(change.Value)) is { Setting: { } refused })
        {
            throw new InvalidOperationException($"\"{refused.Name}\" can't be set to that.");
        }

        if (!File.Exists(MemoryPath) || !File.ReadAllBytes(MemoryPath).AsSpan().SequenceEqual(_read))
        {
            throw new InvalidOperationException("The table has been played since these settings were opened. Close this window and open it again to see what they are now.");
        }

        var memory = new SavedMemory(_read, _map);
        foreach (var (setting, value) in wanted.Where(change => change.Setting.Mapped is not null))
        {
            memory.Write(setting.Mapped!, value);
        }

        // Visual Pinball sets the switches from the table's options each time the table starts, so a change goes there too.
        var before = memory.Switches;
        foreach (var (setting, value) in wanted.Where(change => change.Setting.SwitchMask != 0))
        {
            memory.Switches = (memory.Switches & ~setting.SwitchMask) | (uint)value;
        }

        var options = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in _form.Where(option => (option.Mask & (before ^ memory.Switches)) != 0))
        {
            options[option.Key] = option.Stored(memory.Switches)
                ?? throw new InvalidOperationException($"This table doesn't offer that choice for \"{option.Label}\".");
        }

        var optionsPath = TableOptions.PathFor(_tablePath);
        string? optionsText = null;
        if (options.Count > 0)
        {
            optionsText = TableOptions.With(File.Exists(optionsPath) ? File.ReadAllText(optionsPath) : "", options);
        }

        var changed = memory.ToArray();
        ChangeInMenu(changed, wanted.Where(change => change.Setting.MenuNumber is not null).ToDictionary(change => change.Setting.MenuNumber!.Value, change => (change.Setting.Name, (int)change.Value)));
        var name = Path.GetFileNameWithoutExtension(MemoryPath);
        var copy = KeepCopy(MemoryPath, now);
        if (optionsText is not null)
        {
            Replace(optionsPath, part => File.WriteAllText(part, optionsText));
        }

        Replace(MemoryPath, part => File.WriteAllBytes(part, changed));
        foreach (var old in Directory.GetFiles(CopiesFolder, name + " ????-??-?? ??.??.??.nv").Order(StringComparer.Ordinal).SkipLast(KeptCopies))
        {
            File.Delete(old);
        }

        return copy;
    }

    /// <summary>Copies a memory file into the folder beside it for the ones from before a change.</summary>
    internal static string KeepCopy(string memoryPath, DateTimeOffset now)
    {
        var folder = Path.Combine(Path.GetDirectoryName(memoryPath)!, "before-changes");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(memoryPath)} {now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)}.nv");
        File.Copy(memoryPath, copy, overwrite: true);
        return copy;
    }

    /// <summary>Makes changes through the machine's own menu, in the menu's order: one setting can bring others along.</summary>
    private void ChangeInMenu(byte[] memory, Dictionary<int, (string Name, int Value)> changes)
    {
        if (changes.Count == 0)
        {
            return;
        }

        var own = memory.AsSpan(0, memory.Length - MemoryMap.Trailer);
        var menu = GottliebMenu.Read(_archive, own) ?? throw new InvalidOperationException("The table's ROM is not the one these settings were read from. Close this window and open it again.");
        var wanted = menu.Settings.Where(setting => changes.ContainsKey(setting.Number)).ToList();
        foreach (var setting in wanted)
        {
            if (!menu.Change(setting, changes[setting.Number].Value))
            {
                throw new InvalidOperationException($"The machine doesn't take that for \"{changes[setting.Number].Name}\".");
            }
        }

        // A later change can have put an earlier one back, or made the machine keep something else in its place.
        if (wanted.Count != changes.Count || wanted.Find(setting => menu.ValueOf(setting) != changes[setting.Number].Value) is not null)
        {
            var undone = wanted.Find(setting => menu.ValueOf(setting) != changes[setting.Number].Value);
            throw new InvalidOperationException(undone is null
                ? "The machine doesn't have all of these settings as it is set now. Change them one at a time."
                : $"The machine doesn't allow that for \"{changes[undone.Number].Name}\" together with the other changes. Change them one at a time.");
        }

        menu.Memory.CopyTo(own);
    }

    /// <summary>Written beside the file and moved over it, so that a failed write never costs the file.</summary>
    internal static void Replace(string path, Action<string> write)
    {
        var part = path + ".part";
        write(part);
        File.Move(part, path, overwrite: true);
    }

    /// <summary>The switch form that counts for a table: its own, else the one of the hardware script it loads.</summary>
    private static IReadOnlyList<SwitchOption> FormOf(string? program, LocalTable table)
    {
        var form = SwitchForm.Read(TableScript.InUse(table.TablePath));
        if (form.Count > 0 || program is null || table.HardwareScript is not { } hardware)
        {
            return form;
        }

        var shared = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "scripts");
        var file = Directory.Exists(shared)
            ? Directory.EnumerateFiles(shared, "*.vbs").FirstOrDefault(path => Path.GetFileName(path).Equals(Path.GetFileName(hardware), StringComparison.OrdinalIgnoreCase))
            : null;
        return file is null ? [] : SwitchForm.Read(File.ReadAllText(file));
    }

    private static void AddMapped(List<MachineSetting> settings, SavedMemory memory, MemoryMap? map)
    {
        var all = map?.Settings ?? [];
        if (map is { IsUnchecked: true })
        {
            // Two entries with one name can't be told apart, and neither can be offered.
            all = all.Where(one => !RomSettings.IsAction(one.Label) && all.Count(other => other.Label == one.Label) == 1)
                .Select(one => one with { Label = RomSettings.LaterName(one.Label), Suffix = one.Label == "Replay Manual" ? "%" : one.Suffix }).ToList();
        }

        foreach (var mapped in all)
        {
            // A setting is offered only where the machine's own checks agree with the map: then a change made the same way holds.
            if (SettingWords.IsBlank(mapped.Label) || !memory.IsGuarded(mapped) || !memory.IsSound(mapped) || settings.Any(other => other.Mapped?.Start == mapped.Start))
            {
                continue;
            }

            var text = SettingWords.Describe(mapped.Label, mapped.Group.Contains("Feature", StringComparison.OrdinalIgnoreCase) || mapped.Group.StartsWith("Game", StringComparison.OrdinalIgnoreCase));
            if (map!.Platform is "stern-sam" or "whitestar" && text.Name == "Music volume" && mapped is { Minimum: 1, Maximum: 15 })
            {
                // These machines count this one backwards.
                text = text with { Explanation = "How loud the music is next to the sound effects. It counts backwards: 1 is full volume and 15 is silent." };
            }

            var value = memory.Read(mapped);
            string Words(long stored) => mapped.SpecialValues.TryGetValue(stored, out var special) ? SettingWords.Choice(special, mapped.Label) : Number(mapped, stored);
            var id = "memory:" + mapped.Start.ToString("x", CultureInfo.InvariantCulture);
            if (mapped.Kind == ValueKind.Choice)
            {
                var options = mapped.Values.Select((name, index) => new SettingOption(SettingWords.Choice(name, mapped.Label), index))
                    .Where(option => (mapped.Minimum is not { } low || option.Value >= low) && (mapped.Maximum is not { } high || option.Value <= high) && option.Text.Length > 0).ToList();
                if (options.Count > 1)
                {
                    settings.Add(new MachineSetting(id, text, mapped.Label, value) { Options = WithCurrent(options, value), Factory = mapped.Default, Mapped = mapped });
                }

                continue;
            }

            // Without the maker's limits, only a decimal score has a range that is safe to offer: its own digits.
            var digits = map.Regions.First(region => mapped.Start >= region.Address && mapped.Start < region.Address + (uint)region.Size).Nibble == Nibble.Both ? mapped.Length * 2 : mapped.Length;
            var maximum = mapped.Maximum ?? (mapped.Decimal ? (long)Math.Pow(10, digits) - 1 : -1);
            var minimum = mapped.Minimum ?? 0;
            if (maximum <= minimum || minimum < 0 || mapped.Scale < 1)
            {
                continue;
            }

            var slider = text.Name == "Volume" && mapped.Group.Length == 0;
            var count = ((maximum - minimum) / mapped.Step) + 1;
            var steps = new List<SettingOption>();
            if (!slider && count <= MostOptions)
            {
                for (var stored = minimum; stored <= maximum; stored += mapped.Step)
                {
                    steps.Add(new SettingOption(Words(stored), stored));
                }

                steps.InsertRange(0, mapped.SpecialValues.Keys.Where(key => key >= 0 && (key < minimum || key > maximum) && (key == value || mapped.IsProven)).Select(key => new SettingOption(Words(key), key)));
            }

            settings.Add(new MachineSetting(id, text, mapped.Label, value)
            {
                Options = steps.Count > 0 ? WithCurrent(steps, value) : [],
                Factory = mapped.Default,
                Minimum = minimum,
                Maximum = maximum,
                Step = mapped.Step,
                Scale = mapped.Scale,
                Offset = mapped.Offset,
                IsSlider = slider,
                Mapped = mapped,
                Words = Words,
            });
        }
    }

    private static void AddMenu(List<MachineSetting> settings, GottliebMenu? menu)
    {
        foreach (var setting in menu?.Settings.Where(setting => !SettingWords.IsBlank(setting.Label)) ?? [])
        {
            var options = setting.Choices.Select(choice => new SettingOption(SettingWords.Choice(choice.Text, setting.Label) + (setting.Label.Contains(" PERCENT ", StringComparison.Ordinal) ? "%" : ""), choice.Value)).ToList();
            var text = SettingWords.Describe(setting.Label, setting.IsOwn);
            if (setting.Choices.Any(choice => choice.Text == "FINE-TUNE"))
            {
                text = text with { Explanation = text.Explanation + " Fine-tune adds the rules it changes to this window, one by one, once you have saved it." };
            }

            settings.Add(new MachineSetting("menu:" + setting.Number.ToString(CultureInfo.InvariantCulture), text, setting.Label, setting.Value)
            {
                Options = setting.IsScore ? [] : WithCurrent(options, setting.Value),
                Factory = setting.Factory,
                Minimum = 1,
                Maximum = 9999,
                Scale = GottliebMenu.ScoreUnit,
                Words = stored => (stored * GottliebMenu.ScoreUnit).ToString("N0", CultureInfo.CurrentCulture),
                MenuNumber = setting.Number,
            });
        }
    }

    private static void AddSwitches(List<MachineSetting> settings, SavedMemory memory, MemoryMap? map, IReadOnlyList<SwitchOption> form, LocalTable table)
    {
        // Without a form the machine's switches would be put back at the next start, and a change would not last.
        if (form.Count == 0 || !TableOptions.CanBeSaved(table.TablePath))
        {
            return;
        }

        var switches = memory.Switches;
        var named = form.Where(option => !SettingWords.IsBlank(option.Label)).ToList();
        foreach (var option in named)
        {
            var value = switches & option.Mask;
            var options = option.Choices.Select(choice => new SettingOption(SettingWords.Choice(choice.Label, option.Label), choice.Bits)).DistinctBy(choice => choice.Value).ToList();
            settings.Add(new MachineSetting("switches:" + option.Mask.ToString("x8", CultureInfo.InvariantCulture), SettingWords.Describe(option.Label, ownRules: false), option.Label, value)
            {
                Options = WithCurrent(options, value),
                SwitchMask = option.Mask,
            });
        }

        if (named.Count > 0)
        {
            return;
        }

        // The hardware script only numbers the switches; the machine's map has the words for them.
        foreach (var mapped in (map?.Switches ?? []).Where(mapped => mapped.Switches.All(number => number <= 32) && !SettingWords.IsBlank(mapped.Label)))
        {
            uint Bits(int index)
            {
                uint bits = 0;
                for (var at = 0; at < mapped.Switches.Count; at++)
                {
                    if ((index >> (mapped.Switches.Count - 1 - at) & 1) != 0)
                    {
                        bits |= 1u << (mapped.Switches[at] - 1);
                    }
                }

                return bits;
            }

            var mask = Bits((1 << mapped.Switches.Count) - 1);
            var options = mapped.Values.Take(1 << mapped.Switches.Count).Select((name, index) => new SettingOption(SettingWords.Choice(name, mapped.Label), Bits(index))).ToList();
            settings.Add(new MachineSetting("switches:" + mask.ToString("x8", CultureInfo.InvariantCulture), SettingWords.Describe(mapped.Label, ownRules: false), mapped.Label, switches & mask)
            {
                Options = WithCurrent(options, switches & mask),
                SwitchMask = mask,
            });
        }
    }

    /// <summary>A value the machine has now that is none of the choices is shown as what it is, not as one of them.</summary>
    private static List<SettingOption> WithCurrent(List<SettingOption> options, long value)
    {
        if (options.All(option => option.Value != value))
        {
            options.Insert(0, new SettingOption("Something else (leave as it is)", value));
        }

        return options;
    }

    private static string Number(MappedSetting mapped, long stored)
    {
        var shown = (stored * mapped.Scale) + mapped.Offset;
        var suffix = (mapped.Time, mapped.Suffix) switch
        {
            (TimeUnit.Seconds, _) or (_, " Sec") => shown == 1 ? " second" : " seconds",
            (TimeUnit.Minutes, _) or (_, " MINUTES") => shown == 1 ? " minute" : " minutes",
            (_, "M") => " million",
            (_, "K") => " thousand",
            (_, "X") => " times",
            (_, " M. Balls") => " multiballs",
            (_, " S.Gears") => " super gears",
            (_, " Shp Sunk") => " ships sunk",
            _ => mapped.Suffix,
        };
        return mapped.Prefix + shown.ToString("N0", CultureInfo.CurrentCulture) + suffix;
    }
}
