namespace VpxStudio.Core.Library;

/// <summary>What removing a table takes away, worked out before anything is touched so the user can be told.</summary>
/// <param name="Paths">The folders and files that go.</param>
/// <param name="WholeFolder">True when the table's folder goes with everything in it.</param>
/// <param name="Folder">The table's folder.</param>
/// <param name="Files">How many files that is.</param>
/// <param name="Bytes">How much room they take.</param>
public sealed record RemovalPlan(IReadOnlyList<string> Paths, bool WholeFolder, string Folder, int Files, long Bytes);

/// <summary>
/// Removes a table from the Tables folder. A table that has its folder to itself takes the folder with it:
/// its ROMs, scores and settings belong to it. A table that shares its folder with others takes only its own
/// file and the files named after it. Nothing outside the Tables folder is ever touched.
/// </summary>
public static class TableRemoval
{
    public static RemovalPlan Plan(string tablesRoot, LocalTable table)
    {
        var root = Path.GetFullPath(tablesRoot).TrimEnd(Path.DirectorySeparatorChar);
        var file = Path.GetFullPath(table.TablePath);
        var folder = Path.GetDirectoryName(file)!;
        if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(file))
        {
            throw new InvalidOperationException("This table is not in your Tables folder anymore.");
        }

        var any = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var alone = folder != root
            && !Directory.EnumerateFiles(folder, "*.vpx", any).Any(other => !Path.GetFullPath(other).Equals(file, StringComparison.Ordinal) && !IsInCache(folder, other));
        var paths = new List<string>();
        if (alone)
        {
            paths.Add(folder);
        }
        else
        {
            // The table's own file, then everything named after it: its backglass, settings, script and media.
            var name = Path.GetFileNameWithoutExtension(file);
            paths.Add(file);
            paths.AddRange(Directory.EnumerateFiles(folder)
                .Where(other => other != file
                    && Path.GetFileNameWithoutExtension(other).Equals(name, StringComparison.OrdinalIgnoreCase)
                    && !Path.GetExtension(other).Equals(".vpx", StringComparison.OrdinalIgnoreCase)));
            var medias = Path.Combine(folder, "medias");
            if (Directory.Exists(medias))
            {
                paths.AddRange(Directory.EnumerateFiles(medias)
                    .Where(media => Path.GetFileNameWithoutExtension(media) is var title
                        && title.StartsWith('(') && title.IndexOf(") ", StringComparison.Ordinal) is > 0 and var close
                        && title[(close + 2)..].Equals(name, StringComparison.OrdinalIgnoreCase)));
            }

            var cache = Path.Combine(folder, "cache", name);
            if (Directory.Exists(cache))
            {
                paths.Add(cache);
            }
        }

        var files = 0;
        long bytes = 0;
        foreach (var path in paths)
        {
            if (new FileInfo(path).LinkTarget is not null)
            {
                files++;
            }
            else if (Directory.Exists(path))
            {
                foreach (var inside in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    files++;
                    bytes += inside.Length;
                }
            }
            else
            {
                files++;
                bytes += new FileInfo(path).Length;
            }
        }

        return new RemovalPlan(paths, alone, folder, files, bytes);
    }

    /// <summary>
    /// Carries a plan out with the given way of taking one file or folder away (the trash, or deleting for good).
    /// Stops at the first one that cannot be taken, and returns it; null when everything went.
    /// </summary>
    public static async Task<string?> RemoveAsync(string tablesRoot, RemovalPlan plan, Func<string, Task<bool>> take)
    {
        var root = Path.GetFullPath(tablesRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var path in plan.Paths)
        {
            // Checked again at the last moment: only what is inside the Tables folder, never the folder itself.
            var full = Path.GetFullPath(path);
            if (!full.StartsWith(root, StringComparison.Ordinal) || full.Length <= root.Length)
            {
                return path;
            }

            if ((File.Exists(full) || Directory.Exists(full)) && !await take(full).ConfigureAwait(false))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Deletes a file or folder for good. A link is removed as a link: what it points to is left alone.</summary>
    public static Task<bool> DeleteForGoodAsync(string path) => Task.Run(() =>
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null || File.Exists(path))
            {
                if (Directory.Exists(path) && !File.Exists(path))
                {
                    Directory.Delete(path, recursive: false);
                }
                else
                {
                    File.Delete(path);
                }
            }
            else if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });

    private static bool IsInCache(string folder, string file) =>
        Path.GetRelativePath(folder, file).Replace('\\', '/').StartsWith("cache/", StringComparison.OrdinalIgnoreCase);
}
