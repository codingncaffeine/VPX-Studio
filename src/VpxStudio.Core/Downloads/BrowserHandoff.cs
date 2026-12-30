namespace VpxStudio.Core.Downloads;

/// <summary>
/// For a site that only lets a real browser in: the user downloads the file with their browser, and the app
/// picks it up from the Downloads folder.
/// </summary>
public static class BrowserHandoff
{
    // A maker's game code can come as a bare .bin, and colors as a file of their own; they only count for a file that is being waited for.
    private static readonly HashSet<string> Wanted = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z", ".vpx", ".directb2s", ".bin", ".cromc", ".crz" };

    private static bool IsWanted(string file) => Wanted.Contains(Path.GetExtension(file)) || Vpx.Vpmu.IsMakerUpdateName(file);

    /// <summary>What browsers call a file while it is still coming in.</summary>
    private static readonly string[] Unfinished = [".part", ".crdownload", ".download", ".tmp", ".partial"];

    /// <summary>The user's Downloads folder, as their desktop has it set.</summary>
    public static string DownloadsFolder(string? home = null, string? configFolder = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsLinux())
        {
            configFolder ??= Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(home, ".config");
            try
            {
                var file = Path.Combine(configFolder, "user-dirs.dirs");
                if (File.Exists(file))
                {
                    foreach (var line in File.ReadLines(file))
                    {
                        // XDG_DOWNLOAD_DIR="$HOME/Downloads"
                        if (line.TrimStart().StartsWith("XDG_DOWNLOAD_DIR=", StringComparison.Ordinal))
                        {
                            var value = line[(line.IndexOf('=') + 1)..].Trim().Trim('"').Replace("$HOME", home, StringComparison.Ordinal);
                            if (Path.IsPathFullyQualified(value))
                            {
                                return value;
                            }
                        }
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Windows lets the Downloads folder be moved to another drive; it is asked where the folder is now.
        if (OperatingSystem.IsWindows() && WindowsDownloads() is { Length: > 0 } known)
        {
            return known;
        }

        return Path.Combine(home, "Downloads");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsDownloads()
    {
        try
        {
            var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            return SHGetKnownFolderPath(ref downloads, 0, IntPtr.Zero, out var path) == 0 ? path : null;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string path);

    /// <summary>The files in the folder now, so that only ones that arrive later are noticed.</summary>
    public static IReadOnlySet<string> Snapshot(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    /// <summary>The names of the files in the folder now.</summary>
    public static List<string> Names(string folder) => Snapshot(folder).Select(path => Path.GetFileName(path)!).ToList();

    /// <summary>
    /// The tables and archives in the folder that have arrived since a wait began and have finished arriving:
    /// not among the names seen at the start, with a size that has stopped changing between two looks, and with
    /// the browser's unfinished copy gone. The sizes from the last look are kept in <paramref name="sizes"/>.
    /// </summary>
    public static List<string> Arrived(string folder, IReadOnlyCollection<string> seenNames, IDictionary<string, long> sizes)
    {
        var arrived = new List<string>();
        try
        {
            if (!Directory.Exists(folder))
            {
                return arrived;
            }

            var seen = seenNames as IReadOnlySet<string> ?? seenNames.ToHashSet(StringComparer.Ordinal);
            var files = Directory.EnumerateFiles(folder).ToList();
            foreach (var file in files.Order(StringComparer.Ordinal))
            {
                if (seen.Contains(Path.GetFileName(file)) || !IsWanted(file)
                    || files.Any(other => Unfinished.Any(suffix => other.Equals(file + suffix, StringComparison.OrdinalIgnoreCase))))
                {
                    continue;
                }

                var size = new FileInfo(file).Length;
                if (size > 0 && sizes.TryGetValue(file, out var last) && last == size)
                {
                    arrived.Add(file);
                }

                sizes[file] = size;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A file that vanished or is locked while we looked is looked at again next time.
        }

        return arrived;
    }

    /// <summary>
    /// How well a file's name fits what is waited for, to choose between several that arrived: a ROM's own name
    /// is a sure sign, and a table or backglass usually carries the game's name.
    /// </summary>
    public static double Fit(string file, Install.InstallKind kind, string gameName, string? romName)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        if (kind == Install.InstallKind.Rom)
        {
            return romName is not null && stem.Equals(romName, StringComparison.OrdinalIgnoreCase) ? 2
                : Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? 0.1
                : 0;
        }

        var title = Library.NameNormalizer.Words(Library.TableNameParser.Parse(stem).Title);
        var game = Library.NameNormalizer.Words(gameName);
        return Library.TableMatcher.Similarity(string.Join(' ', title), title, string.Join(' ', game), game)
            + (kind == Install.InstallKind.Backglass && Path.GetExtension(file).Equals(".directb2s", StringComparison.OrdinalIgnoreCase) ? 0.5 : 0);
    }

    /// <summary>
    /// Waits for a table or archive that was not in the folder before and has finished arriving: its size has
    /// stopped changing and the browser's unfinished copy is gone. Null when none arrives in time.
    /// </summary>
    public static async Task<string?> WaitForNewFileAsync(string folder, IReadOnlySet<string> before, TimeSpan patience, TimeSpan interval, CancellationToken cancel = default)
    {
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        var until = DateTime.UtcNow + patience;
        while (DateTime.UtcNow < until)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(folder))
                {
                    var files = Directory.EnumerateFiles(folder).ToList();
                    foreach (var file in files.Order(StringComparer.Ordinal))
                    {
                        if (before.Contains(file) || !IsWanted(file)
                            || files.Any(other => Unfinished.Any(suffix => other.Equals(file + suffix, StringComparison.OrdinalIgnoreCase))))
                        {
                            continue;
                        }

                        var size = new FileInfo(file).Length;
                        if (size > 0 && sizes.TryGetValue(file, out var last) && last == size)
                        {
                            return file;
                        }

                        sizes[file] = size;
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A file that vanished or is locked while we looked is looked at again next time.
            }

            await Task.Delay(interval, cancel).ConfigureAwait(false);
        }

        return null;
    }
}
