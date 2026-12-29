using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// How loud one table is, for the settings tab of its page: the machine's own sound and the playfield's sounds, each as
/// for every table until the player moves it. A change is saved by itself a moment after the last move.
/// </summary>
public sealed partial class TableSoundViewModel : ObservableObject
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);
    private readonly AppServices _services;
    private readonly LocalTable _table;
    private (int Machine, int Playfield) _usual = (100, 100);
    private bool _showing;
    private int _moves;

    public TableSoundViewModel(AppServices services, LocalTable table)
    {
        _services = services;
        _table = table;
        ResetMachineCommand = new RelayCommand(() => Set(() => (Machine, IsMachineOwn) = (_usual.Machine, false)));
        ResetPlayfieldCommand = new RelayCommand(() => Set(() => (Playfield, IsPlayfieldOwn) = (_usual.Playfield, false)));
    }

    /// <summary>The sound set of the table's machine, or null when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoundSet), nameof(UsesSoundSet), nameof(MachineTitle), nameof(MachineAbout))]
    public partial SoundSet? SoundSet { get; private set; }

    public bool HasSoundSet => SoundSet is not null;
    public bool UsesSoundSet => SoundSet is { IsOn: true };
    public string MachineTitle => UsesSoundSet ? "The sound set's volume" : "The machine's sound";
    public string MachineAbout => UsesSoundSet ? "The music, speech and effects of the sound set. At 100% they play as the set has them, and 200% is twice as loud."
        : "The machine's own sounds, speech and music. At 100% they play as the emulator makes them, and 200% is twice as loud.";

    /// <summary>Turns the sound set on or off. Each of the two sounds has a volume of its own.</summary>
    [RelayCommand]
    private async Task SwitchSoundSetAsync()
    {
        try
        {
            SoundSet = await Task.Run(() => _services.SwitchSoundSet(_table));
            await LoadAsync();
            (IsError, Status) = (false, UsesSoundSet ? "The sound set is on. It plays from the next time you start the table." : "The sound set is off, and the machine's own sound is back.");
            await _services.RefreshLibrary();
        }
        catch (InvalidOperationException error)
        {
            (IsError, Status) = (true, error.Message);
            OnPropertyChanged(nameof(UsesSoundSet));
        }
    }

    public string TablePath => _table.TablePath;

    /// <summary>True for a table whose machine an emulator plays the sound of: only that can be made louder or softer by itself.</summary>
    public bool HasMachine => TableSound.SourceOf(_table.Emulator) is not null;

    /// <summary>How far the machine's sound goes for this table: twice, or as far as the emulator's own levels go when that is further.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MachineNote), nameof(HasMachineNote))]
    public partial int MostMachine { get; set; } = 200;

    public int MostPlayfield => TableSound.MostPlayfield;

    /// <summary>Said of a machine that the emulator starts far below what it could be, which is why its slider goes further.</summary>
    public string? MachineNote => MostMachine > 200
        ? $"The emulator starts this machine much softer than most, so it can go up to {MostMachine}% here without distorting."
        : null;

    public bool HasMachineNote => MachineNote is not null;
    public IRelayCommand ResetMachineCommand { get; }
    public IRelayCommand ResetPlayfieldCommand { get; }

    /// <summary>The machine's own sound in percent: 100 is as the emulator plays it, 200 twice as loud.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MachineText))]
    public partial double Machine { get; set; } = 100;

    /// <summary>The playfield's sounds in percent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayfieldText))]
    public partial double Playfield { get; set; } = 100;

    public string MachineText => $"{Machine:0}%";
    public string PlayfieldText => $"{Playfield:0}%";

    /// <summary>True when this table has a volume of its own for the machine, and does not go by the one for all tables.</summary>
    [ObservableProperty]
    public partial bool IsMachineOwn { get; set; }

    [ObservableProperty]
    public partial bool IsPlayfieldOwn { get; set; }

    public string MachineUsualText => $"Same as all tables ({_usual.Machine}%)";
    public string PlayfieldUsualText => $"Same as all tables ({_usual.Playfield}%)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>True once the table's volumes have been read.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    /// <summary>Reads what the table has now. Moves that are not saved yet are not overwritten.</summary>
    public async Task LoadAsync()
    {
        var moves = _moves;
        var file = _services.FindControlsFile();
        // A table that was never played has no levels of the emulator's yet: they are found out first, which takes a moment.
        await Task.Run(() => _services.LevelsOfAsync(_table));
        var (own, usual, most) = await Task.Run(() => (TableSound.Read(_table), TableSound.Usual(file, _table), TableSound.MostMachine(_table)));
        if (moves != _moves)
        {
            return;
        }

        SoundSet = await Task.Run(() => VpxStudio.Core.Library.SoundSet.Find(_table));
        _usual = usual;
        _showing = true;
        MostMachine = most;
        _showing = false;
        OnPropertyChanged(nameof(MachineUsualText));
        OnPropertyChanged(nameof(PlayfieldUsualText));
        _showing = true;
        (Machine, IsMachineOwn) = (own.Machine ?? usual.Machine, own.Machine is not null);
        (Playfield, IsPlayfieldOwn) = (own.Playfield ?? usual.Playfield, own.Playfield is not null);
        _showing = false;
        IsLoaded = true;
    }

    partial void OnMachineChanged(double value)
    {
        if (!_showing)
        {
            IsMachineOwn = true;
            _ = SaveSoonAsync();
        }
    }

    partial void OnPlayfieldChanged(double value)
    {
        if (!_showing)
        {
            IsPlayfieldOwn = true;
            _ = SaveSoonAsync();
        }
    }

    /// <summary>Makes a change that the sliders' own handlers are not to answer, and saves it.</summary>
    private void Set(Action change)
    {
        _showing = true;
        change();
        _showing = false;
        _ = SaveSoonAsync();
    }

    /// <summary>Saves once the player has stopped moving a slider: every step of a drag would otherwise write the file.</summary>
    private async Task SaveSoonAsync()
    {
        var move = ++_moves;
        await Task.Delay(Settle);
        if (move != _moves)
        {
            return;
        }

        var sound = new TableSound(IsMachineOwn ? (int)Math.Round(Machine) : null, IsPlayfieldOwn ? (int)Math.Round(Playfield) : null);
        try
        {
            // Visual Pinball writes the table's settings file when a table closes, and would put back what it had.
            var saved = await Task.Run(() =>
            {
                if (_services.IsVisualPinballRunning())
                {
                    return false;
                }

                TableSound.Save(_table, sound);
                return true;
            });
            (IsError, Status) = saved
                ? (false, "Saved. It counts from the next time you start the table.")
                : (true, "Visual Pinball is running. Close it first, then move the slider again.");
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            (IsError, Status) = (true, error is InvalidOperationException ? error.Message : $"The volume could not be saved: {error.Message}");
        }
    }
}
