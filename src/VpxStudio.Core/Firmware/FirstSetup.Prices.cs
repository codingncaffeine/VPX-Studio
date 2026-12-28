using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

public static partial class FirstSetup
{
    /// <summary>
    /// Machines that keep the prices of their three coin slots in memory that the maker filled in at the factory,
    /// and have no menu that loads them. The emulator starts such a machine with that memory blank, and a blank
    /// price buys nothing. For each: where the prices are in its saved memory.
    /// </summary>
    private static readonly Dictionary<string, int> PricesAt = new(StringComparer.OrdinalIgnoreCase)
    {
        ["atlantis"] = 0x438,
        ["black100"] = 0x433,
        ["blackblt"] = 0x6BA,
        ["cityslck"] = 0x6BA,
        ["dungdrag"] = 0x6BA,
        ["esclwrld"] = 0x433,
        ["hardbody"] = 0x6BA,
        ["hvymetal"] = 0x6BA,
        ["motrdome"] = 0x6B4,
        ["prtyanim"] = 0x6BA,
        ["specforc"] = 0x6BA,
        ["strngsci"] = 0x6BA,
        ["truckstp"] = 0x433,
    };

    /// <summary>How long the saved memory of these machines is.</summary>
    private const int PricedMemoryLength = 2094;

    /// <summary>How many of the bytes are the prices themselves. The rest of the block goes with them.</summary>
    private const int PriceBytes = 6;

    /// <summary>One coin for one credit in every slot, the way these machines left the factory.</summary>
    private static ReadOnlySpan<byte> FactoryPrices => [1, 1, 1, 1, 1, 1, 0, 0, 0];

    /// <summary>True for a table whose machine is one of these and has no prices: it was never started, or its prices are still blank.</summary>
    private static bool NeedsPrices(LocalTable table, string rom)
    {
        if (!PricesAt.TryGetValue(rom, out var at))
        {
            return false;
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        return !File.Exists(path) || HasNoPrices(File.ReadAllBytes(path), at);
    }

    private static bool HasNoPrices(byte[] memory, int at)
    {
        if (memory.Length != PricedMemoryLength)
        {
            return false;
        }

        var prices = memory.AsSpan(at, PriceBytes);
        return !prices.ContainsAnyExcept((byte)0xFF) || !prices.ContainsAnyExcept((byte)0);
    }

    /// <summary>
    /// Writes the factory prices into a table's memory. The machine is started on a copy first: it has to run with
    /// them and still have them when it stops, or the table is left as it was.
    /// </summary>
    private static async Task SetPricesAsync(string library, LocalTable table, string rom, int at, string workFolder, DateTimeOffset now, MachineRunner run, CancellationToken cancel)
    {
        var archive = Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");
        if (!File.Exists(archive))
        {
            throw new InvalidOperationException($"The table's ROM file, {rom}.zip, is not in its folder.");
        }

        var path = MachineSettings.MemoryPathFor(table, rom);
        var before = File.Exists(path) ? await File.ReadAllBytesAsync(path, cancel).ConfigureAwait(false) : null;
        if (before is not null && !HasNoPrices(before, at))
        {
            throw new InvalidOperationException("This machine has been set up already.");
        }

        var work = Path.Combine(workFolder, "setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            async Task<byte[]?> StartWith(string name, byte[]? memory)
            {
                var own = Path.Combine(work, name);
                Directory.CreateDirectory(Path.Combine(own, "roms"));
                Directory.CreateDirectory(Path.Combine(own, "nvram"));
                Directory.CreateDirectory(Path.Combine(own, "cfg"));
                File.Copy(archive, Path.Combine(own, "roms", rom + ".zip"));
                var saved = Path.Combine(own, "nvram", rom + ".nv");
                if (memory is not null)
                {
                    await File.WriteAllBytesAsync(saved, memory, cancel).ConfigureAwait(false);
                }

                return await run(library, rom, own, [MachineStep.Wait(StartTime)], cancel).ConfigureAwait(false) is not null && File.Exists(saved)
                    ? await File.ReadAllBytesAsync(saved, cancel).ConfigureAwait(false)
                    : null;
            }

            // A machine that was never started has no memory to put prices in, so it makes one first.
            var memory = before ?? await StartWith("new", null).ConfigureAwait(false);
            if (memory is not { Length: PricedMemoryLength })
            {
                throw new InvalidOperationException(memory is null
                    ? "The machine could not be run, so nothing was changed."
                    : "The machine's memory is not the size VPX Studio expects, so nothing was changed.");
            }

            var priced = memory.ToArray();
            FactoryPrices.CopyTo(priced.AsSpan(at));
            var after = await StartWith("priced", priced).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (after is not { Length: PricedMemoryLength } || !after.AsSpan(at, FactoryPrices.Length).SequenceEqual(FactoryPrices))
            {
                throw new InvalidOperationException("The machine did not keep the coin settings, so nothing was changed.");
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

            MachineSettings.Replace(path, part => File.WriteAllBytes(part, priced));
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
}
