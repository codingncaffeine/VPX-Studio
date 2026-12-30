using VpxStudio.Core.Library;

namespace VpxStudio.Core.Firmware;

/// <summary>How a machine's first run went.</summary>
public enum FirstRunResult
{
    /// <summary>The table has what a first run leaves, or runs no machine that could be started here.</summary>
    NotNeeded,

    /// <summary>The machine ran, and what it left is beside the table now.</summary>
    Done,

    /// <summary>The machine did not start, or left nothing behind.</summary>
    DidNotStart,
}

/// <summary>
/// A machine keeps its settings in a memory file and its sound levels in another, and the emulator only writes them when
/// a table closes. A table that was never played has neither, so nothing about it can be shown or changed. Here the
/// machine is started once on a copy, without a window or sound, and what it leaves is put beside the table: the same
/// files a first game would have left. It is also the plainest test there is of whether the machine starts at all.
/// </summary>
public static class FirstRun
{
    /// <summary>Long enough for a machine to start and put its memory in order.</summary>
    private const int RunTime = 9_000;

    /// <summary>True for a table with a machine the built-in emulator runs, whose ROM is there, and which has no memory or no levels yet.</summary>
    public static bool IsNeeded(LocalTable table) =>
        table.RequiredRom is { } rom && table.HasRequiredRom && (table.Emulator is null || table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase))
        && (!File.Exists(MachineSettings.MemoryPathFor(table, rom)) || !File.Exists(MachineMixer.PathFor(table.Folder, rom)));

    /// <summary>
    /// Removes the copies of runs that were cut short, which happens when the app is closed during one. Recent ones stay,
    /// because another copy of the app may be at work on them.
    /// </summary>
    public static void ClearLeftovers(string workFolder)
    {
        try
        {
            foreach (var folder in new[] { "first-run-*", "setup-*" }.SelectMany(name => Directory.GetDirectories(workFolder, name)).Where(folder => DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > TimeSpan.FromHours(1)))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // They only take up room, and the next start tries again.
        }
    }

    /// <summary>Runs the machine once and keeps what it leaves. Files the table already has are never replaced.</summary>
    /// <param name="library">The emulator's library in the Visual Pinball install.</param>
    /// <param name="table">The table.</param>
    /// <param name="workFolder">Where the copy goes while this runs.</param>
    /// <param name="run">Runs the machine.</param>
    /// <param name="cancel">Stops it and leaves the table as it was.</param>
    public static async Task<FirstRunResult> RunAsync(string? library, LocalTable table, string workFolder, MachineRunner run, CancellationToken cancel = default)
    {
        if (library is null || !IsNeeded(table) || table.RequiredRom is not { } rom)
        {
            return FirstRunResult.NotNeeded;
        }

        var roms = Path.Combine(table.Folder, "pinmame", "roms");
        var work = Path.Combine(workFolder, "first-run-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "roms"));
            Directory.CreateDirectory(Path.Combine(work, "nvram"));
            Directory.CreateDirectory(Path.Combine(work, "cfg"));

            // A ROM may take files from another one in the same folder, so all of them go along. What the table has
            // of the two files goes along too: the machine then starts the way it would for the player.
            foreach (var archive in Directory.EnumerateFiles(roms, "*.zip"))
            {
                File.Copy(archive, Path.Combine(work, "roms", Path.GetFileName(archive)));
            }

            (string Has, string Made)[] files =
            [
                (MachineSettings.MemoryPathFor(table, rom), Path.Combine(work, "nvram", rom + ".nv")),
                (MachineMixer.PathFor(table.Folder, rom), Path.Combine(work, "cfg", rom + ".cfg")),
            ];
            foreach (var (has, made) in files.Where(file => File.Exists(file.Has)))
            {
                File.Copy(has, made);
            }

            if (await run(library, rom, work, [MachineStep.Wait(RunTime)], cancel).ConfigureAwait(false) is null || !files.All(file => File.Exists(file.Made)))
            {
                return FirstRunResult.DidNotStart;
            }

            // The table may have been played in the meantime, and then the emulator's own files are there.
            foreach (var (has, made) in files.Where(file => !File.Exists(file.Has)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(has)!);
                try
                {
                    File.Copy(made, has);
                }
                catch (IOException) when (File.Exists(has))
                {
                    // A table that closed just now has written its own, which is the one to keep.
                }
            }

            return FirstRunResult.Done;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return FirstRunResult.DidNotStart;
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
