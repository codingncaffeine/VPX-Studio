using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// The offer to set up a machine that takes no coins until someone has done so: shown on the table's row and in
/// its preferences, and only while it is needed.
/// </summary>
public sealed partial class MachineSetup : ObservableObject
{
    private readonly AppServices _services;
    private const string Stopped = "Stopped. Nothing was changed.";
    private CancellationTokenSource? _running;
    private SetupUnderway? _underway;

    public MachineSetup(AppServices services)
    {
        _services = services;
        StartCommand = new AsyncRelayCommand(StartAsync);
        CancelCommand = new RelayCommand(() =>
        {
            _running?.Cancel();
            _underway?.Stop();
        });
    }

    private LocalTable? _table;

    public IAsyncRelayCommand StartCommand { get; }
    public IRelayCommand CancelCommand { get; }

    /// <summary>What happens after a machine has been set up. The window that shows this sets it.</summary>
    public Func<Task> Done { get; set; } = () => Task.CompletedTask;

    /// <summary>True when the machine has never been set up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(IsShown))]
    public partial bool IsNeeded { get; set; }

    /// <summary>The setup the machine needs, which says what to tell the player about it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeededText), nameof(Explains))]
    public partial SetupKind Kind { get; set; }

    /// <summary>What is wrong with the table as it is.</summary>
    public string NeededText => Kind == SetupKind.OwnSetup
        ? "A new machine of this kind opens its own first-time setup and won't start a game until that has been saved."
        : "This table won't take coins until it has been set up.";

    /// <summary>What the button does, for whoever rests the pointer on it.</summary>
    public string Explains => Kind == SetupKind.OwnSetup
        ? "Starts the machine without a window, saves its first-time setup as it comes, and closes it again. You only have to do this once. It takes about a minute."
        : "Loads the maker's settings into the machine's memory, which you only have to do once. It takes about 40 seconds.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(IsShown))]
    public partial bool IsRunning { get; set; }

    public bool IsOffered => IsNeeded && !IsRunning;

    /// <summary>True while there is anything to show: the offer, the work, or how it went.</summary>
    public bool IsShown => IsNeeded || IsRunning || HasStatus;

    /// <summary>How far along it is, from 0 to 1. The machine runs in its own time, so this goes by the clock.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(IsShown))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>Looks whether a table's machine still has to be set up.</summary>
    public async Task CheckAsync(LocalTable table)
    {
        _table = table;
        FollowUnderway();
        if (!IsRunning)
        {
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            var kind = await Task.Run(() => FirstSetup.KindOf(program, table, _services.FindVpmuLibrary()));
            if (kind != SetupKind.None)
            {
                Kind = kind;
            }

            IsNeeded = kind != SetupKind.None;
        }
    }

    /// <summary>Shows a setup of this table that VPX Studio began by itself. False when there is none.</summary>
    public bool FollowUnderway()
    {
        if (IsRunning || _services.Setup is not { } setup || setup.TablePath != _table?.TablePath)
        {
            return false;
        }

        _ = FollowAsync(setup);
        return true;
    }

    private async Task FollowAsync(SetupUnderway setup)
    {
        (Status, IsError, Kind, Progress, IsRunning) = (null, false, setup.Kind, 0, true);
        _underway = setup;
        await ShowProgressAsync(setup.Ended, setup.Started, setup.Kind);
        var (done, error) = await setup.Ended;
        _underway = null;
        IsRunning = false;
        IsNeeded = !done;

        // Whoever began it says that it is done.
        if (error is not null)
        {
            Refuse(error);
        }
        else if (!done)
        {
            Status = Stopped;
        }
    }

    private async Task ShowProgressAsync(Task work, DateTime started, SetupKind kind)
    {
        while (await Task.WhenAny(work, Task.Delay(200)) != work)
        {
            Progress = Math.Min(0.98, (DateTime.UtcNow - started) / FirstSetup.DurationOf(kind));
        }
    }

    private async Task StartAsync()
    {
        if (_table is not { } table || FollowUnderway())
        {
            return;
        }

        Status = null;
        IsError = false;
        if (!_services.TryBeginWork($"setting up the machine of \"{table.Name}\""))
        {
            Refuse(_services.WhyBusy("A table is running. Close it first."));
            return;
        }

        using var running = new CancellationTokenSource();
        _running = running;
        try
        {
            if (await Task.Run(_services.IsVisualPinballRunning))
            {
                Refuse("Visual Pinball is running. Close it first.");
                return;
            }

            Progress = 0;
            IsRunning = true;
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            var now = _services.Now();
            var kind = Kind;
            var work = Task.Run(() => FirstSetup.RunAsync(program, table, _services.WorkFolder, now, _services.RunMachine, running.Token, _services.FindVpmuLibrary()), CancellationToken.None);
            await ShowProgressAsync(work, DateTime.UtcNow, kind);
            await work;
            IsNeeded = false;
            Status = kind == SetupKind.OwnSetup ? "This table is set up. The machine starts games now." : "This table is set up. Coins buy credits now.";
            await Done();
        }
        catch (OperationCanceledException)
        {
            Status = Stopped;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Refuse(error is InvalidOperationException ? error.Message : $"The table could not be set up: {error.Message}");
        }
        finally
        {
            IsRunning = false;
            _running = null;
            _services.EndPlaying();
        }
    }

    private void Refuse(string why)
    {
        IsError = true;
        Status = why;
    }
}
