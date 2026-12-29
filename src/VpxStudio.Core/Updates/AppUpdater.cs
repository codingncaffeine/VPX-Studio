using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using VpxStudio.Core.Vpx;

namespace VpxStudio.Core.Updates;

/// <summary>Why an update did not work out, in words for the player.</summary>
public sealed class AppUpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Puts a new version of VPX Studio in the place of the one that is running. Files in use can be moved aside on every system,
/// so nothing has to wait for the program to end, and what was moved is put back when anything goes wrong. The program has to
/// be started again right afterward.
/// </summary>
public static class AppUpdater
{
    internal const string WorkFolder = ".vpx-studio-update";

    /// <summary>Downloads and installs a release, and gives what starts the new version.</summary>
    /// <param name="work">A folder for the download of a package.</param>
    public static async Task<ProcessStartInfo> InstallAsync(HttpClient http, AppRelease release, AppInstall install, string work, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (release.File is not { } file || !install.CanUpdate)
        {
            throw new AppUpdateException("This copy of VPX Studio can't update itself.");
        }

        try
        {
            return install.Kind switch
            {
                InstallKind.AppImage => await ReplaceFileAsync().ConfigureAwait(false),
                InstallKind.Folder => await ReplaceFolderAsync().ConfigureAwait(false),
                _ => await InstallPackageAsync().ConfigureAwait(false),
            };
        }
        catch (VpxInstallException error)
        {
            throw new AppUpdateException(error.Message, error);
        }
        catch (Exception error) when (error is HttpRequestException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new AppUpdateException("The update could not be downloaded. Check your internet connection and try again.", error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            throw new AppUpdateException($"The update could not be installed, and nothing was changed: {error.Message}", error);
        }

        Task DownloadAsync(string to) => VerifiedDownload.SaveAsync(http, file.Source, to, file.Size, file.Sha256, "VPX Studio",
            (received, total) => progress?.Report(total > 0 ? Math.Min(1, (double)received / total) : 0), cancel);

        async Task<ProcessStartInfo> ReplaceFileAsync()
        {
            // Beside the old one, so that one step puts it in place. The name stays, because menus and shortcuts go by it.
            var next = Path.Combine(Path.GetDirectoryName(install.Place)!, WorkFolder + ".AppImage");
            try
            {
                await DownloadAsync(next).ConfigureAwait(false);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(next, File.GetUnixFileMode(install.Place) | UnixFileMode.UserExecute);
                }

                File.Move(next, install.Place, overwrite: true);
            }
            finally
            {
                File.Delete(next);
                File.Delete(next + ".part");
            }

            return Start(install.Place);
        }

        async Task<ProcessStartInfo> ReplaceFolderAsync()
        {
            var space = Path.Combine(install.Place, WorkFolder);
            Remove(space);
            Directory.CreateDirectory(space);
            var isDone = false;
            try
            {
                var archive = Path.Combine(space, file.Name);
                await DownloadAsync(archive).ConfigureAwait(false);
                var next = Path.Combine(space, "new");
                Directory.CreateDirectory(next);
                await Task.Run(() => Unpack(archive, next), cancel).ConfigureAwait(false);
                File.Delete(archive);
                if (!File.Exists(Path.Combine(next, ProgramName)) && Directory.GetFileSystemEntries(next) is [var only] && Directory.Exists(only))
                {
                    next = only;
                }

                if (!File.Exists(Path.Combine(next, ProgramName)) || !File.Exists(Path.Combine(next, "vpxstudio.dll")))
                {
                    throw new AppUpdateException("The download has no VPX Studio in it, so nothing was changed.");
                }

                Swap(next, install.Place, Path.Combine(space, "old"));
                isDone = true;
            }
            finally
            {
                // The old files can still be in use. The new version clears them away when it starts.
                if (!isDone)
                {
                    Remove(space);
                }
            }

            return Start(Path.Combine(install.Place, ProgramName));
        }

        async Task<ProcessStartInfo> InstallPackageAsync()
        {
            Directory.CreateDirectory(work);
            var package = Path.Combine(work, file.Name);
            try
            {
                await DownloadAsync(package).ConfigureAwait(false);
                var ask = new ProcessStartInfo("pkexec") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var word in new[] { "dpkg", "-i", package })
                {
                    ask.ArgumentList.Add(word);
                }

                using var run = Process.Start(ask)!;
                var (said, wrong) = (run.StandardOutput.ReadToEndAsync(cancel), run.StandardError.ReadToEndAsync(cancel));
                await run.WaitForExitAsync(cancel).ConfigureAwait(false);
                await said.ConfigureAwait(false);
                if (run.ExitCode != 0)
                {
                    throw new AppUpdateException(run.ExitCode is 126 or 127 ? "The update needs your permission, so nothing was changed."
                        : $"The package could not be installed: {(await wrong.ConfigureAwait(false)).Trim()}");
                }
            }
            finally
            {
                File.Delete(package);
                File.Delete(package + ".part");
            }

            return Start(Path.Combine(install.Place, ProgramName));
        }
    }

    private static string ProgramName => OperatingSystem.IsWindows() ? "vpxstudio.exe" : "vpxstudio";

    /// <summary>Clears away what the last update left. The version before may take a moment to end. Call it from a worker.</summary>
    public static async Task CleanUpAsync(AppInstall install)
    {
        if (install.Kind != InstallKind.Folder)
        {
            return;
        }

        for (var tries = 0; tries < 10 && Directory.Exists(Path.Combine(install.Place, WorkFolder)); tries++)
        {
            Remove(Path.Combine(install.Place, WorkFolder));
            await Task.Delay(1000).ConfigureAwait(false);
        }
    }

    /// <summary>Moves every new file into the folder and the one it replaces out of it. All of it, or nothing.</summary>
    internal static void Swap(string from, string into, string aside)
    {
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList())
            {
                var name = Path.GetRelativePath(from, file);
                var target = Path.Combine(into, name);
                if (File.Exists(target))
                {
                    Move(target, Path.Combine(aside, name));
                }

                Move(file, target);
            }
        }
        catch
        {
            foreach (var (was, now) in Enumerable.Reverse(moved))
            {
                File.Move(now, was);
            }

            throw;
        }

        void Move(string file, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(file, to);
            moved.Add((file, to));
        }
    }

    private static void Unpack(string archive, string into)
    {
        // Neither of the two writes anything outside of the folder it is given.
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archive, into);
            return;
        }

        using var file = File.OpenRead(archive);
        using var plain = new GZipStream(file, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(plain, into, overwriteFiles: false);
    }

    private static void Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Something in it is still in use. The next start tries again.
        }
    }

    private static ProcessStartInfo Start(string program)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program)! };

        // These are the old AppImage's own, which is gone soon.
        foreach (var name in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" })
        {
            start.Environment.Remove(name);
        }

        return start;
    }
}
