using System.Text.Json;

namespace VpxStudio.Core.Library;

/// <summary>
/// The tables as they were when the Tables folder was last read, kept in a file. The app shows them at once when it
/// starts, while the folder is read again behind them: on a hard drive with hundreds of tables, that takes a while.
/// </summary>
public static class LibraryMemory
{
    // What a script says depends on how this app reads it, so another build of the app reads every script again.
    private static readonly string Build = typeof(LibraryMemory).Module.ModuleVersionId.ToString("N");

    private static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };
    private static readonly Lock Writing = new();

    private sealed record Kept(string Folder, string Build, List<LocalTable> Tables, List<ReadTable> Read);

    /// <summary>The tables of a folder as they were last time, or null when nothing is known about it. Touches the disk: call it from a worker.</summary>
    public static IReadOnlyList<LocalTable>? Load(string file, string? tablesFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(tablesFolder) || !File.Exists(file)
                || JsonSerializer.Deserialize<Kept>(File.ReadAllText(file), Options) is not { Tables: { } tables } kept
                || kept.Folder != tablesFolder || tables.Any(table => table is not { TablePath.Length: > 0, RomNames: not null, Stats: not null }))
            {
                return null;
            }

            if (kept.Build == Build && kept.Read is not null)
            {
                VpxFile.Remember(kept.Read);
            }

            return tables;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Keeps the tables of a folder for the next start. A folder that is not there now (a drive unplugged) leaves the file as it is.</summary>
    public static void Save(string file, string? tablesFolder, IEnumerable<LocalTable> tables)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(tablesFolder) || !Directory.Exists(tablesFolder))
            {
                return;
            }

            var all = tables.ToList();
            var text = JsonSerializer.SerializeToUtf8Bytes(new Kept(tablesFolder, Build, all, VpxFile.Remembered(all.Select(table => table.TablePath))), Options);
            lock (Writing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file + ".part", text);
                File.Move(file + ".part", file, overwrite: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next start reads the folder first, as the first one did.
        }
    }
}
