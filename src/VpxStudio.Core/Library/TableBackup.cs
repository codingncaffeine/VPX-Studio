using System.IO.Compression;

namespace VpxStudio.Core.Library;

/// <summary>A backup that was made earlier.</summary>
/// <param name="Path">The archive.</param>
/// <param name="Made">When it was made.</param>
/// <param name="Tables">How many table folders it has something of.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record BackupInfo(string Path, DateTimeOffset Made, int Tables, long Size);

/// <summary>
/// Keeps what a player can't get back by downloading: each machine's memory, with its high scores and settings, the
/// emulator's file of sound levels, and the settings and information files beside each table. One backup is one archive
/// with the table folders' names in it, so it can be put back onto the same collection.
/// </summary>
public static class TableBackup
{
    private const string Ending = ".zip", Start = "tables ";

    /// <summary>The files of one table folder that belong in a backup, as paths below the folder.</summary>
    private static IEnumerable<string> FilesOf(string folder)
    {
        var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var (below, pattern) in new[] { (Path.Combine("pinmame", "nvram"), "*.nv"), (Path.Combine("pinmame", "cfg"), "*.cfg"), ("", "*.ini"), ("", "*.info") })
        {
            var where = Path.Combine(folder, below);
            if (Directory.Exists(where))
            {
                foreach (var file in Directory.EnumerateFiles(where, pattern, options))
                {
                    yield return Path.Combine(below, Path.GetFileName(file));
                }
            }
        }
    }

    /// <summary>Makes a backup of every table folder in the collection. Null when there was nothing to keep.</summary>
    public static BackupInfo? Create(LocalLibrary library, string backupsFolder, DateTimeOffset now)
    {
        var folders = library.Tables.Select(table => table.Folder).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(backupsFolder);
        var path = Path.Combine(backupsFolder, Start + now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture) + Ending);
        var part = path + ".part";
        var tables = 0;
        try
        {
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                foreach (var folder in folders)
                {
                    var any = false;
                    foreach (var file in FilesOf(folder))
                    {
                        zip.CreateEntryFromFile(Path.Combine(folder, file), Path.GetFileName(folder) + "/" + file.Replace('\\', '/'));
                        any = true;
                    }

                    tables += any ? 1 : 0;
                }
            }

            if (tables == 0)
            {
                return null;
            }

            File.Move(part, path, overwrite: true);
            return new BackupInfo(path, now, tables, new FileInfo(path).Length);
        }
        finally
        {
            File.Delete(part);
        }
    }

    /// <summary>The backups in a folder, the newest first.</summary>
    public static IReadOnlyList<BackupInfo> List(string backupsFolder)
    {
        var found = new List<BackupInfo>();
        if (!Directory.Exists(backupsFolder))
        {
            return found;
        }

        foreach (var file in new DirectoryInfo(backupsFolder).EnumerateFiles(Start + "*" + Ending))
        {
            try
            {
                using var zip = ZipFile.OpenRead(file.FullName);
                var tables = zip.Entries.Select(entry => entry.FullName.Split('/')[0]).Distinct(StringComparer.Ordinal).Count();
                var made = DateTimeOffset.TryParseExact(file.Name[Start.Length..^Ending.Length], "yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out var when) ? when : file.LastWriteTime;
                found.Add(new BackupInfo(file.FullName, made, tables, file.Length));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Not one of ours, or damaged: it is not offered.
            }
        }

        return found.OrderByDescending(one => one.Made).ToList();
    }

    /// <summary>
    /// Puts a backup's files back beside the tables that are still in the collection, by their folders' names. A table
    /// that is no longer there is left out. Returns how many table folders got their files back.
    /// </summary>
    public static int Restore(string backup, LocalLibrary library)
    {
        var folders = library.Tables.Select(table => table.Folder).Distinct(StringComparer.Ordinal).ToDictionary(folder => Path.GetFileName(folder), StringComparer.Ordinal);
        var restored = new HashSet<string>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(backup);
        foreach (var entry in zip.Entries)
        {
            // Only the places a backup is made from are written to, whatever an archive may claim.
            var parts = entry.FullName.Split('/');
            var below = parts.Length switch
            {
                2 when parts[1].EndsWith(".ini", StringComparison.OrdinalIgnoreCase) || parts[1].EndsWith(".info", StringComparison.OrdinalIgnoreCase) => "",
                4 when parts[1] == "pinmame" && parts[2] == "nvram" && parts[3].EndsWith(".nv", StringComparison.OrdinalIgnoreCase) => Path.Combine("pinmame", "nvram"),
                4 when parts[1] == "pinmame" && parts[2] == "cfg" && parts[3].EndsWith(".cfg", StringComparison.OrdinalIgnoreCase) => Path.Combine("pinmame", "cfg"),
                _ => null,
            };
            var name = parts[^1];
            if (below is null || name.Length == 0 || name != Path.GetFileName(name) || !folders.TryGetValue(parts[0], out var folder))
            {
                continue;
            }

            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, below)).FullName, name);
            entry.ExtractToFile(target + ".part", overwrite: true);
            File.Move(target + ".part", target, overwrite: true);
            restored.Add(folder);
        }

        return restored.Count;
    }
}
