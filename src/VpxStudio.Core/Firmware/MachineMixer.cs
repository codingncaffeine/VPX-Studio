namespace VpxStudio.Core.Firmware;

/// <summary>
/// How loud the emulator plays each of a machine's sound channels. Every machine's channels have a level the emulator
/// starts them at, in percent, and some machines start far below what they could be: a machine with one channel at 20
/// comes out at a fifth of another whose channels are at 100. The emulator keeps the levels in a file beside the table,
/// which it writes when a table closes, and takes them from there as long as the levels it started with are the same.
/// </summary>
public sealed class MachineMixer
{
    /// <summary>The file ends with the levels the channels started at, then the levels they have now, one byte for each of this many channels.</summary>
    private const int Channels = 25, Most = 100;
    private const byte Unused = 0xFF;
    private static ReadOnlySpan<byte> Mark => "MAMECFG"u8;
    private readonly byte[] _file;

    private MachineMixer(byte[] file)
    {
        _file = file;
    }

    private ReadOnlySpan<byte> Started => _file.AsSpan(_file.Length - (2 * Channels), Channels);
    private ReadOnlySpan<byte> Now => _file.AsSpan(_file.Length - Channels, Channels);

    /// <summary>Where the emulator keeps the levels for a table's ROM.</summary>
    public static string PathFor(string tableFolder, string rom) => Path.Combine(tableFolder, "pinmame", "cfg", rom + ".cfg");

    /// <summary>The levels in a file. Null when there is no such file yet (the emulator makes it the first time a table closes), or it is not one this was written for.</summary>
    public static MachineMixer? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || File.ReadAllBytes(path) is not { Length: > (2 * Channels) + 8 } file || !file.AsSpan().StartsWith(Mark))
            {
                return null;
            }

            var mixer = new MachineMixer(file);
            var started = mixer.Started;
            var now = mixer.Now;
            var used = 0;
            for (var channel = 0; channel < Channels; channel++)
            {
                // A channel is used in both lists or in neither, and no level is above 100.
                if ((started[channel] == Unused) != (now[channel] == Unused) || (started[channel] != Unused && (started[channel] > Most || now[channel] > Most)))
                {
                    return null;
                }

                used += started[channel] is not Unused and > 0 ? 1 : 0;
            }

            return used > 0 ? mixer : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A machine that starts at half of what its channels can give, or lower, is one a player would call quiet beside the
    /// others. The makers of those machines put a volume knob inside, which the emulator does not have.
    /// </summary>
    private const double Soft = 2;

    /// <summary>How long the machine runs for the emulator to write its file.</summary>
    private const int ShortRun = 2_500;

    /// <summary>True when the emulator starts the machine soft and nobody has turned it up yet.</summary>
    public bool IsLeftSoft => Headroom >= Soft && Times < 1.05;

    /// <summary>
    /// The levels for a table, also for one that was never played: the emulator only writes its file when a table closes,
    /// so for such a table the machine is run for a moment on a copy, without a window or sound, and the file it leaves
    /// is put beside the table. Null when there is no machine to run, or the file is not one this was written for.
    /// </summary>
    /// <param name="library">The emulator's library in the Visual Pinball install.</param>
    /// <param name="table">The table.</param>
    /// <param name="workFolder">Where the copy goes while this runs.</param>
    /// <param name="run">Runs the machine.</param>
    /// <param name="cancel">Stops it and leaves the table as it was.</param>
    public static async Task<MachineMixer?> EnsureAsync(string? library, Library.LocalTable table, string workFolder, MachineRunner run, CancellationToken cancel = default)
    {
        if (table.RequiredRom is not { } rom || (table.Emulator is not null && !table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var path = PathFor(table.Folder, rom);
        var roms = Path.Combine(table.Folder, "pinmame", "roms");
        if (File.Exists(path) || library is null || !table.HasRequiredRom || !Directory.Exists(roms))
        {
            return Read(path);
        }

        var work = Path.Combine(workFolder, "levels-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "roms"));
            Directory.CreateDirectory(Path.Combine(work, "nvram"));
            Directory.CreateDirectory(Path.Combine(work, "cfg"));

            // A ROM may take files from another one in the same folder, so all of them go along.
            foreach (var archive in Directory.EnumerateFiles(roms, "*.zip"))
            {
                File.Copy(archive, Path.Combine(work, "roms", Path.GetFileName(archive)));
            }

            var written = Path.Combine(work, "cfg", rom + ".cfg");
            if (await run(library, rom, work, [MachineStep.Wait(ShortRun)], cancel).ConfigureAwait(false) is null || Read(written) is null)
            {
                return null;
            }

            // The table may have been played in the meantime, and then the emulator's own file is there.
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(written, path);
            }

            return Read(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, recursive: true);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The work folder is emptied at the next start.
            }
        }
    }

    /// <summary>How many times louder than the emulator starts it the machine can be made here: 5 for one whose loudest channel starts at 20.</summary>
    public double Headroom
    {
        get
        {
            var loudest = 0;
            foreach (var level in Started)
            {
                loudest = level is not Unused && level > loudest ? level : loudest;
            }

            return (double)Most / loudest;
        }
    }

    /// <summary>How many times louder than the emulator starts it the machine is now. The channel that was raised least says.</summary>
    public double Times
    {
        get
        {
            var least = double.MaxValue;
            for (var channel = 0; channel < Channels; channel++)
            {
                if (Started[channel] is not Unused and > 0)
                {
                    least = Math.Min(least, (double)Now[channel] / Started[channel]);
                }
            }

            return least;
        }
    }

    /// <summary>
    /// Makes every channel so many times louder than the emulator starts it, as far as the levels go, and saves that.
    /// The channels keep their balance. Returns how many times louder it really is, which the rounding of levels changes a little.
    /// </summary>
    public double Save(string path, double times)
    {
        times = Math.Clamp(times, 1.0 / Most, Headroom);
        var changed = _file.ToArray();
        for (var channel = 0; channel < Channels; channel++)
        {
            if (Started[channel] is not Unused and > 0)
            {
                changed[^(Channels - channel)] = (byte)Math.Clamp((int)Math.Round(Started[channel] * times), 1, Most);
            }
        }

        if (!changed.AsSpan().SequenceEqual(_file))
        {
            var part = path + ".part";
            File.WriteAllBytes(part, changed);
            File.Move(part, path, overwrite: true);
        }

        return new MachineMixer(changed).Times;
    }
}
