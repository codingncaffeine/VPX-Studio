using System.Text.Json;
using VpxStudio.Core.Recording;

namespace VpxStudio.Core.Settings;

/// <summary>A corner of a screen. The numbers are in the settings file, and the first is the one used until the user picks another.</summary>
public enum ScreenCorner
{
    TopRight = 0,
    TopLeft = 1,
    BottomRight = 2,
    BottomLeft = 3,
}

/// <summary>What the user has set. Passwords are never in here; see <see cref="ISecretStore"/>.</summary>
public sealed class AppSettings
{
    /// <summary>The Tables folder downloads are installed into.</summary>
    public string? TablesFolder { get; set; }

    /// <summary>The Visual Pinball program that tables are played with.</summary>
    public string? VisualPinballPath { get; set; }

    /// <summary>Set when the user has said they do not want to be asked about setting Visual Pinball up.</summary>
    public bool SetupDismissed { get; set; }

    /// <summary>The folder the user's browser saves to, when it is not the system's Downloads folder. Null to use that one.</summary>
    public string? DownloadsFolder { get; set; }

    /// <summary>When set, a file the browser fetched stays in the Downloads folder after it is installed. It is removed otherwise.</summary>
    public bool KeepDownloads { get; set; }

    /// <summary>When set, no pictures and videos are downloaded for the tables.</summary>
    public bool SkipPictures { get; set; }

    /// <summary>When set, an unlocked achievement is shown without its sound.</summary>
    public bool MuteUnlocks { get; set; }

    /// <summary>How loud that sound is, from 0 to 100.</summary>
    public int UnlockVolume { get; set; } = 80;

    /// <summary>True when the user does not want to be told that a score is about to be beaten.</summary>
    public bool HideChase { get; set; }

    /// <summary>The corner of the table's screen that achievements appear in.</summary>
    public ScreenCorner UnlockCorner { get; set; }

    /// <summary>Whether achievements are shown while a table is played, which takes a plugin in Visual Pinball. Null until the user has said.</summary>
    public bool? ShowLive { get; set; }

    /// <summary>The key that starts and stops a recording, by the number it has on every USB keyboard. Null while the player has chosen none, and then nothing is recorded.</summary>
    public int? RecordingKey { get; set; }

    /// <summary>The folder recordings are saved to. Null for a folder of the app's own among the user's videos.</summary>
    public string? RecordingFolder { get; set; }

    /// <summary>The most lines the picture of a recording may have.</summary>
    public int RecordingLines { get; set; } = 1440;

    public RecordingQuality RecordingQuality { get; set; }

    /// <summary>Set while there is an online account on this computer. Its key is in the password store.</summary>
    public bool OnlineSignedIn { get; set; }

    /// <summary>The player's initials, to show them without asking the server.</summary>
    public string? OnlineInitials { get; set; }

    /// <summary>The number of the player's picture, for the same reason.</summary>
    public int? OnlineAvatar { get; set; }

    /// <summary>True when the player doesn't want the app to look for a newer version of itself.</summary>
    public bool SkipUpdateCheck { get; set; }

    /// <summary>True once the player has agreed to send scores and achievements to the server.</summary>
    public bool SendScores { get; set; }

    /// <summary>How the grid was narrowed and ordered when the app was last used.</summary>
    public int GridShow { get; set; }
    public int GridSort { get; set; }
    public string? GridMaker { get; set; }
    public string? GridAuthor { get; set; }
    public string? GridYears { get; set; }

    /// <summary>The member name for each site, by the site's key.</summary>
    public Dictionary<string, string> Usernames { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Keeps the settings in a small file. Reads and writes touch the disk: call them from a worker.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _path;
    private readonly Lock _gate = new();

    private SettingsStore(string path, AppSettings current)
    {
        _path = path;
        Current = current;
    }

    public AppSettings Current { get; }

    /// <summary>Loads the file. A missing or unreadable file gives the defaults: settings are never a reason not to start.</summary>
    public static SettingsStore Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) is { } loaded)
            {
                loaded.Usernames = new Dictionary<string, string>(loaded.Usernames ?? [], StringComparer.Ordinal);
                return new SettingsStore(path, loaded);
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        return new SettingsStore(path, new AppSettings());
    }

    /// <summary>Changes the settings and writes them out, one change at a time.</summary>
    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            change(Current);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var part = _path + ".part";
            File.WriteAllText(part, JsonSerializer.Serialize(Current, Options));
            File.Move(part, _path, overwrite: true);
        }
    }

    public T Read<T>(Func<AppSettings, T> read)
    {
        lock (_gate)
        {
            return read(Current);
        }
    }
}
