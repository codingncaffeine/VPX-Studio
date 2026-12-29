namespace VpxStudio.Core.Updates;

/// <summary>How this copy of VPX Studio came onto the computer, which decides how it can be updated.</summary>
public enum InstallKind
{
    /// <summary>Run from where it was built.</summary>
    Development,

    /// <summary>One file that can be replaced.</summary>
    AppImage,

    /// <summary>A folder that was unpacked somewhere the player can write to.</summary>
    Folder,

    /// <summary>The package for Debian and Ubuntu.</summary>
    Debian,

    /// <summary>Another package manager's, which has to do it itself.</summary>
    Packaged,

    /// <summary>Somewhere the player can't write to.</summary>
    ReadOnly,
}

/// <param name="Place">The AppImage's own file, or the folder the program is in.</param>
public sealed record AppInstall(InstallKind Kind, string Place)
{
    private const string Package = "vpx-studio";

    public bool CanUpdate => Kind is InstallKind.AppImage or InstallKind.Folder or InstallKind.Debian;

    /// <summary>Finds out about the copy that is running. It touches the disk: call it from a worker.</summary>
    public static AppInstall Current() => Find(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("APPIMAGE"), Environment.GetEnvironmentVariable("APPDIR"), "/var/lib/dpkg/info");

    internal static AppInstall Find(string folder, string? appImage, string? appDir, string debianLists)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        // A program that was started from another AppImage inherits these, so the folder has to be inside of ours.
        if (appImage is { Length: > 0 } && appDir is { Length: > 0 } && File.Exists(appImage)
            && folder.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir)) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            var file = Path.GetFullPath(appImage);
            return new AppInstall(CanWriteTo(Path.GetDirectoryName(file)!) ? InstallKind.AppImage : InstallKind.ReadOnly, file);
        }

        var plain = folder.Replace('\\', '/') + "/";
        if (plain.Contains("/bin/Debug/", StringComparison.OrdinalIgnoreCase) || plain.Contains("/bin/Release/", StringComparison.OrdinalIgnoreCase) || plain.EndsWith("/bin/vpxstudio-dev/", StringComparison.Ordinal))
        {
            return new AppInstall(InstallKind.Development, folder);
        }

        if (plain.StartsWith("/usr/", StringComparison.Ordinal) && !plain.StartsWith("/usr/local/", StringComparison.Ordinal))
        {
            // Only the copy that Debian's own tool put there may be replaced with it.
            return new AppInstall(IsDebians(plain + "vpxstudio", debianLists) ? InstallKind.Debian : InstallKind.Packaged, folder);
        }

        return new AppInstall(CanWriteTo(folder) ? InstallKind.Folder : InstallKind.ReadOnly, folder);
    }

    private static bool CanWriteTo(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".vpx-studio-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsDebians(string program, string lists)
    {
        try
        {
            return Directory.Exists(lists) && Directory.EnumerateFiles(lists, Package + "*.list")
                .Where(list => Path.GetFileNameWithoutExtension(list) is var name && (name == Package || name.StartsWith(Package + ":", StringComparison.Ordinal)))
                .Any(list => File.ReadLines(list).Contains(program, StringComparer.Ordinal));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
