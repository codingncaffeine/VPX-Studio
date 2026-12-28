using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using VpxStudio.Core.Library;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Firmware;

public static partial class FirstSetup
{
    /// <summary>
    /// Machines that run on VPMU and open a setup of their own when their memory is new. Until someone saves it with the
    /// buttons behind the coin door, no game starts. For each family of ROM names: the switch that is closed while the coin
    /// door is shut. The buttons behind the door follow from it.
    /// </summary>
    private static readonly Dictionary<string, int> CoinDoors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aero"] = 123, ["aiq"] = 125, ["beastie"] = 124, ["beatles"] = 124, ["bksor"] = 1025, ["bm66"] = 124, ["dnd"] = 1024, ["dpool"] = 124,
        ["ehoh"] = 1024, ["ff"] = 1024, ["godzilla"] = 125, ["gotg"] = 124, ["iron"] = 124, ["jaws"] = 1024, ["jb007"] = 1024, ["jb60"] = 1024,
        ["jpark"] = 125, ["jw"] = 1024, ["kkong"] = 1024, ["lz"] = 124, ["mando"] = 124, ["mtlr"] = 1024, ["munsters"] = 1024, ["rush"] = 1024,
        ["stle"] = 1024, ["stp"] = 1024, ["swars"] = 124, ["tmnt"] = 124, ["uxm"] = 1024, ["venom"] = 1024,
    };

    /// <summary>The home edition of one machine has its door switch in another place.</summary>
    private const string HomeEdition = "jpark", HomeEnding = "e";
    private const int HomeCoinDoor = 124;

    /// <summary>The program's own name for the setting that says the setup was saved. A program without it has no such setup.</summary>
    private static readonly byte[] SetupSetting = "GUIDED SETUP COMPLETED"u8.ToArray();

    /// <summary>The machine's settings are kept as numbered copies under this name, a new one for every change.</summary>
    private const string Settings = "LKRAM";

    /// <summary>The highest number a new machine's own first start leaves behind. A higher one means that someone saved a change.</summary>
    private const uint NewestOfANewMachine = 2;

    /// <summary>What a copy of the settings begins with, where its own sum is, and how long a setting's record is.</summary>
    private const int SettingsHeader = 64, RecordLength = 16, MostSettings = 4 * 1024 * 1024, MostProgram = 64 * 1024 * 1024;
    private static ReadOnlySpan<byte> SettingsMark => "NFI2"u8;

    /// <summary>How long the machine takes to start and to open its setup, with time to spare for a slow disk.</summary>
    private const int GuidedStartTime = 45_000;

    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime Written), bool> AsksForSetup = new();

    /// <summary>The coin door's switch and the Select and Minus buttons behind it, or null for a machine that is not known.</summary>
    internal static (int Door, int Select, int Minus)? GuidedButtons(string rom)
    {
        var title = rom.Split('_')[0];
        if (!CoinDoors.TryGetValue(title, out var door))
        {
            return null;
        }

        if (title.Equals(HomeEdition, StringComparison.OrdinalIgnoreCase) && rom.EndsWith(HomeEnding, StringComparison.OrdinalIgnoreCase))
        {
            door = HomeCoinDoor;
        }

        // The board's own inputs are numbered from 101, or from 1001 on machines with more than a hundred switches.
        var board = door >= 1000 ? 1000 : 100;
        return (door, board + 9, board + 11);
    }

    /// <summary>True for a table on VPMU whose machine would open its own setup: it has a usable game file, and its memory is new or has never had a change saved.</summary>
    private static bool NeedsGuidedSetup(LocalTable table, string rom)
    {
        if (GuidedButtons(rom) is null)
        {
            return false;
        }

        var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
        var about = new FileInfo(archive);
        if (!about.Exists || !AsksForSetup.GetOrAdd((archive, about.Length, about.LastWriteTimeUtc), _ => ProgramHasSetup(archive)))
        {
            return false;
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        return !File.Exists(path) || IsNewMachine(File.ReadAllBytes(path));
    }

    private static bool ProgramHasSetup(string archive)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            if (zip.GetEntry("game") is not { Length: > 0 and <= MostProgram } entry)
            {
                return false;
            }

            var program = new byte[entry.Length];
            using var stream = entry.Open();
            stream.ReadExactly(program);
            return program.AsSpan().IndexOf(SetupSetting) >= 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool IsNewMachine(byte[] memory) => SettingsCopies(memory) is var copies && (copies.Count == 0 || copies.Keys.Max() <= NewestOfANewMachine);

    /// <summary>The numbered copies of the machine's settings in its saved memory.</summary>
    internal static SortedDictionary<uint, byte[]> SettingsCopies(byte[] memory)
    {
        // A file in there is its name's length, the name, the length of what it holds, and that.
        var copies = new SortedDictionary<uint, byte[]>();
        var folder = System.Text.Encoding.ASCII.GetBytes("/" + Settings + "/");
        const int digits = 8;
        for (var at = memory.AsSpan().IndexOf(folder); at >= 0;)
        {
            var name = at + folder.Length;
            var data = name + digits + 4;
            if (data <= memory.Length
                && uint.TryParse(System.Text.Encoding.ASCII.GetString(memory, name, digits), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var number)
                && BinaryPrimitives.ReadUInt32LittleEndian(memory.AsSpan(name + digits)) is > SettingsHeader and <= MostSettings and var length
                && data + length <= memory.Length && memory.AsSpan(data).StartsWith(SettingsMark))
            {
                copies[number] = memory.AsSpan(data, (int)length).ToArray();
            }

            var next = memory.AsSpan(name).IndexOf(folder);
            at = next < 0 ? -1 : name + next;
        }

        return copies;
    }

    /// <summary>
    /// True when the machine saved its setup between two states of its memory: there is a newer copy of its settings, and
    /// in it a setting that was nothing has a value. Turning a setting that had a value up or down does not count.
    /// </summary>
    internal static bool SavedItsSetup(byte[]? before, byte[] after)
    {
        var copies = SettingsCopies(after);
        if (copies.Count < 2 || (before is not null && SettingsCopies(before) is { Count: > 0 } earlier && copies.Keys.Max() <= earlier.Keys.Max()))
        {
            return false;
        }

        var (newest, previous) = (copies.Values.Last(), copies.Values.ElementAt(copies.Count - 2));
        if (newest.Length != previous.Length)
        {
            return false;
        }

        var last = -1;
        for (var at = SettingsHeader; at < newest.Length; at++)
        {
            if (newest[at] == previous[at])
            {
                continue;
            }

            // The first byte of each record that changed says what became of it.
            if ((last < 0 || at - last >= RecordLength) && previous[at] == 0)
            {
                return true;
            }

            last = last < 0 || at - last >= RecordLength ? at : last;
        }

        return false;
    }

    /// <summary>
    /// Saves the machine's own setup as it comes: the coin door is opened, the button that steps back from the first line
    /// to "save and exit" is pressed, then the one that selects it. It runs on a copy, and the table only gets the memory
    /// when the machine has saved its setup in it.
    /// </summary>
    private static async Task SaveGuidedSetupAsync(string library, LocalTable table, string rom, string workFolder, DateTimeOffset now, MachineRunner run, CancellationToken cancel)
    {
        var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
        if (GuidedButtons(rom) is not var (door, select, minus) || !File.Exists(archive))
        {
            throw new InvalidOperationException("This table's machine can't be set up from here.");
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        var before = File.Exists(path) ? await File.ReadAllBytesAsync(path, cancel).ConfigureAwait(false) : null;
        if (before is not null && !IsNewMachine(before))
        {
            throw new InvalidOperationException("This machine has been set up already.");
        }

        var work = Path.Combine(workFolder, "setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "roms"));
            Directory.CreateDirectory(Path.Combine(work, "nvram"));
            Directory.CreateDirectory(Path.Combine(work, "cfg"));
            LinkOrCopy(archive, Path.Combine(work, "roms", rom + ".zip"));
            var saved = Path.Combine(work, "nvram", rom + ".nv");
            if (before is not null)
            {
                await File.WriteAllBytesAsync(saved, before, cancel).ConfigureAwait(false);
            }

            // The door is shut again before the machine stops, as it would be before anyone plays.
            MachineStep[] steps =
            [
                MachineStep.Wait(GuidedStartTime), MachineStep.Set(door, 0), MachineStep.Wait(1_500),
                MachineStep.Press(minus, 1_200), MachineStep.Press(select, 3_000), MachineStep.Set(door, 1), MachineStep.Wait(6_000),
            ];
            var ran = await run(library, rom, work, steps, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            var after = ran is not null && File.Exists(saved) ? await File.ReadAllBytesAsync(saved, cancel).ConfigureAwait(false) : null;
            if (after is null)
            {
                throw new InvalidOperationException("The machine could not be run, so nothing was changed.");
            }

            if (!SavedItsSetup(before, after))
            {
                throw new InvalidOperationException("The machine did not save its setup, so nothing was changed. The table's firmware tips have the steps to do it by hand.");
            }

            var meanwhile = File.Exists(path) ? await File.ReadAllBytesAsync(path, CancellationToken.None).ConfigureAwait(false) : null;
            if ((before is null) != (meanwhile is null) || (before is not null && !before.AsSpan().SequenceEqual(meanwhile)))
            {
                throw new InvalidOperationException("The table was played in the meantime, so nothing was changed.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (before is not null)
            {
                MachineSettings.KeepCopy(path, now);
            }

            MachineSettings.Replace(path, part => File.WriteAllBytes(part, after));

            // Without a layout beside the table, the machine's own screen may have no place on the player's.
            Vpmu.GiveScreenLayout(table.TablePath);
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

    /// <summary>A game file is several gigabytes, so the copy the machine runs on gets a link to it where the system allows one.</summary>
    private static void LinkOrCopy(string file, string link)
    {
        try
        {
            File.CreateSymbolicLink(link, file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            File.Copy(file, link);
        }
    }
}
