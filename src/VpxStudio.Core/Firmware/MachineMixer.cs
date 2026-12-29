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

    /// <summary>True when the emulator starts the machine soft and nobody has turned it up yet.</summary>
    public bool IsLeftSoft => Headroom >= Soft && Times < 1.05;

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
