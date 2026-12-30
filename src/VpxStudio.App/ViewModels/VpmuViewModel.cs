using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Vpx;

namespace VpxStudio.App.ViewModels;

/// <summary>The VPMU emulator in the settings: whether it is installed, whether a newer version is out, and the buttons to install, update and remove it.</summary>
public sealed partial class VpmuViewModel : ObservableObject
{
    private readonly AppServices _services;
    private VpmuRelease? _latest;

    public VpmuViewModel(AppServices services)
    {
        _services = services;
        CheckCommand = new AsyncRelayCommand(CheckAsync);
        InstallCommand = new AsyncRelayCommand(() => ChangeAsync(async progress => $"VPMU {await _services.InstallNewestVpmuAsync(progress)} is installed."));
        RemoveCommand = new AsyncRelayCommand(() => ChangeAsync(async _ =>
        {
            await _services.RemoveVpmuAsync();
            return "VPMU is removed. Your game files are still in their folders.";
        }));
    }

    public IAsyncRelayCommand CheckCommand { get; }
    public IAsyncRelayCommand InstallCommand { get; }
    public IAsyncRelayCommand RemoveCommand { get; }

    [ObservableProperty]
    public partial string InstalledText { get; set; } = "";

    [ObservableProperty]
    public partial string InstallText { get; set; } = "Install VPMU";

    /// <summary>True when the button would do something: VPMU isn't here, or a newer version is out.</summary>
    [ObservableProperty]
    public partial bool CanInstall { get; set; }

    [ObservableProperty]
    public partial bool CanRemove { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    public async Task CheckAsync()
    {
        IsError = false;
        Status = null;
        await LookAsync();
        if (Status is null && _latest is not null && CanRemove && !CanInstall)
        {
            Status = "VPMU is up to date.";
        }
    }

    private async Task LookAsync()
    {
        var (installed, reason) = await Task.Run(() => (_services.InstalledVpmu(), _services.WhyNoVpmu()));
        InstalledText = installed is null ? "VPMU is not installed." : $"Installed: VPMU {installed}.";
        CanRemove = installed is not null;
        if (reason is not null)
        {
            CanInstall = false;
            Status = reason;
            return;
        }

        try
        {
            _latest = await Task.Run(() => _services.LatestVpmu(CancellationToken.None));
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            _latest = null;
            IsError = true;
            Status = "The newest version of VPMU could not be looked up. Check your internet connection.";
        }

        CanInstall = _latest is not null && (installed is null || _latest.Version > installed);
        InstallText = installed is null ? "Install VPMU" : $"Update to {_latest?.Version}";
    }

    private async Task ChangeAsync(Func<IProgress<VpxInstallStage>, Task<string>> work)
    {
        IsError = false;
        if (!_services.TryBeginWork("changing VPMU"))
        {
            IsError = true;
            Status = _services.WhyBusy("Visual Pinball is running. Close it, then try again.");
            return;
        }

        IsBusy = true;
        Status = "Working…";
        try
        {
            var progress = new Progress<VpxInstallStage>(stage => Status = IsBusy ? Describe(stage) : Status);
            var done = await Task.Run(() => work(progress));
            IsBusy = false;
            await LookAsync();
            if (!IsError)
            {
                Status = done;
            }

            await _services.RefreshLibrary();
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

    /// <summary>What to say while a version is downloaded and installed.</summary>
    public static string Describe(VpxInstallStage stage) => stage switch
    {
        VpxInstallStage.Downloading { Total: > 0 } part => $"Downloading VPMU: {part.Received / 1048576} of {part.Total / 1048576} MB",
        VpxInstallStage.Downloading part => $"Downloading VPMU: {part.Received / 1048576} MB",
        _ => "Installing VPMU…",
    };
}
