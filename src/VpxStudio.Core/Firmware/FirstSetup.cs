using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

public enum SetupKind
{
    /// <summary>The machine needs no setup, or none that can be done from here.</summary>
    None,

    /// <summary>The maker's settings are loaded through the machine's own menu.</summary>
    Menu,

    /// <summary>The prices of the coin slots are written into the machine's memory.</summary>
    Prices,

    /// <summary>The machine opens a setup of its own and starts no game until that is saved.</summary>
    OwnSetup,
}

/// <summary>
/// The first-time setup of a Gottlieb System 3 machine. A new one's memory is empty, and the machine takes that
/// for its settings: no coin buys a credit. Someone has to open its menu and load the maker's settings, once.
/// Here the machine does it on a copy, with nobody at the buttons. The result only goes to the table after
/// a second start has shown that coins buy credits. Machines that have no such menu get the prices of their
/// coin slots written into their memory, and machines on VPMU get their own setup saved. Those are in the
/// other parts of this class.
/// </summary>
public static partial class FirstSetup
{
    private const int TestButton = -8, LeftFlipper = 143, RightFlipper = 141, StartButton = 4, CoinSlot = 0, Coins = 4;
    private const int StartTime = 9_000;

    /// <summary>The Start button and the menu's left button of a machine that has its buttons in other places.</summary>
    private const int OtherStartButton = 3, OtherLeftButton = 4;

    /// <summary>
    /// The menus these machines have. The newer one opens with a list to step through, the older ones ask for a
    /// button, which is not the same one on every machine. Each does nothing useful with another's presses, so
    /// all are tried and the coins decide.
    /// </summary>
    private static readonly MachineStep[][] Menus =
    [
        [
            MachineStep.Press(TestButton, 900), MachineStep.Press(TestButton, 900),
            MachineStep.Press(LeftFlipper, 600), MachineStep.Press(LeftFlipper, 600), MachineStep.Press(LeftFlipper, 600),
            MachineStep.Press(RightFlipper, 1500), MachineStep.Press(StartButton, 2300), MachineStep.Press(StartButton, 4300),
        ],
        [
            MachineStep.Press(TestButton, 1200), MachineStep.Press(LeftFlipper, 1500),
            MachineStep.Press(StartButton, 2300), MachineStep.Press(StartButton, 4300),
        ],
        [
            MachineStep.Press(TestButton, 1200), MachineStep.Press(OtherLeftButton, 1500),
            MachineStep.Press(OtherStartButton, 2300), MachineStep.Press(OtherStartButton, 4300),
        ],
    ];

    /// <summary>About how long the setup takes, for the player to know.</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds((2 * StartTime) + Menus.Max(menu => menu.Sum(step => step.Second)) + 5_000);

    /// <summary>About how long a kind of setup takes.</summary>
    public static TimeSpan DurationOf(SetupKind kind) => kind == SetupKind.OwnSetup ? TimeSpan.FromMilliseconds(GuidedStartTime + 20_000) : Duration;

    /// <summary>True for the maps of machines that need this.</summary>
    internal static bool IsFor(MemoryMap map) => map.Platform.StartsWith("gottlieb-system3", StringComparison.Ordinal) && map is { BallsAt: not null, CreditsAt: not null, Regions: [{ Address: 0 }] };

    /// <summary>True when a table's machine has never been set up: it has saved nothing yet, or a game has no balls.</summary>
    /// <param name="program">The Visual Pinball program, whose emulator runs the machine.</param>
    /// <param name="table">The table.</param>
    /// <param name="vpmu">VPMU's library, for the tables that run on it. Null when Visual Pinball has no VPMU.</param>
    public static bool IsNeeded(string? program, LocalTable table, string? vpmu = null) => KindOf(program, table, vpmu) != SetupKind.None;

    /// <summary>The setup a table's machine still needs.</summary>
    public static SetupKind KindOf(string? program, LocalTable table, string? vpmu = null)
    {
        try
        {
            if (table.RequiredRom is not { } rom || !table.HasRequiredRom)
            {
                return SetupKind.None;
            }

            if (Vpx.Vpmu.Is(table.Emulator))
            {
                return vpmu is not null && File.Exists(vpmu) && NeedsGuidedSetup(table, rom) ? SetupKind.OwnSetup : SetupKind.None;
            }

            if ((table.Emulator is not null && !table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase)) || MachineProcess.LibraryFor(program) is null)
            {
                return SetupKind.None;
            }

            return NeedsPrices(table, rom) ? SetupKind.Prices : IsNeeded(MemoryMap.Load(program, rom), table) ? SetupKind.Menu : SetupKind.None;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return SetupKind.None;
        }
    }

    internal static bool IsNeeded(MemoryMap? map, LocalTable table)
    {
        if (map is null || table.RequiredRom is not { } rom || !IsFor(map))
        {
            return false;
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        if (!File.Exists(path))
        {
            return true;
        }

        var memory = File.ReadAllBytes(path);
        return memory.Length == map.FileLength && memory[map.BallsAt!.Value] == 0;
    }

    /// <summary>
    /// Sets a table's machine up. Throws <see cref="InvalidOperationException"/>, with words for the player, when that
    /// did not work; the table is as it was then.
    /// </summary>
    /// <param name="program">The Visual Pinball program, whose emulator runs the machine.</param>
    /// <param name="table">The table.</param>
    /// <param name="workFolder">Where the copies go while this runs.</param>
    /// <param name="now">The time, for the name of the copy of the old memory.</param>
    /// <param name="run">Runs the machine; <see cref="MachineProcess.RunAsync"/> unless a test stands in for it.</param>
    /// <param name="cancel">Stops the setup and leaves the table as it was.</param>
    /// <param name="vpmu">VPMU's library, for the tables that run on it.</param>
    public static async Task RunAsync(string? program, LocalTable table, string workFolder, DateTimeOffset now, MachineRunner run, CancellationToken cancel, string? vpmu = null)
    {
        if (table.RequiredRom is { } own && Vpx.Vpmu.Is(table.Emulator))
        {
            if (vpmu is null || !File.Exists(vpmu))
            {
                throw new InvalidOperationException("This table's machine can't be set up from here.");
            }

            await SaveGuidedSetupAsync(vpmu, table, own, workFolder, now, run, cancel).ConfigureAwait(false);
            return;
        }

        if (table.RequiredRom is { } priced && MachineProcess.LibraryFor(program) is { } emulator && PricesAt.TryGetValue(priced, out var at))
        {
            await SetPricesAsync(emulator, table, priced, at, workFolder, now, run, cancel).ConfigureAwait(false);
            return;
        }

        if (table.RequiredRom is not { } rom || MachineProcess.LibraryFor(program) is not { } library || MemoryMap.Load(program, rom) is not { } map || !IsFor(map))
        {
            throw new InvalidOperationException("This table's machine can't be set up from here.");
        }

        var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
        if (!File.Exists(archive))
        {
            throw new InvalidOperationException($"The table's ROM file, {rom}.zip, is not in its folder.");
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        var before = File.Exists(path) ? await File.ReadAllBytesAsync(path, cancel).ConfigureAwait(false) : null;
        if (!IsNeeded(map, table))
        {
            throw new InvalidOperationException("This machine has been set up already.");
        }

        var work = Path.Combine(workFolder, "setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var others = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var tries = Menus.Select((menu, index) => TryAsync(library, rom, archive, map, Path.Combine(work, index.ToString(System.Globalization.CultureInfo.InvariantCulture)), menu, run, others.Token)).ToList();
            byte[]? memory = null;
            Exception? failure = null;
            try
            {
                while (tries.Count > 0 && memory is null)
                {
                    var done = await Task.WhenAny(tries).ConfigureAwait(false);
                    tries.Remove(done);
                    try
                    {
                        memory = await done.ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                    {
                        failure = error;
                    }
                }
            }
            finally
            {
                // One worked, none is left, or the player stopped it. A machine that still runs is stopped before its folder goes.
                await others.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(tries.Select(task => task.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default))).ConfigureAwait(false);
            }

            cancel.ThrowIfCancellationRequested();
            if (memory is null)
            {
                throw new InvalidOperationException(failure is null
                    ? "The machine still took no coins after this, so nothing was changed. The table's firmware tips have the steps to do it by hand."
                    : $"The machine could not be run, so nothing was changed: {failure.Message}");
            }

            var after = File.Exists(path) ? await File.ReadAllBytesAsync(path, CancellationToken.None).ConfigureAwait(false) : null;
            if ((before is null) != (after is null) || (before is not null && !before.AsSpan().SequenceEqual(after)))
            {
                throw new InvalidOperationException("The table was played in the meantime, so nothing was changed.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (before is not null)
            {
                MachineSettings.KeepCopy(path, now);
            }

            MachineSettings.Replace(path, part => File.WriteAllBytes(part, memory));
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

    /// <summary>Goes through one menu from empty memory, then starts the machine again and puts coins in. Null when they buy nothing.</summary>
    private static async Task<byte[]?> TryAsync(string library, string rom, string archive, MemoryMap map, string folder, MachineStep[] menu, MachineRunner run, CancellationToken cancel)
    {
        string Prepare(string name, byte[]? memory)
        {
            var own = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.Combine(own, "roms"));
            Directory.CreateDirectory(Path.Combine(own, "nvram"));
            Directory.CreateDirectory(Path.Combine(own, "cfg"));
            File.Copy(archive, Path.Combine(own, "roms", rom + ".zip"));
            if (memory is not null)
            {
                File.WriteAllBytes(Path.Combine(own, "nvram", rom + ".nv"), memory);
            }

            return own;
        }

        await Task.Yield();
        var setup = Prepare("setup", null);
        if (await run(library, rom, setup, [MachineStep.Wait(StartTime), .. menu], cancel).ConfigureAwait(false) is null)
        {
            return null;
        }

        var saved = Path.Combine(setup, "nvram", rom + ".nv");
        if (!File.Exists(saved) || await File.ReadAllBytesAsync(saved, cancel).ConfigureAwait(false) is not { } memory || memory.Length != map.FileLength || memory[map.BallsAt!.Value] == 0)
        {
            return null;
        }

        // The coins stay behind as credits, so this runs on a copy, and the memory from before is the one to keep.
        var coins = Enumerable.Repeat(MachineStep.Press(CoinSlot, 450), Coins);
        var read = await run(library, rom, Prepare("coins", memory), [MachineStep.Wait(StartTime), MachineStep.Read(map.CreditsAt!.Value), .. coins, MachineStep.Wait(1_500), MachineStep.Read(map.CreditsAt.Value)], cancel).ConfigureAwait(false);
        return read is [0, > 0] ? memory : null;
    }
}
