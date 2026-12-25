using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Controls;

namespace VpxStudio.App.ViewModels;

/// <summary>One button that does something, with a way to take it off again.</summary>
public sealed record ButtonChip(string Text, string Controller, IRelayCommand RemoveCommand);

/// <summary>Something a button can do: which keys and buttons do it now.</summary>
public sealed partial class ControlRow : ObservableObject
{
    public ControlRow(ControlAction action, Action<ControlRow> pick)
    {
        Action = action;
        PickCommand = new RelayCommand(() => pick(this));
    }

    public ControlAction Action { get; }
    public string Name => Action.Name;
    public string Explanation => Action.Explanation;
    public IRelayCommand PickCommand { get; }
    public ObservableCollection<ButtonChip> Buttons { get; } = [];

    /// <summary>The keys that do this, which stay whatever is added.</summary>
    [ObservableProperty]
    public partial string Keys { get; set; } = "";

    /// <summary>The controller buttons in one line, for the picture and the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasButtons))]
    public partial string ButtonText { get; set; } = "";

    public bool HasButtons => ButtonText.Length > 0;

    /// <summary>What else the same button does, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShared))]
    public partial string? Shared { get; set; }

    public bool HasShared => Shared is not null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>True while a press is waited for.</summary>
    [ObservableProperty]
    public partial bool IsListening { get; set; }

    /// <summary>True while a button that does this is held, so the player sees that it works.</summary>
    [ObservableProperty]
    public partial bool IsHeld { get; set; }

    [ObservableProperty]
    public partial bool CanChange { get; set; } = true;
}

/// <summary>A row's place on the picture of the machine: its card, and the line to the part it is about.</summary>
public sealed record MachinePart(ControlRow Row, double Left, double Top, Point From, Point To)
{
    public const double Width = 200, Height = 50;

    public double SpotLeft => To.X - 6;
    public double SpotTop => To.Y - 6;

    public static MachinePart At(ControlRow row) => row.Action.Id switch
    {
        "LeftNudge" => OnLeft(row, 120, new Point(258, 170)),
        "LeftFlipper" => OnLeft(row, 235, new Point(256, 341)),
        "LeftMagna" => OnLeft(row, 310, new Point(260, 374)),
        "Start" => OnLeft(row, 385, new Point(322, 388)),
        "Credit1" => OnLeft(row, 460, new Point(405, 446)),
        "RightNudge" => OnRight(row, 120, new Point(622, 170)),
        "RightFlipper" => OnRight(row, 235, new Point(624, 341)),
        "RightMagna" => OnRight(row, 310, new Point(620, 374)),
        "LaunchBall" => OnRight(row, 385, new Point(560, 388)),
        _ => OnRight(row, 460, new Point(440, 582)),
    };

    private static MachinePart OnLeft(ControlRow row, double top, Point to) => new(row, 0, top, new Point(Width, top + (Height / 2)), to);

    private static MachinePart OnRight(ControlRow row, double top, Point to) => new(row, 880 - Width, top, new Point(880 - Width, top + (Height / 2)), to);
}

/// <summary>A controller: plugged in, or only known from the settings.</summary>
public sealed partial class ControllerItem : ObservableObject
{
    private readonly ControlsViewModel _owner;

    public ControllerItem(string id, string name, Controller? connected, ControlsViewModel owner)
    {
        _owner = owner;
        Id = id;
        Name = name;
        Connected = connected;
        UsualCommand = new RelayCommand(() => owner.AddUsual(this));
        ClearCommand = new RelayCommand(() => owner.Clear(this));
    }

    public string Id { get; }
    public string Name { get; }
    public Controller? Connected { get; }
    public bool IsConnected => Connected is not null;
    public bool HasUsual => Connected is not null && ControlSettings.HasUsualLayout(Connected);
    public string Status => IsConnected ? "Connected" : "Not plugged in";
    public IRelayCommand UsualCommand { get; }
    public IRelayCommand ClearCommand { get; }

    [ObservableProperty]
    public partial bool IsUsed { get; set; }

    /// <summary>The last thing pressed on it.</summary>
    [ObservableProperty]
    public partial string Pressed { get; set; } = "";

    public bool StickPlunges
    {
        get => _owner.Settings?.PlungerAxis(Id) is not null;
        set => _owner.SetPlunger(this, value);
    }

    public bool StickNudges
    {
        get => _owner.Settings?.NudgeAxes(Id) is not null;
        set => _owner.SetNudge(this, value);
    }

    public void Refresh(bool used)
    {
        IsUsed = used;
        OnPropertyChanged(nameof(StickPlunges));
        OnPropertyChanged(nameof(StickNudges));
    }
}

public sealed record ControlList(string Title, string? Note, IReadOnlyList<ControlRow> Rows)
{
    public bool HasNote => Note is not null;
}

/// <summary>The controls window: a picture of a machine where each part is given a button of a controller.</summary>
public sealed partial class ControlsViewModel : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private readonly Dictionary<(string, int), float> _state = [];
    private readonly List<ControlRow> _rows;
    private IReadOnlyList<Controller> _connected = [];
    private IControllerSource? _source;
    private PressCapture? _capture;

    public ControlsViewModel(AppServices services)
    {
        _services = services;
        _rows = ControlAction.All.Select(action => new ControlRow(action, Pick)).ToList();
        Parts = _rows.Where(row => row.Action.Group == ControlGroup.Machine).Select(MachinePart.At).ToList();
        Lists =
        [
            new ControlList("More while playing", null, Of(ControlGroup.Playing)),
            new ControlList("Coin door", "For the machine's own menu, and tables with several coin slots.", Of(ControlGroup.CoinDoor)),
            new ControlList("Visual Pinball", null, Of(ControlGroup.VisualPinball)),
        ];
        ListenCommand = new RelayCommand(() => Listen(Selected));
        StopListeningCommand = new RelayCommand(StopListening);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => HasChanges);
        UndoCommand = new RelayCommand(() =>
        {
            Settings?.Undo();
            Status = null;
            ShowAll();
        });
        KeepEditingCommand = new RelayCommand(() => IsAskingToDiscard = false);
        DiscardCommand = new RelayCommand(() =>
        {
            Settings?.Undo();
            HasChanges = false;
            CloseRequested?.Invoke();
        });
    }

    internal ControlSettings? Settings { get; private set; }

    public IReadOnlyList<MachinePart> Parts { get; }
    public IReadOnlyList<ControlList> Lists { get; }
    public ObservableCollection<ControllerItem> Controllers { get; } = [];
    public IRelayCommand ListenCommand { get; }
    public IRelayCommand StopListeningCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IRelayCommand UndoCommand { get; }
    public IRelayCommand KeepEditingCommand { get; }
    public IRelayCommand DiscardCommand { get; }

    /// <summary>The window is to close.</summary>
    public event Action? CloseRequested;

    /// <summary>Why nothing can be changed, or null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReason))]
    public partial string? Reason { get; set; }

    public bool HasReason => Reason is not null;

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    /// <summary>True when no controller is plugged in.</summary>
    [ObservableProperty]
    public partial bool HasNoController { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    public partial ControlRow? Selected { get; set; }

    public bool HasSelected => Selected is not null;

    [ObservableProperty]
    public partial bool IsListening { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool HasChanges { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => Status is not null;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>True while the player is asked what to do with changes that are not saved.</summary>
    [ObservableProperty]
    public partial bool IsAskingToDiscard { get; set; }

    public async Task LoadAsync()
    {
        try
        {
            var program = _services.Settings.Read(settings => settings.VisualPinballPath);
            var (settings, source) = await Task.Run(() => (_services.FindControlsFile() is { } file ? ControlSettings.Load(file) : null, _services.OpenControllers(program)));
            Settings = settings;
            _source = source;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Reason = $"Visual Pinball's settings could not be read: {error.Message}";
            return;
        }

        if (Settings is null)
        {
            Reason = "Visual Pinball keeps its controls in a file that it makes the first time it runs. Play any table once, then come back here.";
            return;
        }

        IsReady = true;
        ShowAll();
        if (_source is not { } controllers)
        {
            Say("Controllers can't be read without Visual Pinball. Choose your Visual Pinball program in Settings.", error: true);
            return;
        }

        controllers.Changed += all => Dispatcher.UIThread.Post(() => OnControllers(all));
        controllers.Input += input => Dispatcher.UIThread.Post(() => OnInput(input));
        try
        {
            await Task.Run(controllers.Start);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Say($"The controllers could not be read: {error.Message}", error: true);
        }
    }

    /// <summary>True when the window may close. Otherwise the player is asked about the changes first.</summary>
    public bool TryClose()
    {
        StopListening();
        IsAskingToDiscard = HasChanges;
        return !HasChanges;
    }

    public void Dispose() => _source?.Dispose();

    internal void AddUsual(ControllerItem item)
    {
        Settings!.AddUsualLayout(item.Connected!);
        Changed();
    }

    internal void Clear(ControllerItem item)
    {
        Settings!.Clear(item.Id);
        Changed();
    }

    internal void SetPlunger(ControllerItem item, bool on)
    {
        if (item.StickPlunges != on && item.Connected?.ByRole("righty") is { } axis)
        {
            Settings!.SetPlungerAxis(item.Id, on ? axis.Number : null);
            Changed();
        }
    }

    internal void SetNudge(ControllerItem item, bool on)
    {
        if (item.StickNudges != on && item.Connected?.ByRole("leftx") is { } side && item.Connected.ByRole("lefty") is { } front)
        {
            Settings!.SetNudgeAxes(item.Id, on ? (side.Number, front.Number) : null);
            Changed();
        }
    }

    private List<ControlRow> Of(ControlGroup group) => _rows.Where(row => row.Action.Group == group).ToList();

    /// <summary>A click on a part: it is shown, and the next button pressed is its own.</summary>
    private void Pick(ControlRow row)
    {
        StopListening();
        Selected?.IsSelected = false;
        Selected = row;
        row.IsSelected = true;
        Listen(row);
    }

    private void Listen(ControlRow? row)
    {
        if (row is not { CanChange: true } || _connected.Count == 0)
        {
            return;
        }

        _capture = new PressCapture(_connected);
        _capture.SetRest(_state.Select(pair => new ControllerInput(pair.Key.Item1, pair.Key.Item2, pair.Value)));
        row.IsListening = true;
        IsListening = true;
        Status = null;
    }

    private void StopListening()
    {
        _capture = null;
        Selected?.IsListening = false;
        IsListening = false;
    }

    private void OnControllers(IReadOnlyList<Controller> all)
    {
        _connected = all;
        _state.Clear();
        if (all.Count == 0)
        {
            StopListening();
        }

        ShowAll();
    }

    private void OnInput(ControllerInput input)
    {
        _state[(input.Controller, input.Number)] = input.Value;
        if (_capture?.Take(input) is { } part && Selected is { } row)
        {
            StopListening();
            Settings!.Add(row.Action.Id, part);
            Changed();
        }

        foreach (var one in _rows)
        {
            one.IsHeld = Settings!.Bindings(one.Action.Id).Any(binding => binding.Parts.All(IsHeld));
        }

        if (input.Number < ControlPart.FirstAxis && input.Value > 0 && Controllers.FirstOrDefault(item => item.Id == input.Controller) is { Connected: { } controller } item)
        {
            item.Pressed = controller.NameOf(new ControlPart(input.Controller, input.Number));
        }
    }

    private bool IsHeld(ControlPart part) =>
        _state.TryGetValue((part.Device, part.Number), out var value) && (part.IsAxis ? part.Below ? value <= part.Threshold : value >= part.Threshold : value > 0);

    private void Changed()
    {
        Status = null;
        IsAskingToDiscard = false;
        ShowAll();
    }

    private void Say(string text, bool error = false)
    {
        IsError = error;
        Status = text;
    }

    private void ShowAll()
    {
        if (Settings is not { } settings)
        {
            return;
        }

        var known = settings.KnownControllers();
        string NameOf(ControlPart part) => _connected.FirstOrDefault(one => one.Id == part.Device) is { } plugged
            ? plugged.NameOf(part)
            : Controller.NameOf(part, known.FirstOrDefault(one => one.Id == part.Device)?.Elements.FirstOrDefault(element => element.Number == part.Number));
        string ControllerName(string id) => _connected.FirstOrDefault(one => one.Id == id)?.DisplayName ?? known.FirstOrDefault(one => one.Id == id)?.Name ?? "";

        var all = _rows.ToDictionary(row => row, row => settings.Bindings(row.Action.Id));
        foreach (var (row, bindings) in all)
        {
            row.CanChange = settings.CanChange(row.Action.Id);
            row.Keys = !row.CanChange ? "Set up in Visual Pinball"
                : string.Join(" or ", bindings.Where(binding => binding.Parts.All(part => part.IsKey)).Select(binding => string.Join(" + ", binding.Parts.Select(part => KeyNames.Of(part.Number)))));
            row.Buttons.Clear();
            foreach (var binding in bindings.Where(binding => !binding.Parts.All(part => part.IsKey)))
            {
                var text = string.Join(" + ", binding.Parts.Select(part => part.IsKey ? KeyNames.Of(part.Number) : NameOf(part)));
                row.Buttons.Add(new ButtonChip(text, ControllerName(binding.Parts.First(part => !part.IsKey).Device), new RelayCommand(() =>
                {
                    StopListening();
                    settings.Remove(row.Action.Id, binding);
                    Changed();
                })));
            }

            row.ButtonText = string.Join(", ", row.Buttons.Select(chip => chip.Text));
            var others = all.Where(other => other.Key != row && !GoTogether(other.Key.Action, row.Action)
                && other.Value.Any(theirs => theirs.Parts is [var one] && !one.IsKey && bindings.Any(own => own.Parts is [var mine] && mine.IsSameInput(one)))).Select(other => other.Key.Name).ToList();
            row.Shared = others.Count == 0 ? null : $"The same button is also used for: {string.Join(", ", others)}.";
        }

        var items = _connected.Select(one => (one.Id, one.DisplayName, (Controller?)one))
            .Concat(known.Where(one => _connected.All(plugged => plugged.Id != one.Id)).Select(one => (one.Id, one.Name, (Controller?)null))).ToList();
        if (!items.Select(item => (item.Item1, item.Item3)).SequenceEqual(Controllers.Select(item => (item.Id, item.Connected))))
        {
            Controllers.Clear();
            foreach (var (id, name, connected) in items)
            {
                Controllers.Add(new ControllerItem(id, name, connected, this));
            }
        }

        foreach (var item in Controllers)
        {
            item.Refresh(known.Any(one => one.Id == item.Id));
        }

        HasNoController = _connected.Count == 0;
        HasChanges = settings.HasChanges;
    }

    /// <summary>A flipper and its second stage share a button on purpose, and so do Visual Pinball's menu and the machine's.</summary>
    private static bool GoTogether(ControlAction one, ControlAction other) =>
        ControlAction.SecondStageOf(one.Id) == other.Id || ControlAction.SecondStageOf(other.Id) == one.Id || one.Id.StartsWith("UI", StringComparison.Ordinal) || other.Id.StartsWith("UI", StringComparison.Ordinal);

    private async Task SaveAsync()
    {
        StopListening();
        var (settings, connected, now) = (Settings!, _connected, _services.Now());
        try
        {
            var saved = await Task.Run(() =>
            {
                // It writes its own controls when it closes, over whatever was saved here.
                if (_services.IsVisualPinballRunning())
                {
                    return false;
                }

                settings.Save(connected, now);
                return true;
            });
            IsAskingToDiscard = false;
            if (!saved)
            {
                Say("Close Visual Pinball first. It writes its controls when it closes, and would undo this.", error: true);
                return;
            }

            ShowAll();
            Say("Saved. Your controller works the next time you start a table.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            IsAskingToDiscard = false;
            Say(error is InvalidOperationException ? error.Message : $"The controls could not be saved: {error.Message}", error: true);
        }
    }
}
