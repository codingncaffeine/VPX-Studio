using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Vpx;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// Which Visual Pinball is installed, which is the newest, and the download that closes the gap. One of these
/// is shared by the main window's notice, the settings and the first-run window, so they always agree.
/// </summary>
public sealed partial class VpxUpdateViewModel : ObservableObject
{
    private readonly AppServices _services;

    public VpxUpdateViewModel(AppServices services)
    {
        _services = services;
        InstallFolder = Path.Combine(
            Environment.GetFolderPath(OperatingSystem.IsWindows() ? Environment.SpecialFolder.MyDocuments : Environment.SpecialFolder.UserProfile),
            "Visual Pinball");
        CheckCommand = new AsyncRelayCommand(CheckAsync);
        InstallCommand = new AsyncRelayCommand(InstallAsync);
        BrowseFolderCommand = new AsyncRelayCommand(async () =>
        {
            if (await PickFolder() is { Length: > 0 } picked)
            {
                InstallFolder = picked;
            }
        });
    }

    public IAsyncRelayCommand CheckCommand { get; }
    public IAsyncRelayCommand InstallCommand { get; }
    public IAsyncRelayCommand BrowseFolderCommand { get; }

    /// <summary>Asks the user for a folder. The window that shows this sets it.</summary>
    public Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);

    /// <summary>Raised on the window's thread after an install or update, with the program's path.</summary>
    public event Action<string>? Installed;

    public VpxVersion? InstalledVersion { get; private set; }
    public VpxRelease? Latest { get; private set; }

    /// <summary>True when a Visual Pinball program is set and is there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsFolder))]
    public partial bool HasProgram { get; set; }

    /// <summary>True when the newest build is newer than the installed one.</summary>
    [ObservableProperty]
    public partial bool UpdateAvailable { get; set; }

    [ObservableProperty]
    public partial string InstalledText { get; set; } = "";

    [ObservableProperty]
    public partial string LatestText { get; set; } = "";

    /// <summary>True when the button would do something: an update is out, or nothing is installed and a build can be had.</summary>
    [ObservableProperty]
    public partial bool CanInstall { get; set; }

    [ObservableProperty]
    public partial string InstallText { get; set; } = "Download Visual Pinball";

    /// <summary>Where a new install goes. An update goes where the program already is.</summary>
    [ObservableProperty]
    public partial string InstallFolder { get; set; }

    public bool NeedsFolder => !HasProgram;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>Reads the installed version from the program file and asks the release page for the newest build.</summary>
    public async Task CheckAsync()
    {
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        var (hasProgram, installed) = await Task.Run(() =>
        {
            var there = program is not null && VpxInstall.IsProgram(program);
            return (there, there ? VpxVersion.FromProgram(program!) : null);
        });
        HasProgram = hasProgram;
        InstalledVersion = installed;
        InstalledText = !hasProgram ? "Visual Pinball is not set up." : installed is null ? "Installed: a version VPX Studio does not recognize." : $"Installed: {installed.Display}.";

        try
        {
            Latest = await Task.Run(() => _services.LatestRelease(CancellationToken.None));
            LatestText = Latest is null
                ? "Visual Pinball publishes no build that VPX Studio can install on this kind of computer."
                : $"Newest: {Latest.Name} (build {Latest.Version.Revision}).";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            Latest = null;
            LatestText = "The newest version could not be looked up. Check your internet connection.";
        }

        UpdateAvailable = hasProgram && installed is not null && Latest is not null && Latest.Version.CompareTo(installed) > 0;
        CanInstall = Latest is not null && (!hasProgram || UpdateAvailable);
        InstallText = hasProgram ? "Update now" : "Download Visual Pinball";
        if (hasProgram && installed is not null && Latest is not null && !UpdateAvailable && !IsError)
        {
            Status = "Visual Pinball is up to date.";
        }
    }

    private async Task InstallAsync()
    {
        if (Latest is not { } release)
        {
            return;
        }

        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        var folder = HasProgram && program is not null ? Path.GetDirectoryName(Path.GetFullPath(program))! : InstallFolder.Trim();
        IsError = false;
        if (!_services.TryBeginWork("installing Visual Pinball"))
        {
            IsError = true;
            Status = _services.WhyBusy("Visual Pinball is running. Close it, then try again.");
            return;
        }

        IsBusy = true;
        IsIndeterminate = true;
        Status = "Starting the download…";
        var progress = new Progress<VpxInstallStage>(Show);
        try
        {
            var updating = HasProgram;
            var installed = await Task.Run(() => _services.InstallVpx(release, folder, progress));
            await Task.Run(() => _services.Settings.Update(settings =>
            {
                settings.VisualPinballPath = installed;
                if (string.IsNullOrWhiteSpace(settings.TablesFolder) || !Directory.Exists(settings.TablesFolder))
                {
                    settings.TablesFolder = Path.Combine(Path.GetDirectoryName(installed)!, "Tables");
                }
            }));
            IsBusy = false;
            await CheckAsync();
            Status = updating
                ? $"Updated to {release.Version.Display}. The version before is kept in the {VpxInstaller.PreviousFolder} folder beside it."
                : $"Visual Pinball {release.Version.Display} is installed.";
            Installed?.Invoke(installed);
        }
        catch (VpxInstallException error)
        {
            IsError = true;
            Status = error.Message;
        }
        finally
        {
            IsBusy = false;
            _services.EndPlaying();
        }
    }

    private void Show(VpxInstallStage stage)
    {
        if (!IsBusy)
        {
            return;
        }

        switch (stage)
        {
            case VpxInstallStage.Downloading downloading:
                IsIndeterminate = downloading.Total <= 0;
                Progress = downloading.Total > 0 ? (double)downloading.Received / downloading.Total : 0;
                Status = downloading.Total > 0
                    ? $"Downloading: {downloading.Received / 1048576} of {downloading.Total / 1048576} MB"
                    : $"Downloading: {downloading.Received / 1048576} MB";
                break;
            case VpxInstallStage.Unpacking:
                IsIndeterminate = true;
                Status = "Unpacking…";
                break;
            case VpxInstallStage.Replacing:
                IsIndeterminate = true;
                Status = "Putting the new version in place…";
                break;
        }
    }
}

/// <summary>The first-run window: use the Visual Pinball that is already here, or download it.</summary>
public sealed partial class SetupViewModel : ObservableObject
{
    private readonly AppServices _services;

    public SetupViewModel(AppServices services)
    {
        _services = services;
        Vpx = services.Vpx;
        ChooseExistingCommand = new AsyncRelayCommand(ChooseExistingAsync);
        NotNowCommand = new AsyncRelayCommand(async () =>
        {
            await Task.Run(() => _services.Settings.Update(settings => settings.SetupDismissed = true));
            Close?.Invoke();
        });
        Vpx.Installed += OnInstalled;
    }

    public VpxUpdateViewModel Vpx { get; }
    public IAsyncRelayCommand ChooseExistingCommand { get; }
    public IAsyncRelayCommand NotNowCommand { get; }

    /// <summary>Asks the user for the folder of their Visual Pinball. The window sets it.</summary>
    public Func<Task<string?>> PickExisting { get; set; } = () => Task.FromResult<string?>(null);

    /// <summary>Stops following installs. The window calls it when it closes.</summary>
    public void Detach() => Vpx.Installed -= OnInstalled;

    private void OnInstalled(string program) => Close?.Invoke();

    /// <summary>Closes the window. The window sets it.</summary>
    public Action? Close { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExistingNote))]
    public partial string? ExistingNote { get; set; }

    public bool HasExistingNote => !string.IsNullOrEmpty(ExistingNote);

    private async Task ChooseExistingAsync()
    {
        if (await PickExisting() is not { Length: > 0 } folder)
        {
            return;
        }

        var program = await Task.Run(() =>
        {
            if (VpxInstall.ProgramIn(folder) is not { } found)
            {
                return null;
            }

            _services.Settings.Update(settings =>
            {
                settings.VisualPinballPath = found;
                var tables = Path.Combine(folder, "Tables");
                if (Directory.Exists(tables))
                {
                    settings.TablesFolder = tables;
                }
            });
            return found;
        });

        if (program is null)
        {
            ExistingNote = "No Visual Pinball program was found in that folder. Choose the folder that holds the VPinballX program.";
            return;
        }

        await Vpx.CheckAsync();
        await _services.RefreshLibrary();
        Close?.Invoke();
    }
}
