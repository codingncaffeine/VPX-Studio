using System.Globalization;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Library;

/// <summary>
/// How loud one table is, apart from all the others. Visual Pinball reads both from the settings file beside the table,
/// before its own: how much louder or softer the emulator's sound is played, and the volume of the playfield's sounds.
/// Many older machines had a volume knob inside and no setting for it, so this is the only place to turn one up or down.
/// </summary>
/// <param name="Machine">The machine's own sound in percent, where 100 is as the emulator plays it. Null when the table has no say of its own.</param>
/// <param name="Playfield">The playfield's sounds in percent. Null when the table has no say of its own.</param>
public sealed record TableSound(int? Machine, int? Playfield)
{
    public const int MostMachine = 200, MostPlayfield = 100;
    private const string Section = "Player", Playing = "SoundVolume";

    /// <summary>The name Visual Pinball has for the sound of a table's emulator, or null for a table that runs none it plays sound for.</summary>
    public static string? SourceOf(string? emulator) =>
        emulator is null ? null : Vpmu.Is(emulator) ? "VPMU" : emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase) ? "PinMAME" : null;

    private static string GainOf(string source) => $"AudioSource.{source}.Gain";

    /// <summary>What the table's own settings file says.</summary>
    public static TableSound Read(string tablePath, string? emulator)
    {
        var file = TableOptions.PathFor(tablePath);
        return File.Exists(file) ? In(file, emulator) : new TableSound(null, null);
    }

    /// <summary>What counts for every table that has no say of its own: Visual Pinball's settings, or what it starts with.</summary>
    public static (int Machine, int Playfield) Usual(string? settingsFile, string? emulator)
    {
        var set = settingsFile is not null && File.Exists(settingsFile) ? In(settingsFile, emulator) : new TableSound(null, null);
        return (set.Machine ?? 100, set.Playfield ?? 100);
    }

    private static TableSound In(string file, string? emulator)
    {
        var gain = SourceOf(emulator) is { } source && double.TryParse(VpxInstall.ReadSettingIn(file, Section, GainOf(source)), NumberStyles.Float, CultureInfo.InvariantCulture, out var times)
            ? (int?)Math.Clamp((int)Math.Round(times * 100), 0, MostMachine) : null;
        var playfield = double.TryParse(VpxInstall.ReadSettingIn(file, Section, Playing), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            ? (int?)Math.Clamp((int)Math.Round(percent), 0, MostPlayfield) : null;
        return new TableSound(gain, playfield);
    }

    /// <summary>
    /// Writes a table's own volumes into its settings file, and takes out the ones it is to have no say in. Every other
    /// line of the file stays. A file is only made when there is something to say.
    /// </summary>
    public static void Save(string tablePath, string? emulator, TableSound sound)
    {
        var file = TableOptions.PathFor(tablePath);
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [Playing] = sound.Playfield is { } playfield ? Math.Clamp(playfield, 0, MostPlayfield).ToString(CultureInfo.InvariantCulture) : null,
        };
        if (SourceOf(emulator) is { } source)
        {
            settings[GainOf(source)] = sound.Machine is { } machine ? (Math.Clamp(machine, 0, MostMachine) / 100.0).ToString("0.##", CultureInfo.InvariantCulture) : null;
        }

        var before = File.Exists(file) ? File.ReadAllText(file) : "";
        var after = TableOptions.With(before, $"[{Section}]", settings);
        if (after == before || (before.Length == 0 && settings.Values.All(value => value is null)))
        {
            return;
        }

        if (!TableOptions.CanBeSaved(tablePath))
        {
            throw new InvalidOperationException("This table takes its camera from an old camera file, and would stop doing so once it has a settings file. Its volume can be changed in Visual Pinball's own menu while you play (F12).");
        }

        var part = file + ".part";
        File.WriteAllText(part, after);
        File.Move(part, file, overwrite: true);
    }
}
