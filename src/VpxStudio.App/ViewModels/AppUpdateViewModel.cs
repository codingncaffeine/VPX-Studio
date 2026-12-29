using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Updates;

namespace VpxStudio.App.ViewModels;

/// <summary>Whether there is a newer VPX Studio, and the way to get it. The main window's notice and the settings share one.</summary>
public sealed partial class AppUpdateViewModel : ObservableObject
{
    private readonly AppServices _services;
    private AppInstall? _install;

    public AppUpdateViewModel(AppServices services)
    {
        _services = services;
        ChecksForUpdates = !services.Settings.Read(settings => settings.SkipUpdateCheck);
    }

    /// <summary>The newer version, or null while none is known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(CanInstall), nameof(ActionText))]
    public partial AppRelease? Update { get; private set; }

    public bool HasUpdate => Update is not null;

    /// <summary>True when this copy can put the new version in its place by itself.</summary>
    public bool CanInstall => Update?.File is not null && _install is { CanUpdate: true };

    public string ActionText => CanInstall ? "Update and restart" : "See what's new";
    public string InstalledText => $"You have VPX Studio {new AppRelease(AppReleases.Whole(_services.AppVersion), AppReleases.GitHub, null).Name}.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActCommand), nameof(CheckCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>From 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>What there is to say about it, also in the main window.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    [ObservableProperty]
    public partial bool ChecksForUpdates { get; set; }

    partial void OnChecksForUpdatesChanged(bool value) => _ = Task.Run(() =>
    {
        if (_services.Settings.Read(settings => settings.SkipUpdateCheck) == value)
        {
            _services.Settings.Update(settings => settings.SkipUpdateCheck = !value);
        }
    });

    /// <summary>Looks when the app starts, unless the player doesn't want that. It says nothing when it doesn't work out.</summary>
    public async Task StartAsync()
    {
        _install = await Task.Run(_services.FindInstall);
        _ = Task.Run(() => AppUpdater.CleanUpAsync(_install));
        if (ChecksForUpdates && _install.Kind != InstallKind.Development)
        {
            await LookAsync(says: false);
        }
    }

    [RelayCommand(CanExecute = nameof(IsFree))]
    private Task CheckAsync() => LookAsync(says: true);

    private async Task LookAsync(bool says)
    {
        IsBusy = true;
        try
        {
            _install ??= await Task.Run(_services.FindInstall);
            var latest = await Task.Run(() => _services.LatestApp(_install.Kind));
            var isNewer = latest is not null && latest.Version > AppReleases.Whole(_services.AppVersion);
            Update = isNewer ? latest : null;
            IsError = false;
            Status = Update is { } update ? $"VPX Studio {update.Name} is out." + _install.Kind switch
                {
                    InstallKind.Packaged => " Update it with your package manager.",
                    InstallKind.Development => " This is a development build, so it doesn't update itself.",
                    InstallKind.ReadOnly => " VPX Studio can't write to its own folder, so you'll have to download it yourself.",
                    _ => "",
                }
                : says ? "VPX Studio is up to date." : null;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            if (says)
            {
                (IsError, Status) = (true, "The newest version could not be looked up. Check your internet connection.");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool IsFree() => !IsBusy;

    /// <summary>Updates this copy, or shows the release's page when it can't.</summary>
    [RelayCommand(CanExecute = nameof(IsFree))]
    private async Task ActAsync()
    {
        if (Update is not { } update)
        {
            return;
        }

        if (!CanInstall || _install is not { } install)
        {
            await _services.OpenLink(update.Page);
            return;
        }

        // Closing the app would leave a game that is being played without anyone to keep its score.
        if (!_services.TryBeginPlaying())
        {
            (IsError, Status) = (true, "Visual Pinball is running. Close it, then update VPX Studio.");
            return;
        }

        (IsBusy, IsError, Progress) = (true, false, 0);
        Status = $"Downloading VPX Studio {update.Name}…";
        var progress = new Progress<double>(part =>
        {
            if (IsBusy)
            {
                Progress = part;
                Status = part < 1 ? string.Create(CultureInfo.CurrentCulture, $"Downloading VPX Studio {update.Name}… {part:P0}")
                    : install.Kind == InstallKind.Debian ? "Installing the update. Your system asks for your password." : "Installing the update…";
            }
        });
        try
        {
            var next = await Task.Run(() => _services.InstallApp(update, install, progress));

            // Parts of the old version may be gone from under it, so nothing else is done here.
            _services.Restart(next);
        }
        catch (AppUpdateException error)
        {
            (IsError, Status) = (true, error.Message);
        }
        finally
        {
            IsBusy = false;
            _services.EndPlaying();
        }
    }

    [RelayCommand]
    private Task OpenPageAsync() => Update is { } update ? _services.OpenLink(update.Page) : Task.CompletedTask;
}
