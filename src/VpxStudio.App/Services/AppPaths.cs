namespace VpxStudio.App.Services;

/// <summary>Where the app keeps what it downloads. Everything here can be deleted and is fetched again.</summary>
public sealed record AppPaths(string Cache)
{
    /// <summary>Set to a folder to keep every file the app writes under it, for a test run or a second profile.</summary>
    public const string HomeVariable = "VPXSTUDIO_HOME";

    public string Previews => Path.Combine(Cache, "previews");

    public static AppPaths ForCurrentUser()
    {
        if (Environment.GetEnvironmentVariable(HomeVariable) is { Length: > 0 } home)
        {
            return new AppPaths(Path.Combine(home, "cache"));
        }

        var cacheRoot = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg && OperatingSystem.IsLinux()
            ? xdg
            : OperatingSystem.IsLinux()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache")
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(cacheRoot, "vpx-studio"));
    }
}
