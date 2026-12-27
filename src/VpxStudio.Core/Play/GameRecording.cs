using System.Globalization;
using System.IO.Compression;
using VpxStudio.Core.Library;

namespace VpxStudio.Core.Play;

/// <summary>
/// Every switch that closed or opened while a table was played, with its time, and the memory the machine began with. The
/// emulator plays it back to the same score, so it shows that the machine itself counted that score.
/// </summary>
/// <param name="Rom">The ROM that ran.</param>
/// <param name="Changes">How many times a switch closed or opened.</param>
/// <param name="Length">How long the machine ran until the last of them, by its own clock.</param>
/// <param name="Packed">The files, as a ZIP archive.</param>
public sealed record GameRecording(string Rom, int Changes, TimeSpan Length, byte[] Packed)
{
    /// <summary>What the emulator calls the files.</summary>
    internal const string Name = "vpxstudio";

    /// <summary>A recording larger than this is not kept. An hour of play takes far less.</summary>
    private const int MostBytes = 1024 * 1024, MostUnpacked = 64 * 1024 * 1024;
    private static readonly string[] Kinds = [".sw", ".inp", ".nv"];

    private static string FolderOf(LocalTable table) => Path.Combine(table.Folder, "pinmame", "inp");

    /// <summary>
    /// Makes room for a recording of the next game. False when the emulator keeps its files somewhere else than beside the
    /// table, or when there is no room to be made. Call it from a worker.
    /// </summary>
    public static bool Prepare(LocalTable table)
    {
        var folder = FolderOf(table);
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(folder)))
            {
                return false;
            }

            Clear(folder);
            Directory.CreateDirectory(folder);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Takes the recording of the game that is over, and leaves nothing of it beside the table. Null when there is none.</summary>
    public static GameRecording? Collect(LocalTable table)
    {
        var folder = FolderOf(table);
        try
        {
            var recording = Read(folder);
            Clear(folder);
            return recording;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static GameRecording? Read(string folder)
    {
        var files = Kinds.Select(kind => Path.Combine(folder, Name + kind)).ToList();
        if (!files.All(File.Exists) || files.Sum(file => new FileInfo(file).Length) > MostUnpacked || Summary(File.ReadLines(files[0])) is not var (rom, changes, length))
        {
            return null;
        }

        using var packed = new MemoryStream();
        using (var archive = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
            {
                archive.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.SmallestSize);
            }
        }

        return packed.Length > MostBytes ? null : new GameRecording(rom, changes, length, packed.ToArray());
    }

    /// <summary>Reads a list of switches: a line with the ROM, then a line for each change with the millisecond, the switch and its state.</summary>
    internal static (string Rom, int Changes, TimeSpan Length)? Summary(IEnumerable<string> lines)
    {
        string? rom = null;
        var changes = 0;
        uint last = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith("game ", StringComparison.Ordinal))
            {
                rom = line[5..].Trim();
            }
            else if (line.Split(' ') is [var time, _, "0" or "1"] && uint.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var tick) && tick >= last)
            {
                last = tick;
                changes++;
            }
        }

        return rom is { Length: > 0 } && changes > 0 ? (rom, changes, TimeSpan.FromMilliseconds(last)) : null;
    }

    private static void Clear(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var kind in Kinds)
        {
            File.Delete(Path.Combine(folder, Name + kind));
        }

        // The player's own recordings can be in there.
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }
}
