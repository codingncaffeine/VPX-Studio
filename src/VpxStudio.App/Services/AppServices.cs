using VpxStudio.Core.Catalog;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.App.Services;

public enum SettingsTab
{
    Logins,
    Folders,
}

/// <summary>What the windows work with. Built once before the first window; tests build their own with stand-ins.</summary>
public sealed class AppServices
{
    private TableMatcher? _matcher;

    public AppServices(
        Func<CancellationToken, Task<GameCatalog>> loadCatalog,
        Thumbnails thumbnails,
        SettingsStore settings,
        SiteAccounts accounts,
        string workFolder)
    {
        LoadCatalog = loadCatalog;
        Thumbnails = thumbnails;
        Settings = settings;
        Accounts = accounts;
        Downloads = new DownloadService(accounts, settings, () => Volatile.Read(ref _matcher), workFolder);
    }

    public Func<CancellationToken, Task<GameCatalog>> LoadCatalog { get; }
    public Thumbnails Thumbnails { get; }
    public SettingsStore Settings { get; }
    public SiteAccounts Accounts { get; }
    public DownloadService Downloads { get; }

    /// <summary>Matches tables on disk to the loaded list; set once the list is in.</summary>
    public TableMatcher? Matcher
    {
        get => Volatile.Read(ref _matcher);
        set => Volatile.Write(ref _matcher, value);
    }

    /// <summary>Opens a web page in the user's browser. The main window sets it.</summary>
    public Func<Uri, Task> OpenLink { get; set; } = _ => Task.CompletedTask;

    /// <summary>Shows a folder in the file manager. The main window sets it.</summary>
    public Func<string, Task> ShowFolder { get; set; } = _ => Task.CompletedTask;

    /// <summary>Opens the settings on a tab. The main window sets it.</summary>
    public Func<SettingsTab, Task> OpenSettings { get; set; } = _ => Task.CompletedTask;
}
