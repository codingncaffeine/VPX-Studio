using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Vpx;

public abstract record VpxInstallStage
{
    public sealed record Downloading(long Received, long Total) : VpxInstallStage;

    public sealed record Unpacking : VpxInstallStage;

    public sealed record Replacing : VpxInstallStage;
}

public sealed class VpxInstallException(string message) : Exception(message);

/// <summary>
/// Downloads a Visual Pinball build and puts it in a folder: a new install into an empty folder, or an update
/// over the install that is there. An update replaces the program's own files and folders and nothing else;
/// what it replaces is kept in a folder beside them until the next update.
/// </summary>
public static class VpxInstaller
{
    public const string PreviousFolder = ".vpx-studio-previous";
    private const string StagingFolder = ".vpx-studio-new";

    /// <summary>Folders that hold the user's own things. A release never replaces them.</summary>
    private static readonly HashSet<string> UsersOwn = new(StringComparer.OrdinalIgnoreCase) { "Tables", "roms", "nvram", "user", "music" };

    /// <summary>Why a folder cannot take a new install, or null when it can: it must be empty, new, or already a Visual Pinball folder.</summary>
    public static string? WhyNotHere(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            {
                return "Give the folder's full path.";
            }

            if (File.Exists(folder))
            {
                return "That is a file, not a folder.";
            }

            if (!Directory.Exists(folder) || VpxInstall.ProgramIn(folder) is not null
                || !Directory.EnumerateFileSystemEntries(folder).Any(entry => Path.GetFileName(entry) is not (StagingFolder or PreviousFolder)))
            {
                return null;
            }

            return "That folder has other things in it. Choose an empty folder, or the folder of the Visual Pinball you already have.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "That folder cannot be read.";
        }
    }

    /// <summary>Installs the release into the folder and returns the path of its program.</summary>
    public static async Task<string> InstallAsync(
        HttpClient http,
        VpxRelease release,
        string folder,
        string workFolder,
        IProgress<VpxInstallStage>? progress = null,
        CancellationToken cancel = default)
    {
        if (WhyNotHere(folder) is { } reason)
        {
            throw new VpxInstallException(reason);
        }

        if (IsRunningFrom(folder))
        {
            throw new VpxInstallException("Visual Pinball is running. Close it, then try again.");
        }

        Directory.CreateDirectory(workFolder);
        var archive = Path.Combine(workFolder, release.FileName);
        var staging = Path.Combine(folder, StagingFolder);
        try
        {
            await DownloadAsync(http, release, archive, progress, cancel).ConfigureAwait(false);

            progress?.Report(new VpxInstallStage.Unpacking());
            Directory.CreateDirectory(folder);
            DeleteFolder(staging);
            Directory.CreateDirectory(staging);
            await Task.Run(() => Unpack(archive, staging), cancel).ConfigureAwait(false);

            // Some archives wrap everything in one folder.
            var content = staging;
            if (VpxInstall.ProgramIn(content) is null && Directory.GetFileSystemEntries(content) is [var only] && Directory.Exists(only))
            {
                content = only;
            }

            if (VpxInstall.ProgramIn(content) is not { } program)
            {
                throw new VpxInstallException("The download has no Visual Pinball program for this computer in it.");
            }

            progress?.Report(new VpxInstallStage.Replacing());
            await Task.Run(() => Replace(content, folder), cancel).ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(folder, "Tables"));
            return Path.Combine(folder, Path.GetFileName(program));
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
            || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new VpxInstallException($"Visual Pinball could not be installed: {error.Message}");
        }
        finally
        {
            File.Delete(archive);
            File.Delete(archive + ".part");
            DeleteFolder(staging);
        }
    }

    private static async Task DownloadAsync(HttpClient http, VpxRelease release, string archive, IProgress<VpxInstallStage>? progress, CancellationToken cancel)
    {
        using var response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? release.Size;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
        await using (var target = File.Create(archive + ".part"))
        {
            var buffer = new byte[256 * 1024];
            long received = 0;
            long reported = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                received += read;
                if (received - reported >= 1024 * 1024)
                {
                    reported = received;
                    progress?.Report(new VpxInstallStage.Downloading(received, total));
                }
            }

            progress?.Report(new VpxInstallStage.Downloading(received, total));
        }

        // The release page publishes each file's checksum: a download that does not match is not used.
        if (release.Sha256 is { } expected && !Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new VpxInstallException("The download does not match the checksum Visual Pinball published for it, so it was not installed. Try again.");
        }

        File.Move(archive + ".part", archive, overwrite: true);
    }

    private static void Unpack(string archive, string staging)
    {
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archive, staging, overwriteFiles: true);
            return;
        }

        using var file = File.OpenRead(archive);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(gzip, staging, overwriteFiles: true);
    }

    /// <summary>
    /// Moves each of the release's files and folders into place, setting aside what was there. If anything
    /// fails partway, everything already moved is put back, so the install is never left half old and half new.
    /// </summary>
    private static void Replace(string content, string folder)
    {
        var previous = Path.Combine(folder, PreviousFolder);
        DeleteFolder(previous);
        var done = new List<(string Current, string? Backup)>();
        try
        {
            foreach (var entry in Directory.GetFileSystemEntries(content))
            {
                var name = Path.GetFileName(entry);
                var current = Path.Combine(folder, name);
                var exists = File.Exists(current) || Directory.Exists(current) || new FileInfo(current).LinkTarget is not null;
                if (exists && UsersOwn.Contains(name))
                {
                    continue;
                }

                string? backup = null;
                if (exists)
                {
                    Directory.CreateDirectory(previous);
                    backup = Path.Combine(previous, name);
                    Move(current, backup);
                }

                done.Add((current, backup));
                Move(entry, current);
            }
        }
        catch
        {
            foreach (var (current, backup) in Enumerable.Reverse(done))
            {
                try
                {
                    if (Directory.Exists(current) && new DirectoryInfo(current).LinkTarget is null)
                    {
                        Directory.Delete(current, recursive: true);
                    }
                    else
                    {
                        File.Delete(current);
                    }

                    if (backup is not null)
                    {
                        Move(backup, current);
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // What cannot be put back stays in the folder of the previous version.
                }
            }

            throw;
        }
    }

    private static void Move(string from, string to)
    {
        // A link is moved as a link, whatever it points to.
        if (Directory.Exists(from) && new DirectoryInfo(from).LinkTarget is null)
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>True when a program from the folder is running now. Only looked up where the system makes that easy to read.</summary>
    private static bool IsRunningFrom(string folder)
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists(folder))
        {
            return false;
        }

        var root = Path.GetFullPath(folder).TrimEnd('/') + "/";
        foreach (var process in Directory.EnumerateDirectories("/proc"))
        {
            if (!char.IsAsciiDigit(Path.GetFileName(process)[0]))
            {
                continue;
            }

            try
            {
                if (new FileInfo(Path.Combine(process, "exe")).LinkTarget is { } exe
                    && exe.StartsWith(root, StringComparison.Ordinal) && Path.GetFileName(exe).StartsWith("VPinballX", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Another user's process, or one that ended while we looked.
            }
        }

        return false;
    }
}
