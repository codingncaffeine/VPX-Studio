namespace VpxStudio.Core.Downloads;

/// <summary>
/// For a site that only lets a real browser in: the user downloads the file with their browser, and the app
/// picks it up from the Downloads folder.
/// </summary>
public static class BrowserHandoff
{
    private static readonly HashSet<string> Wanted = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z", ".vpx", ".directb2s" };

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

        return Path.Combine(home, "Downloads");
    }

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
                        if (before.Contains(file) || !Wanted.Contains(Path.GetExtension(file))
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
