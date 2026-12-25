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
    private CancellationTokenSource? _running;

    public MachineSetup(AppServices services)
    {
        _services = services;
        StartCommand = new AsyncRelayCommand(StartAsync);
        CancelCommand = new RelayCommand(() => _running?.Cancel());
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
        if (!IsRunning)
        {
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            IsNeeded = await Task.Run(() => FirstSetup.IsNeeded(program, table));
        }
    }

    private async Task StartAsync()
    {
        if (_table is not { } table)
        {
            return;
        }

        Status = null;
        IsError = false;
        if (!_services.TryBeginPlaying())
        {
            Refuse("A table is running. Close it first.");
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
            var work = Task.Run(() => FirstSetup.RunAsync(program, table, _services.WorkFolder, now, _services.RunMachine, running.Token), CancellationToken.None);
            var started = DateTime.UtcNow;
            while (await Task.WhenAny(work, Task.Delay(200)) != work)
            {
                Progress = Math.Min(0.98, (DateTime.UtcNow - started) / FirstSetup.Duration);
            }

            await work;
            IsNeeded = false;
            Status = "This table is set up. Coins buy credits now.";
            await Done();
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. Nothing was changed.";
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
