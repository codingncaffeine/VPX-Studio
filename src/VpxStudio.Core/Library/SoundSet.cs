using System.Text.RegularExpressions;

namespace VpxStudio.Core.Library;

/// <summary>
/// Another set of sounds for a machine, which plays in place of its own. Visual Pinball uses the one that lies in a folder
/// with the ROM's name, so one that is put away under another name is off, and nothing of it is lost. Tables in the same
/// folder that run the same ROM share it. It touches the disk: use it from a worker.
/// </summary>
/// <param name="Folder">Where it lies now.</param>
public sealed partial record SoundSet(string Folder, bool IsOn)
{
    private const string Off = " (off)", Lists = "altsound.csv", Settings = "altsound.ini";

    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };

    [GeneratedRegex(@"^(\s*rom_volume_ctrl\s*=\s*)(\w+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Follows();

    /// <summary>The sound set of a table's machine, or null when it has none.</summary>
    public static SoundSet? Find(LocalTable table) =>
        table.RequiredRom is { } rom && TableSound.SourceOf(table.Emulator ?? "VPinMAME") == "PinMAME" ? Find(table.Folder, rom) : null;

    internal static SoundSet? Find(string tableFolder, string rom)
    {
        try
        {
            // These are the places Visual Pinball looks in, in its order.
            var places = new[] { Path.Combine(tableFolder, "altsound"), Path.Combine(tableFolder, "pinmame", "altsound") }.Where(Directory.Exists).ToList();
            foreach (var isOn in new[] { true, false })
            {
                if (places.SelectMany(place => Directory.EnumerateDirectories(place, isOn ? rom : rom + Off, AnyCase))
                    .FirstOrDefault(folder => Directory.EnumerateFileSystemEntries(folder).Any()) is { } found)
                {
                    return new SoundSet(found, isOn);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>Turns it on or off, and gives it as it is then. Visual Pinball must not be running.</summary>
    public SoundSet Turn(bool on)
    {
        if (on == IsOn)
        {
            return this;
        }

        var target = on ? Folder[..^Off.Length] : Folder + Off;
        if (Directory.Exists(target))
        {
            // Another set was put away, or an empty folder stands there. It stays, under a name of its own.
            var number = 1;
            while (Directory.Exists($"{target} (older {number})"))
            {
                number++;
            }

            Directory.Move(target, $"{target} (older {number})");
        }

        Directory.Move(Folder, target);
        return new SoundSet(target, on);
    }

    /// <summary>
    /// True when the set plays far too softly. The volume that these machines send runs to 31, and the player of sound sets
    /// takes it for a part of 127, unless it is told not to go by it.
    /// </summary>
    /// <param name="hardwareScript">The hardware script the table loads.</param>
    public bool IsMuffled(string? hardwareScript)
    {
        if (!IsOn || hardwareScript?.StartsWith("wpc", StringComparison.OrdinalIgnoreCase) != true)
        {
            return false;
        }

        try
        {
            var settings = Path.Combine(Folder, Settings);
            return File.Exists(settings)
                ? Follows().Match(File.ReadAllText(settings)) is { Success: true } set && set.Groups[2].Value is not ("0" or "false")
                : File.Exists(Path.Combine(Folder, Lists));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Has the set play at its own loudness, whatever volume the machine sends.</summary>
    public void PlayAtFull()
    {
        var file = Path.Combine(Folder, Settings);
        if (File.Exists(file))
        {
            File.WriteAllText(file, Follows().Replace(File.ReadAllText(file), "${1}0"));
        }
        else if (File.Exists(Path.Combine(Folder, Lists)))
        {
            // Visual Pinball would make this file at the first start. The rest of it is as it makes it.
            File.WriteAllText(file, "[system]\nrecord_sound_cmds = 0\nnew_sound_commands = 0\nrom_volume_ctrl = 0\ncmd_skip_count = 0\nuse_loop_points = 0\n\n[format]\nformat = altsound\n\n[logging]\nlogging_level = Error\n");
        }
    }
}
