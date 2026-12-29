using System.Globalization;
using System.Text.Json;
using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Library;

/// <summary>What a machine sounded like over some time.</summary>
/// <param name="Peak">The highest level, where 1 is full scale.</param>
/// <param name="Level">The loudness of the parts with sound, where 1 is full scale.</param>
/// <param name="Seconds">How long there was sound.</param>
public sealed record HeardSound(double Peak, double Level, double Seconds)
{
    /// <summary>Reads the line the plugin writes, such as "sound 05714 013613 001130.". Null for a line that is not all there.</summary>
    public static HeardSound? Parse(string? line) =>
        line is not null && line.Split(' ') is ["sound", { Length: 5 } peak, { Length: 6 } level, { Length: 7 } tenths] && tenths.EndsWith('.')
        && int.TryParse(peak, NumberStyles.None, CultureInfo.InvariantCulture, out var highest)
        && int.TryParse(level, NumberStyles.None, CultureInfo.InvariantCulture, out var loudness)
        && int.TryParse(tenths.AsSpan(0, 6), NumberStyles.None, CultureInfo.InvariantCulture, out var time)
            ? new HeardSound(highest / 10_000.0, loudness / 100_000.0, time / 10.0) : null;
}

/// <summary>
/// How loud each machine has been in the player's own games, as the emulator starts it: before the levels the app has
/// raised and before Visual Pinball makes it louder or softer. It is measured while a table is played, so it is the
/// music, speech and effects of real games, and it gets better with every game.
/// </summary>
public sealed class LoudnessLog(string file)
{
    /// <summary>A game with less sound than this says too little.</summary>
    public const double FewestSeconds = 5;

    /// <summary>Older games count for no more than this much sound, so that a machine whose own volume was changed is known again soon.</summary>
    private const double MostBefore = 1_800;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Lock _gate = new();
    private Dictionary<string, Entry>? _machines;

    /// <summary>What is known of a ROM's machine. Null when it has not been heard yet.</summary>
    public HeardSound? Of(string rom)
    {
        lock (_gate)
        {
            return Machines().TryGetValue(rom, out var entry) ? new HeardSound(entry.Peak, Math.Sqrt(entry.Power), entry.Seconds) : null;
        }
    }

    /// <summary>Adds what was heard in one game.</summary>
    /// <param name="rom">The ROM that ran.</param>
    /// <param name="heard">What the emulator played.</param>
    /// <param name="times">How many times louder than it starts them the emulator's own levels were set for the game.</param>
    public void Add(string rom, HeardSound heard, double times)
    {
        if (heard.Seconds < FewestSeconds || heard.Level <= 0 || times <= 0)
        {
            return;
        }

        lock (_gate)
        {
            var machines = Machines();
            var (peak, power) = (heard.Peak / times, heard.Level / times * (heard.Level / times));
            if (machines.TryGetValue(rom, out var before))
            {
                var weight = Math.Min(before.Seconds, MostBefore);
                power = ((before.Power * weight) + (power * heard.Seconds)) / (weight + heard.Seconds);
                machines[rom] = new Entry { Peak = Math.Max(before.Peak, peak), Power = power, Seconds = before.Seconds + heard.Seconds };
            }
            else
            {
                machines[rom] = new Entry { Peak = peak, Power = power, Seconds = heard.Seconds };
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file + ".part", JsonSerializer.Serialize(machines, Options));
                File.Move(file + ".part", file, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It is known for now, and heard again in the next game.
            }
        }
    }

    private Dictionary<string, Entry> Machines()
    {
        if (_machines is not null)
        {
            return _machines;
        }

        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(file), Options) is { } read)
            {
                return _machines = new Dictionary<string, Entry>(read, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A file that can't be read is started again.
        }

        return _machines = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Entry
    {
        public double Peak { get; set; }
        public double Power { get; set; }
        public double Seconds { get; set; }
    }
}

/// <summary>What to set one table's machine to so that it is as loud as the player's other tables.</summary>
/// <param name="Table">The table.</param>
/// <param name="Now">The machine's sound now, in percent.</param>
/// <param name="Suggested">What it would be set to.</param>
/// <param name="Decibels">How much louder than most of the others it is now. Below zero for a softer one.</param>
/// <param name="Changes">True when the difference is one a player would notice, and it can be done.</param>
public sealed record VolumeAdvice(LocalTable Table, int Now, int Suggested, double Decibels, bool Changes);

/// <summary>
/// Makes tables alike in loudness. The measure is the middle one of the player's own tables as they are set now, so
/// that as few as possible change and the whole collection stays as loud as the player has it. A table is never set
/// so high that its loudest moment would be cut off.
/// </summary>
public static class EvenVolume
{
    /// <summary>A machine that was heard for less than this is not judged yet.</summary>
    public const double FewestSeconds = 20;

    /// <summary>A difference below this many decibels is not one to bother anyone with.</summary>
    public const double Noticeable = 1.5;
    private const int Lowest = 10, Step = 5;

    public static IReadOnlyList<VolumeAdvice> Advise(LocalLibrary library, LoudnessLog log, string? settingsFile)
    {
        var heard = new List<(LocalTable Table, HeardSound Machine, int Now, double Level)>();
        foreach (var table in library.All)
        {
            if (table.RequiredRom is { } rom && TableSound.SourceOf(table.Emulator) is not null && log.Of(rom) is { Seconds: >= FewestSeconds, Level: > 0 } machine)
            {
                var now = TableSound.Read(table).Machine ?? TableSound.Usual(settingsFile, table.Emulator).Machine;
                heard.Add((table, machine, now, machine.Level * now / 100.0));
            }
        }

        if (heard.Count < 2)
        {
            return [];
        }

        var levels = heard.Select(one => one.Level).Order().ToList();
        var middle = levels.Count % 2 == 1 ? levels[levels.Count / 2] : Math.Sqrt(levels[(levels.Count / 2) - 1] * levels[levels.Count / 2]);
        if (middle <= 0)
        {
            return [];
        }

        return heard.Select(one =>
        {
            // As loud as the middle one, but never so loud that its loudest moment would not fit.
            var most = Math.Min(TableSound.MostMachine(one.Table), one.Machine.Peak > 0 ? (int)(98 / one.Machine.Peak) : int.MaxValue);
            var wanted = (int)Math.Round(middle / one.Machine.Level * 100 / Step) * Step;
            var suggested = Math.Clamp(wanted, Lowest, Math.Max(Lowest, most / Step * Step));
            var decibels = one.Level > 0 ? 20 * Math.Log10(one.Level / middle) : -100;
            var changes = one.Now > 0 && suggested != one.Now && Math.Abs(20 * Math.Log10((double)suggested / one.Now)) >= Noticeable && Math.Abs(decibels) >= Noticeable;
            return new VolumeAdvice(one.Table, one.Now, changes ? suggested : one.Now, decibels, changes);
        }).OrderByDescending(advice => Math.Abs(advice.Decibels)).ToList();
    }

    /// <summary>Sets a table as advised. The playfield's sounds stay as they are.</summary>
    public static void Apply(VolumeAdvice advice) => TableSound.Save(advice.Table, new TableSound(advice.Suggested, TableSound.Read(advice.Table).Playfield));

    /// <summary>How many times louder than it starts them the emulator's own levels are set for a table's ROM now.</summary>
    public static double TimesOf(LocalTable table, string rom) =>
        TableSound.SourceOf(table.Emulator) == "PinMAME" ? MachineMixer.Read(MachineMixer.PathFor(table.Folder, rom))?.Times ?? 1 : 1;
}
