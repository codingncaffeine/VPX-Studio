using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Play;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.App.ViewModels;

/// <summary>The login for one site: the name, a password to try, and what the site said.</summary>
public sealed partial class LoginViewModel : ObservableObject
{
    private readonly ILogin _login;

    public LoginViewModel(ILogin login)
    {
        _login = login;
        Username = login.Username ?? "";
        IsSaved = Username.Length > 0;
        Status = IsSaved ? (login.IsSignedIn ? "Signed in." : "Login saved.") : "Not set up.";
        SignInCommand = new AsyncRelayCommand(SignInAsync);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
    }

    public string SiteName => _login.Name;
    public string Address => _login.Address;
    public string? Note => _login.Note;
    public bool HasNote => Note is not null;
    public IAsyncRelayCommand SignInCommand { get; }
    public IAsyncRelayCommand RemoveCommand { get; }

    [ObservableProperty]
    public partial string Username { get; set; }

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; }

    [ObservableProperty]
    public partial bool IsError { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>True when a login for the site is kept, so the password box can say it need not be typed again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordHint))]
    public partial bool IsSaved { get; set; }

    public string PasswordHint => IsSaved ? "Saved. Type a new one to change it." : "Password";

    private async Task SignInAsync()
    {
        IsBusy = true;
        IsError = false;
        Status = $"Signing in to {_login.Name}…";
        var (username, password) = (Username, Password);
        try
        {
            // When nothing new was typed, the login that is already kept is checked.
            var result = await Task.Run(() => password.Length == 0 && IsSaved ? _login.CheckAsync() : _login.SaveAndSignInAsync(username, password));

            IsError = !result.Ok;
            if (result.Ok)
            {
                Password = "";
                IsSaved = true;
                Status = string.Join(" ", new[] { "Signed in. Your login is saved.", result.Message }.Where(part => part is not null));
            }
            else
            {
                Status = result.Message ?? $"{_login.Name} did not accept that login.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RemoveAsync()
    {
        IsBusy = true;
        try
        {
            await Task.Run(() => _login.RemoveAsync());
            Username = "";
            Password = "";
            IsSaved = false;
            IsError = false;
            Status = "Login removed.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>The settings window: the logins for the member sites and the folder downloads are installed into.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private int _folderCheck;
    private int _programCheck;
    private int _downloadsCheck;

    public SettingsViewModel(AppServices services, SettingsTab tab = SettingsTab.Logins)
    {
        _services = services;
        SelectedTab = (int)tab;
        Logins = KnownSites.WithLogins.Select(site => new SiteLogin(site, services.Accounts)).Cast<ILogin>()
            .Concat(services.ScreenScraper.IsAvailable ? [services.ScreenScraper] : [])
            .Select(login => new LoginViewModel(login)).ToList();
        SecretsNote = services.Accounts.Secrets.Remembers
            ? $"Your passwords are kept in {services.Accounts.Secrets.Description}, not in a file."
            : "No system password store was found, so passwords are only remembered until VPX Studio closes. On Linux, install libsecret (secret-tool) and run a keyring to have them kept.";
        TablesFolder = services.Settings.Read(settings => settings.TablesFolder) ?? "";
        BrowseCommand = new AsyncRelayCommand(async () =>
        {
            if (await PickFolder() is { Length: > 0 } picked)
            {
                TablesFolder = picked;
            }
        });
        ProgramPath = services.Settings.Read(settings => settings.VisualPinballPath) ?? "";
        BrowseProgramCommand = new AsyncRelayCommand(async () =>
        {
            if (await PickProgram() is { Length: > 0 } picked)
            {
                ProgramPath = picked;
            }
        });
        _ = CheckFolderAsync(TablesFolder, save: false);
        _ = CheckProgramAsync(ProgramPath, save: false);
        DownloadsFolder = services.Settings.Read(settings => settings.DownloadsFolder) ?? "";
        RemoveDownloads = !services.Settings.Read(settings => settings.KeepDownloads);
        ShowLive = services.Settings.Read(settings => settings.ShowLive) == true;
        ShowChase = !services.Settings.Read(settings => settings.HideChase);
        UnlockCorner = (int)services.Settings.Read(settings => settings.UnlockCorner);
        UnlockVolume = services.Settings.Read(settings => settings.UnlockVolume);
        TryUnlockSoundCommand = new AsyncRelayCommand(() =>
        {
            var volume = (int)UnlockVolume;
            return Task.Run(() => _services.PlayUnlockSound(_services.Settings.Read(settings => settings.VisualPinballPath), volume));
        });
        PlayUnlockSounds = !services.Settings.Read(settings => settings.MuteUnlocks);
        GetPictures = !services.Settings.Read(settings => settings.SkipPictures);
        BrowseDownloadsCommand = new AsyncRelayCommand(async () =>
        {
            if (await PickFolder() is { Length: > 0 } picked)
            {
                DownloadsFolder = picked;
            }
        });
        _ = CheckDownloadsAsync(DownloadsFolder, save: false);
        Recording = new RecordingSettingsViewModel(services);
        Vpx = services.Vpx;
        Vpmu = new VpmuViewModel(services);
        _ = Vpmu.CheckAsync();
        Vpx.Installed += OnVpxInstalled;
        _ = Vpx.CheckAsync();
    }

    public IReadOnlyList<LoginViewModel> Logins { get; }
    public string SecretsNote { get; }
    public IAsyncRelayCommand BrowseCommand { get; }

    public IAsyncRelayCommand BrowseProgramCommand { get; }
    public IAsyncRelayCommand BrowseDownloadsCommand { get; }

    /// <summary>When set, a download is taken out of the folder once what it held is installed.</summary>
    [ObservableProperty]
    public partial bool RemoveDownloads { get; set; }

    partial void OnRemoveDownloadsChanged(bool value) =>
        _ = Task.Run(() => _services.Settings.Update(settings => settings.KeepDownloads = !value));

    /// <summary>When set, achievements are shown while a table is played.</summary>
    [ObservableProperty]
    public partial bool ShowLive { get; set; }

    // The plugin is put into Visual Pinball when the next table is started, and taken out right away.
    partial void OnShowLiveChanged(bool value) => _ = Task.Run(() =>
    {
        if ((_services.Settings.Read(settings => settings.ShowLive) == true) == value)
        {
            return;
        }

        _services.Settings.Update(settings => settings.ShowLive = value);
        if (!value && _services.Settings.Read(settings => settings.VisualPinballPath) is { } program)
        {
            try
            {
                LivePlugin.Remove(program);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It does nothing on its own.
            }
        }
    });

    /// <summary>When set, the user is told during a game that a score is about to be beaten.</summary>
    [ObservableProperty]
    public partial bool ShowChase { get; set; }

    partial void OnShowChaseChanged(bool value) => _ = Task.Run(() =>
    {
        if (_services.Settings.Read(settings => settings.HideChase) == value)
        {
            _services.Settings.Update(settings => settings.HideChase = !value);
        }
    });

    /// <summary>The corners achievements can appear in, in the order of their numbers.</summary>
    public IReadOnlyList<string> CornerChoices { get; } = ["Top right", "Top left", "Bottom right", "Bottom left"];

    [ObservableProperty]
    public partial int UnlockCorner { get; set; }

    partial void OnUnlockCornerChanged(int value) => _ = Task.Run(() =>
    {
        // The box says -1 while it is being filled.
        if (Enum.IsDefined((ScreenCorner)value) && _services.Settings.Read(settings => settings.UnlockCorner) != (ScreenCorner)value)
        {
            _services.Settings.Update(settings => settings.UnlockCorner = (ScreenCorner)value);
        }
    });

    /// <summary>How loud that sound is, from 0 to 100.</summary>
    [ObservableProperty]
    public partial double UnlockVolume { get; set; }

    partial void OnUnlockVolumeChanged(double value) => _ = Task.Run(() =>
    {
        // The slider can move on before this has been written, so what counts is where it is now.
        if (_services.Settings.Read(settings => settings.UnlockVolume) != (int)UnlockVolume)
        {
            _services.Settings.Update(settings => settings.UnlockVolume = (int)UnlockVolume);
        }
    });

    /// <summary>Plays the sound once, as loud as it is set.</summary>
    public IAsyncRelayCommand TryUnlockSoundCommand { get; }

    /// <summary>When set, an unlocked achievement comes with a sound.</summary>
    [ObservableProperty]
    public partial bool PlayUnlockSounds { get; set; }

    partial void OnPlayUnlockSoundsChanged(bool value) => _ = Task.Run(() =>
    {
        if (_services.Settings.Read(settings => settings.MuteUnlocks) == value)
        {
            _services.Settings.Update(settings => settings.MuteUnlocks = !value);
        }
    });

    /// <summary>When set, the pictures and videos the tables don't have are downloaded without asking.</summary>
    [ObservableProperty]
    public partial bool GetPictures { get; set; }

    partial void OnGetPicturesChanged(bool value) => _ = SetPicturesAsync(value);

    private async Task SetPicturesAsync(bool get)
    {
        if (_services.Settings.Read(settings => settings.SkipPictures) == get)
        {
            await Task.Run(() => _services.Settings.Update(settings => settings.SkipPictures = !get));
            _services.Pictures.Look();
        }
    }

    /// <summary>The folder watched for files the browser fetches. Empty means the system's own Downloads folder.</summary>
    [ObservableProperty]
    public partial string DownloadsFolder { get; set; }

    [ObservableProperty]
    public partial string DownloadsNote { get; set; } = "";

    [ObservableProperty]
    public partial bool DownloadsMissing { get; set; }

    partial void OnDownloadsFolderChanged(string value) => _ = CheckDownloadsAsync(value, save: true);

    private async Task CheckDownloadsAsync(string folder, bool save)
    {
        var check = ++_downloadsCheck;
        folder = folder.Trim();
        var (exists, detected) = await Task.Run(() =>
        {
            if (save)
            {
                _services.Settings.Update(settings => settings.DownloadsFolder = folder.Length > 0 ? folder : null);
            }

            return (folder.Length > 0 && Directory.Exists(folder), _services.DetectDownloadsFolder());
        });

        if (check != _downloadsCheck)
        {
            return;
        }

        DownloadsMissing = folder.Length > 0 && !exists;
        DownloadsNote = folder.Length == 0
            ? $"Left empty, VPX Studio watches your system's Downloads folder: {detected}"
            : exists
                ? "VPX Studio watches this folder when a site hands a download to your browser."
                : "This folder does not exist.";
    }

    /// <summary>The installed and newest Visual Pinball, with the update button.</summary>
    public VpxUpdateViewModel Vpx { get; }
    public AppUpdateViewModel Update => _services.Update;

    public VpmuViewModel Vpmu { get; }
    public RecordingSettingsViewModel Recording { get; }

    /// <summary>Stops following installs. The window calls it when it closes.</summary>
    public void Detach() => Vpx.Installed -= OnVpxInstalled;

    private void OnVpxInstalled(string program)
    {
        ProgramPath = program;
        TablesFolder = _services.Settings.Read(settings => settings.TablesFolder) ?? TablesFolder;
    }

    /// <summary>Asks the user for the Visual Pinball program. The window sets it.</summary>
    public Func<Task<string?>> PickProgram { get; set; } = () => Task.FromResult<string?>(null);

    [ObservableProperty]
    public partial string ProgramPath { get; set; }

    [ObservableProperty]
    public partial string ProgramNote { get; set; } = "";

    [ObservableProperty]
    public partial bool ProgramIsMissing { get; set; }

    /// <summary>Asks the user for a folder. The window sets it.</summary>
    public Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);

    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    [ObservableProperty]
    public partial string TablesFolder { get; set; }

    [ObservableProperty]
    public partial string FolderNote { get; set; } = "";

    [ObservableProperty]
    public partial bool FolderIsMissing { get; set; }

    partial void OnTablesFolderChanged(string value) => _ = CheckFolderAsync(value, save: true);

    partial void OnProgramPathChanged(string value) => _ = CheckProgramAsync(value, save: true);

    /// <summary>Looks at the program and keeps the setting, both on a worker. A new install's Tables folder is filled in when none is set.</summary>
    private async Task CheckProgramAsync(string program, bool save)
    {
        var check = ++_programCheck;
        program = program.Trim();
        var (isProgram, tables) = await Task.Run(() =>
        {
            if (save)
            {
                _services.Settings.Update(settings => settings.VisualPinballPath = program.Length > 0 ? program : null);
            }

            var ok = program.Length > 0 && VpxInstall.IsProgram(program);
            var beside = ok ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "Tables") : null;
            return (ok, beside is not null && Directory.Exists(beside) ? beside : null);
        });

        if (check != _programCheck)
        {
            return;
        }

        if (save)
        {
            _ = Vpx.CheckAsync();
        }

        ProgramIsMissing = program.Length > 0 && !isProgram;
        ProgramNote = program.Length == 0
            ? "Choose the VPinballX program in your Visual Pinball folder to play tables from here."
            : isProgram
                ? "Tables are played with this program."
                : "This is not a program that can be run.";
        if (save && tables is not null && TablesFolder.Trim().Length == 0)
        {
            TablesFolder = tables;
        }
    }

    /// <summary>Looks at the folder and keeps the setting, both on a worker.</summary>
    private async Task CheckFolderAsync(string folder, bool save)
    {
        var check = ++_folderCheck;
        folder = folder.Trim();
        var exists = await Task.Run(() =>
        {
            if (save)
            {
                _services.Settings.Update(settings => settings.TablesFolder = folder.Length > 0 ? folder : null);
            }

            return folder.Length > 0 && Directory.Exists(folder);
        });

        if (check != _folderCheck)
        {
            return;
        }

        FolderIsMissing = !exists;
        FolderNote = folder.Length == 0
            ? "Choose the Tables folder of your Visual Pinball install."
            : exists
                ? "Downloads are installed here, each table in a folder of its own."
                : "This folder does not exist.";
    }
}
