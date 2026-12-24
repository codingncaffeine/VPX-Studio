namespace VpxStudio.App.Services;

/// <summary>Where the app keeps its settings and what it downloads. The cache can be deleted and is fetched again.</summary>
public sealed record AppPaths(string Config, string Cache)
{
    /// <summary>Set to a folder to keep every file the app writes under it, for a test run or a second profile.</summary>
    public const string HomeVariable = "VPXSTUDIO_HOME";

    public string SettingsFile => Path.Combine(Config, "settings.json");
    public string PendingFile => Path.Combine(Config, "pending-downloads.json");
    public string Previews => Path.Combine(Cache, "previews");
    public string Work => Path.Combine(Cache, "downloads");
    public string Logs => Path.Combine(Cache, "logs");

    /// <summary>True when the profile is one set aside with <see cref="HomeVariable"/>: it keeps away from the system's password store too.</summary>
    public bool Isolated { get; init; }

    public static AppPaths ForCurrentUser()
    {
        if (Environment.GetEnvironmentVariable(HomeVariable) is { Length: > 0 } home)
        {
            return new AppPaths(Path.Combine(home, "config"), Path.Combine(home, "cache")) { Isolated = true };
        }

        if (!OperatingSystem.IsLinux())
        {
            return new AppPaths(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VPX Studio"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPX Studio", "cache"));
        }

        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new AppPaths(
            Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(user, ".config"), "vpx-studio"),
            Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache ? cache : Path.Combine(user, ".cache"), "vpx-studio"));
    }
}
