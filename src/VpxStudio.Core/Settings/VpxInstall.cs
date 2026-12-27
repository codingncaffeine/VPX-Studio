namespace VpxStudio.Core.Settings;

/// <summary>Where Visual Pinball draws a table's backglass while the table is played.</summary>
public enum BackglassDisplay
{
    Off,
    OwnWindow,
    InPlayfield,
}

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

    /// <summary>
    /// The Visual Pinball program that belongs to a Tables folder: the usual install keeps the Tables folder
    /// beside the program. Null when none is found there.
    /// </summary>
    public static string? DetectProgram(string? tablesFolder)
    {
        if (string.IsNullOrWhiteSpace(tablesFolder))
        {
            return null;
        }

        try
        {
            var install = Path.GetDirectoryName(Path.GetFullPath(tablesFolder).TrimEnd(Path.DirectorySeparatorChar));
            return install is null ? null : ProgramIn(install);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The Visual Pinball program in a folder, or null when there is none.</summary>
    public static string? ProgramIn(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }

            return Directory.GetFiles(folder, "VPinballX*")
                .Where(IsProgram)
                .OrderByDescending(path => Path.GetFileName(path).Contains("BGFX", StringComparison.OrdinalIgnoreCase))
                .ThenBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>True when the file is one the system can run: an .exe on Windows, a file marked executable elsewhere.</summary>
    public static bool IsProgram(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
        }

        return Path.GetExtension(path).Length == 0
            && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    /// <summary>The settings file of the newest Visual Pinball that has one, or null when none has been started yet.</summary>
    public static string? SettingsFile(string? settingsRoot = null)
    {
        settingsRoot ??= DefaultSettingsRoot();
        try
        {
            return !Directory.Exists(settingsRoot) ? null : Directory.GetDirectories(settingsRoot)
                .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder), out var version) ? version : new Version(0, 0))
                .Append(settingsRoot)
                .Select(folder => Path.Combine(folder, "VPinballX.ini"))
                .FirstOrDefault(File.Exists);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// One of Visual Pinball's own settings, from the newest version's settings file. Null when Visual Pinball
    /// has no settings yet or leaves the setting at its default (an empty value).
    /// </summary>
    public static string? ReadSetting(string section, string key, string? settingsRoot = null)
    {
        return SettingsFile(settingsRoot) is { } ini ? ReadSettingIn(ini, section, key) : null;
    }

    /// <summary>One of the settings in a settings file of Visual Pinball. Null when it isn't there or is empty.</summary>
    public static string? ReadSettingIn(string ini, string section, string key)
    {
        try
        {
            var inSection = false;
            foreach (var raw in File.ReadLines(ini))
            {
                var line = raw.Trim();
                if (line.StartsWith('['))
                {
                    inSection = line.Equals($"[{section}]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                var equals = line.IndexOf('=');
                if (inSection && !line.StartsWith(';') && equals > 0 && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return line[(equals + 1)..].Trim() is { Length: > 0 } value ? value : null;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>How Visual Pinball is set to show a table's backglass while it is played. It is off until the user turns it on.</summary>
    public static BackglassDisplay BackglassDisplay(string? settingsRoot = null) =>
        ReadSetting("Backglass", "BackglassOutput", settingsRoot) switch
        {
            "1" => Settings.BackglassDisplay.OwnWindow,
            "2" => Settings.BackglassDisplay.InPlayfield,
            _ => Settings.BackglassDisplay.Off,
        };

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
