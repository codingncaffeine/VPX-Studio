using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>One setting on the page: its name, what it does, and the control that changes it.</summary>
public sealed partial class SettingRow : ObservableObject
{
    private readonly Action _changed;

    public SettingRow(MachineSetting setting, Action changed)
    {
        Setting = setting;
        _changed = changed;
        Stored = setting.Value;
        ToFactoryCommand = new RelayCommand(() => Set(Setting.Factory ?? Setting.Value));
        UndoCommand = new RelayCommand(() => Set(Setting.Value));
    }

    public MachineSetting Setting { get; }
    public string Name => Setting.Name;

    /// <summary>What the setting does. One nobody has explained says so, and gives the maker's own words.</summary>
    public string Explanation => Setting.Explanation ?? (Setting.Id.StartsWith("switches:", StringComparison.Ordinal)
        ? $"One of this game's own switches, which its manual calls \"{Setting.MakersLabel}\". The choices say what it does."
        : $"A setting of this game's own. The machine's menu calls it \"{Setting.MakersLabel}\", and doesn't say more about it.");

    /// <summary>Everything there is to say about the setting, for the pointer resting on it.</summary>
    public string Details => string.Join("\n\n", new[]
    {
        Explanation,
        Range(),
        HasFactory ? $"The maker set it to: {Setting.Show(Setting.Factory!.Value)}." : null,
        Setting.Explanation is null ? null : $"The machine's own name for it: {Setting.MakersLabel}",
    }.Where(line => line is not null));

    public bool IsChoice => Setting.Options.Count > 0;
    public bool IsSlider => !IsChoice && Setting.IsSlider;
    public bool IsNumber => !IsChoice && !Setting.IsSlider;
    public IReadOnlyList<SettingOption> Options => Setting.Options;

    /// <summary>The value as the machine stores it.</summary>
    public long Stored { get; private set; }

    public bool IsChanged => Stored != Setting.Value;
    public string WasText => $"Was: {Setting.Show(Setting.Value)}";
    public bool HasFactory => Setting.Factory is { } factory && Setting.Allows(factory);
    public bool IsNotFactory => HasFactory && Stored != Setting.Factory;
    public string FactoryText => HasFactory ? $"Maker's setting: {Setting.Show(Setting.Factory!.Value)}" : "";
    public IRelayCommand ToFactoryCommand { get; }
    public IRelayCommand UndoCommand { get; }

    /// <summary>The choice made. A list that is being put away briefly has none, which changes nothing.</summary>
    public SettingOption? Choice
    {
        get => Options.FirstOrDefault(option => option.Value == Stored);
        set
        {
            if (value is not null)
            {
                Set(value.Value);
            }
        }
    }

    public double SliderValue
    {
        get => Stored;
        set
        {
            // Every row has all three controls and shows one. The ones out of sight hold values to limits of their
            // own and hand those back, so only the control the player sees is listened to.
            if (IsSlider)
            {
                Set((long)Math.Round(value));
            }
        }
    }

    public double SliderMinimum => Setting.Minimum;
    public double SliderMaximum => Setting.Maximum;
    public string SliderText => $"{Stored} of {Setting.Maximum}";

    /// <summary>The number as the player reads it. The machine may keep only the millions.</summary>
    public decimal? Number
    {
        get => (Stored * Setting.Scale) + Setting.Offset;
        set
        {
            if (!IsNumber)
            {
                return;
            }

            if (value is { } typed)
            {
                // The nearest number the machine can keep.
                var stored = (long)Math.Round((typed - Setting.Offset) / Setting.Scale, MidpointRounding.AwayFromZero);
                stored = Math.Clamp(Setting.Minimum + ((long)Math.Round((stored - Setting.Minimum) / (double)Setting.Step, MidpointRounding.AwayFromZero) * Setting.Step), Setting.Minimum, Setting.Maximum);
                Set(stored);
            }

            // A number that was moved to one the machine can keep is shown as what it became.
            OnPropertyChanged();
        }
    }

    public decimal NumberMinimum => (Setting.Minimum * Setting.Scale) + Setting.Offset;
    public decimal NumberMaximum => (Setting.Maximum * Setting.Scale) + Setting.Offset;
    public decimal NumberStep => Setting.Step * Setting.Scale;

    public bool Matches(string query) => query.Length == 0
        || Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Explanation.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Setting.MakersLabel.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private string? Range() => IsChoice ? null
        : $"It goes from {Setting.Show(Setting.Minimum)} to {Setting.Show(Setting.Maximum)}" + (Setting.Step > 1 ? $", in steps of {(Setting.Step * Setting.Scale).ToString("N0", CultureInfo.CurrentCulture)}." : ".");

    private void Set(long value)
    {
        if (value == Stored || (value != Setting.Value && !Setting.Allows(value)))
        {
            return;
        }

        Stored = value;
        OnPropertyChanged(string.Empty);
        _changed();
    }
}

/// <summary>A heading at the side, with the settings about one thing.</summary>
public sealed partial class SettingPage : ObservableObject
{
    public SettingPage(SettingTopic topic, IReadOnlyList<SettingRow> rows)
    {
        (Topic, Title, Note, Rows) = (topic, SettingWords.TitleOf(topic), SettingWords.NoteOf(topic), rows);
    }

    /// <summary>The page for how loud the table is, which is no setting of the machine's and is there for every table.</summary>
    private SettingPage()
    {
        (Title, Rows, IsVolume) = ("Volume", [], true);
    }

    public static SettingPage ForVolume() => new();

    /// <summary>The page for which score display the table shows, there for a table that has a choice.</summary>
    public static SettingPage ForDisplay() => new() { Title = "Score display", IsVolume = false, IsDisplay = true };

    public SettingTopic Topic { get; }
    public string Title { get; private init; }
    public string? Note { get; }
    public IReadOnlyList<SettingRow> Rows { get; }

    /// <summary>True for the page with the table's volume.</summary>
    public bool IsVolume { get; private init; }

    /// <summary>True for the page with the table's score display.</summary>
    public bool IsDisplay { get; private init; }

    /// <summary>How many of the page's settings have been changed and not saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    public partial int Changes { get; set; }

    public bool HasChanges => Changes > 0;
}

/// <summary>The window with a table's machine settings: read when it opens, written back when the player saves.</summary>
public sealed partial class MachineSettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly LocalTable _table;
    private MachineSettings? _machine;
    private List<SettingRow> _rows = [];

    public MachineSettingsViewModel(AppServices services, LocalTable table)
    {
        _services = services;
        _table = table;
        Setup = new MachineSetup(services) { Done = SetUpAsync };
        Sound = new TableSoundViewModel(services, table);
        Display = new TableDisplayViewModel(services, table);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => ChangeCount > 0);
        AllToFactoryCommand = new RelayCommand(AllToFactory);
        UndoAllCommand = new RelayCommand(() => _rows.ForEach(row => row.UndoCommand.Execute(null)));
        DiscardCommand = new RelayCommand(() =>
        {
            _discard = true;
            Close();
        });
        KeepEditingCommand = new RelayCommand(() => IsAskingToDiscard = false);
    }

    public string TableName => _table.Name;

    /// <summary>The table these settings are for.</summary>
    public string TablePath => _table.TablePath;

    /// <summary>The offer to set the machine up first, for one that needs it.</summary>
    public MachineSetup Setup { get; }

    /// <summary>How loud the table is: the first page, and there for every table.</summary>
    public TableSoundViewModel Sound { get; }

    /// <summary>Which score display the table shows.</summary>
    public TableDisplayViewModel Display { get; }

    /// <summary>True while the page with the table's score display is the one shown.</summary>
    public bool IsOnDisplay => Page is { IsDisplay: true } && Query.Trim().Length == 0;

    /// <summary>True while the page with the table's volume is the one shown.</summary>
    public bool IsOnVolume => Page is { IsVolume: true } && Query.Trim().Length == 0;

    /// <summary>True while settings of the machine are shown: a page of them, or what a search found.</summary>
    public bool IsOnSettings => !IsOnVolume && !IsOnDisplay;

    /// <summary>True when the volume page also has to say why the machine's own settings are not there.</summary>
    public bool ShowsReason => IsOnVolume && HasReason;

    private async Task SetUpAsync()
    {
        await LoadAsync();
        await _services.RefreshLibrary();
    }

    public ObservableCollection<SettingPage> Pages { get; } = [];
    public IAsyncRelayCommand SaveCommand { get; }
    public IRelayCommand AllToFactoryCommand { get; }
    public IRelayCommand UndoAllCommand { get; }
    public IRelayCommand DiscardCommand { get; }
    public IRelayCommand KeepEditingCommand { get; }

    /// <summary>Closes the window. The window sets it.</summary>
    public Action Close { get; set; } = () => { };

    private bool _discard;

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    /// <summary>Why there is nothing to change, when there isn't.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReason))]
    [NotifyPropertyChangedFor(nameof(HasReason))]
    public partial string? Reason { get; set; }

    public bool HasReason => Reason is not null;

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    /// <summary>Said above the settings when only some of the machine's are known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPartNote), nameof(ShowsPartNote))]
    public partial string? PartNote { get; set; }

    public bool HasPartNote => PartNote is not null;

    /// <summary>The note about the switches belongs to the machine's settings, not to the table's volume.</summary>
    public bool ShowsPartNote => HasPartNote && IsOnSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnVolume), nameof(IsOnDisplay), nameof(IsOnSettings), nameof(ShowsReason), nameof(ShowsPartNote))]
    public partial SettingPage? Page { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnVolume), nameof(IsOnDisplay), nameof(IsOnSettings), nameof(ShowsReason), nameof(ShowsPartNote))]
    public partial string Query { get; set; } = "";

    /// <summary>The settings on show: the chosen heading's, or everything that fits the search.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SettingRow> Shown { get; set; } = [];

    [ObservableProperty]
    public partial string ShownTitle { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShownNote))]
    public partial string? ShownNote { get; set; }

    public bool HasShownNote => ShownNote is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(ChangeText))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial int ChangeCount { get; set; }

    public bool HasChanges => ChangeCount > 0;
    public string ChangeText => ChangeCount == 1 ? "1 change, not saved yet" : $"{ChangeCount} changes, not saved yet";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool IsError { get; set; }

    [ObservableProperty]
    public partial bool IsAskingToDiscard { get; set; }

    [ObservableProperty]
    public partial bool HasFactorySettings { get; set; }

    partial void OnPageChanged(SettingPage? value)
    {
        if (value is not null && Query.Length > 0)
        {
            Query = "";
        }

        ShowRows();
    }

    partial void OnQueryChanged(string value) => ShowRows();

    private void ShowRows()
    {
        var query = Query.Trim();
        if (query.Length > 0)
        {
            Shown = _rows.Where(row => row.Matches(query)).ToList();
            ShownTitle = Shown.Count == 0 ? $"Nothing here is about \"{query}\"" : Shown.Count == 1 ? "1 setting found" : $"{Shown.Count} settings found";
            ShownNote = null;
            return;
        }

        Shown = Page?.Rows ?? [];
        ShownTitle = Page?.Title ?? "";
        ShownNote = Page is { IsVolume: true }
            ? "How loud this table is, apart from your other tables. Many older machines had a volume knob inside and no setting for it, so this is the place to turn one up or down."
            : Page is { IsDisplay: true }
            ? "Visual Pinball has a score panel of its own, and many tables draw a score display too, so you can see the score twice. Choose what this table shows."
            : Page?.Note;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        var program = _services.Settings.Read(settings => settings.VisualPinballPath);
        var (state, machine) = await Task.Run(() => MachineSettings.Load(program, _table));

        // A table that was never played has no memory to read. Its machine is started once without a window, which
        // leaves what a first game would have left, and the memory is read then.
        if (state == SettingsState.NotPlayedYet && await Task.Run(() => _services.FirstRunAsync(_table)) == FirstRunResult.Done)
        {
            (state, machine) = await Task.Run(() => MachineSettings.Load(program, _table));
        }

        await Setup.CheckAsync(_table);
        _machine = machine;
        await Sound.LoadAsync();
        await Display.LoadAsync();

        // A machine that has just been set up from here has its settings now, and those are what the player was after.
        var (topic, onVolume) = (Page?.Topic, Page is null or { IsVolume: true } && !(Pages.Count > 0 && Pages.All(page => page.IsVolume || page.IsDisplay) && state == SettingsState.Ready));
        _rows = machine?.Settings.Select(setting => new SettingRow(setting, Count)).ToList() ?? [];
        Pages.Clear();
        Pages.Add(SettingPage.ForVolume());
        if (Display.HasChoice)
        {
            Pages.Add(SettingPage.ForDisplay());
        }

        foreach (var group in _rows.GroupBy(row => row.Setting.Topic).OrderBy(group => group.Key))
        {
            Pages.Add(new SettingPage(group.Key, group.ToList()));
        }

        Reason = state switch
        {
            SettingsState.Ready => null,
            SettingsState.NoMachine => "This table doesn't run a real machine's software through Visual Pinball's own emulator, so there are no machine settings to change.",
            SettingsState.NotPlayedYet => "The machine saves its settings the first time it is turned off, and VPX Studio could not start it for that. Play this table once and close it, and they show up here after that.",
            SettingsState.NotSetUp => "This table won't take coins until its machine has been set up, which has to be done once. After that, its settings show up here.",
            SettingsState.NotMapped => "Where this machine keeps its settings hasn't been worked out yet, so they can't be changed here. You can still change them in the machine's own menu while you play. The table's firmware tips say which keys open it.",
            _ => "This table's memory file isn't what this machine's should look like, so it was left alone. Playing the table once more may put it right.",
        };
        IsReady = state == SettingsState.Ready;
        PartNote = IsReady && _rows.All(row => row.Setting.Id.StartsWith("switches:", StringComparison.Ordinal))
            ? "These are the switches on the machine's circuit board. If the machine has a settings menu too, it hasn't been worked out yet. The table's firmware tips say which keys open it."
            : null;
        HasFactorySettings = _rows.Any(row => row.HasFactory);
        Page = (onVolume ? null : Pages.FirstOrDefault(page => !page.IsVolume && !page.IsDisplay && page.Topic == topic)) ?? Pages[0];
        ShowRows();
        Count();
        IsLoading = false;
    }

    /// <summary>True when the window may close. With changes that are not saved it asks first.</summary>
    public bool MayClose()
    {
        if (_discard || ChangeCount == 0)
        {
            return true;
        }

        IsAskingToDiscard = true;
        return false;
    }

    private void Count()
    {
        foreach (var page in Pages)
        {
            page.Changes = page.Rows.Count(row => row.IsChanged);
        }

        ChangeCount = _rows.Count(row => row.IsChanged);
        if (ChangeCount > 0)
        {
            Status = null;
            IsError = false;
        }
        else
        {
            IsAskingToDiscard = false;
        }
    }

    private void AllToFactory()
    {
        foreach (var row in _rows.Where(row => row.IsNotFactory))
        {
            row.ToFactoryCommand.Execute(null);
        }
    }

    private async Task SaveAsync()
    {
        if (_machine is not { } machine)
        {
            return;
        }

        IsAskingToDiscard = false;
        IsError = false;
        if (!_services.TryBeginWork("saving a machine's settings"))
        {
            Refuse(_services.WhyBusy("A table is running. Close it first: the machine writes its settings when it is turned off, and would undo these."));
            return;
        }

        try
        {
            if (await Task.Run(_services.IsVisualPinballRunning))
            {
                Refuse("Visual Pinball is running. Close it first: the machine writes its settings when it is turned off, and would undo these.");
                return;
            }

            var changes = _rows.Where(row => row.IsChanged).ToDictionary(row => row.Setting.Id, row => row.Stored);
            var now = _services.Now();
            await Task.Run(() => machine.Save(changes, now));
            await LoadAsync();
            Status = (changes.Count == 1 ? "Saved. The change" : $"Saved. The {changes.Count} changes") + $" will be there the next time you play. The settings as they were are kept in the \"{Path.GetFileName(machine.CopiesFolder)}\" folder beside them.";
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Refuse(error is InvalidOperationException ? error.Message : $"The settings could not be saved: {error.Message}");
        }
        finally
        {
            _services.EndPlaying();
        }
    }

    private void Refuse(string why)
    {
        IsError = true;
        Status = why;
    }
}
