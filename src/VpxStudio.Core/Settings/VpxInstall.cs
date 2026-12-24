namespace VpxStudio.Core.Settings;

/// <summary>Reads what Visual Pinball itself has been told, so the user does not have to say it twice.</summary>
public static class VpxInstall
{
    /// <summary>Where Visual Pinball keeps its settings on this system.</summary>
    public static string DefaultSettingsRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VPinballX");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Application Support", "VPinballX")
            : Path.Combine(home, ".local", "share", "VPinballX");
    }

    /// <summary>
    /// The first Tables folder Visual Pinball's own frontend is set to scan, from the newest version's
    /// settings. Null when Visual Pinball has not been set up or the folder is gone.
    /// </summary>
    public static string? DetectTablesFolder(string? settingsRoot = null)
    {
        settingsRoot ??= DefaultSettingsRoot();
        try
        {
            if (!Directory.Exists(settingsRoot))
            {
                return null;
            }

            // Settings sit in a folder per version ("10.9", "10.10"); older versions kept them at the top.
            var folders = Directory.GetDirectories(settingsRoot)
                .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder), out var version) ? version : new Version(0, 0))
                .Append(settingsRoot);
            foreach (var folder in folders)
            {
                var ini = Path.Combine(folder, "VPinballX.ini");
                if (File.Exists(ini) && FromIni(File.ReadLines(ini)) is { } found)
                {
                    return found;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static string? FromIni(IEnumerable<string> lines)
    {
        var inFrontend = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inFrontend = line.Equals("[Frontend]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inFrontend || line.StartsWith(';'))
            {
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals > 0 && line[..equals].Trim().Equals("TableFolders", StringComparison.OrdinalIgnoreCase))
            {
                return line[(equals + 1)..]
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault(Directory.Exists);
            }
        }

        return null;
    }
}
