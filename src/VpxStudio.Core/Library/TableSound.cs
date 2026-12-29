using System.Globalization;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Library;

/// <summary>
/// How loud one table is, apart from all the others. Many older machines had a volume knob inside and no setting for it,
/// so this is the only place to turn one up or down. The machine's own sound is made louder in two places: first at the
/// emulator, which starts some machines far below what their channels can give, and then by Visual Pinball, which can
/// play an emulator's sound up to twice as loud. Softer is left to Visual Pinball alone. It reads its part, and the
/// volume of the playfield's sounds, from the settings file beside the table.
/// </summary>
/// <param name="Machine">The machine's own sound in percent, where 100 is as the emulator starts it. Null when the table has no say of its own.</param>
/// <param name="Playfield">The playfield's sounds in percent. Null when the table has no say of its own.</param>
public sealed record TableSound(int? Machine, int? Playfield)
{
    public const int MostPlayfield = 100;

    /// <summary>How many times louder Visual Pinball can play an emulator's sound.</summary>
    private const double MostGain = 2;
    private const string Section = "Player", Playing = "SoundVolume";

    /// <summary>The name Visual Pinball has for the sound of a table's emulator, or null for a table that runs none it plays sound for.</summary>
    public static string? SourceOf(string? emulator) =>
        emulator is null ? null : Vpmu.Is(emulator) ? "VPMU" : emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase) ? "PinMAME" : null;

    /// <summary>The same for a table, where a sound set plays in place of the machine.</summary>
    public static string? SourceFor(LocalTable table) => SourceOf(table.Emulator) is "PinMAME" && SoundSet.Find(table) is { IsOn: true } ? "AltSound" : SourceOf(table.Emulator);

    private static string GainOf(string source) => $"AudioSource.{source}.Gain";

    /// <summary>The emulator's own levels for a table's machine. Only the built-in emulator has them, once the table has been played.</summary>
    private static (string Path, MachineMixer Mixer)? MixerOf(LocalTable table) =>
        table.RequiredRom is { } rom && SourceFor(table) == "PinMAME" && MachineMixer.PathFor(table.Folder, rom) is var path && MachineMixer.Read(path) is { } mixer ? (path, mixer) : null;

    /// <summary>The most the machine's sound can be set to for a table, in percent: twice, or as far as the emulator's own levels go when that is further.</summary>
    public static int MostMachine(LocalTable table) => (int)Math.Round(Math.Max(MostGain, MixerOf(table)?.Mixer.Headroom ?? 0) * 100);

    /// <summary>
    /// How much of what it could give the machine's sound is at, in percent, for a machine that the emulator starts soft
    /// and nobody has turned up: 20 for one at a fifth. Null for every other table.
    /// </summary>
    public static int? LeftSoftAt(LocalTable table) =>
        MixerOf(table) is var (_, mixer) && mixer.IsLeftSoft ? (int)Math.Round(100 / mixer.Headroom) : null;

    /// <summary>Turns a machine up as far as the emulator's own levels go, and no further. The playfield's sounds stay as they are.</summary>
    public static void TurnUp(LocalTable table)
    {
        if (MixerOf(table) is var (_, mixer))
        {
            Save(table, new TableSound((int)Math.Round(mixer.Headroom * 100), Read(table).Playfield));
        }
    }

    /// <summary>What the table has of its own.</summary>
    public static TableSound Read(LocalTable table)
    {
        var file = TableOptions.PathFor(table.TablePath);
        var set = File.Exists(file) ? In(file, SourceFor(table)) : (Gain: null, Playfield: null);
        var times = MixerOf(table)?.Mixer.Times ?? 1;
        var raised = Math.Abs(times - 1) > 0.004;
        return new TableSound(set.Gain is null && !raised ? null : (int)Math.Round((set.Gain ?? 1) * times * 100), set.Playfield);
    }

    /// <summary>What counts for every table that has no say of its own: Visual Pinball's settings, or what it starts with.</summary>
    public static (int Machine, int Playfield) Usual(string? settingsFile, string? emulator) => UsualOf(settingsFile, SourceOf(emulator));

    /// <summary>The same for the sound that a table plays.</summary>
    public static (int Machine, int Playfield) Usual(string? settingsFile, LocalTable table) => UsualOf(settingsFile, SourceFor(table));

    private static (int Machine, int Playfield) UsualOf(string? settingsFile, string? source)
    {
        var set = settingsFile is not null && File.Exists(settingsFile) ? In(settingsFile, source) : (Gain: null, Playfield: null);
        return ((int)Math.Round((set.Gain ?? 1) * 100), set.Playfield ?? 100);
    }

    private static (double? Gain, int? Playfield) In(string file, string? source)
    {
        var gain = source is not null && double.TryParse(VpxInstall.ReadSettingIn(file, Section, GainOf(source)), NumberStyles.Float, CultureInfo.InvariantCulture, out var times)
            ? (double?)Math.Clamp(times, 0, MostGain) : null;
        var playfield = double.TryParse(VpxInstall.ReadSettingIn(file, Section, Playing), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            ? (int?)Math.Clamp((int)Math.Round(percent), 0, MostPlayfield) : null;
        return (gain, playfield);
    }

    /// <summary>
    /// Saves a table's own volumes, and takes out the ones it is to have no say in. Every other line of the settings file
    /// stays, and a file is only made when there is something to say.
    /// </summary>
    public static void Save(LocalTable table, TableSound sound)
    {
        var file = TableOptions.PathFor(table.TablePath);
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [Playing] = sound.Playfield is { } playfield ? Math.Clamp(playfield, 0, MostPlayfield).ToString(CultureInfo.InvariantCulture) : null,
        };
        if (SourceFor(table) is { } source)
        {
            // Louder goes to the emulator's own levels first, which add no noise, and Visual Pinball does the rest.
            var wanted = sound.Machine is { } machine ? Math.Clamp(machine, 0, MostMachine(table)) / 100.0 : (double?)null;
            var times = MixerOf(table) is var (path, mixer) ? mixer.Save(path, wanted is > 1 ? wanted.Value : 1) : 1;
            settings[GainOf(source)] = wanted is { } all ? Math.Clamp(all / times, 0, MostGain).ToString("0.###", CultureInfo.InvariantCulture) : null;
        }

        var before = File.Exists(file) ? File.ReadAllText(file) : "";
        var after = TableOptions.With(before, $"[{Section}]", settings);
        if (after == before || (before.Length == 0 && settings.Values.All(value => value is null)))
        {
            return;
        }

        if (!TableOptions.CanBeSaved(table.TablePath))
        {
            throw new InvalidOperationException("This table takes its camera from an old camera file, and would stop doing so once it has a settings file. Its volume can be changed in Visual Pinball's own menu while you play (F12).");
        }

        var part = file + ".part";
        File.WriteAllText(part, after);
        File.Move(part, file, overwrite: true);
    }
}
