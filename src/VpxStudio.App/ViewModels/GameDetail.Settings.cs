using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// The settings tab of a game's page, for what a player would otherwise have to change in a table's script or in
/// Visual Pinball's menu while playing. Every table has its volume there. A table whose machine has its options on
/// switches on a circuit board, and no menu to change them in, has those as well.
/// </summary>
public sealed partial class GameDetail
{
    private int _settingsAsked;
    private AppServices? _settingsServices;
    private LocalTable? _settingsTable;

    /// <summary>True when the player has a table of this game, which is what the tab is about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnSettings), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool HasSettingsTab { get; set; }

    /// <summary>How loud the table is. Null for a game the player has no table of.</summary>
    [ObservableProperty]
    public partial TableSoundViewModel? Sound { get; set; }

    /// <summary>True when the table's machine has switches and no menu.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersPreferences))]
    public partial bool HasSwitches { get; set; }

    /// <summary>The settings on the machine's switches, for the tab to show. Null for a machine that has none.</summary>
    [ObservableProperty]
    public partial MachineSettingsViewModel? MachineSettings { get; set; }

    /// <summary>True when the table runs a machine that has a menu of its own: its settings are in the preferences window.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersPreferences))]
    public partial bool HasMenu { get; set; }

    public bool OffersPreferences => HasMenu && !HasSwitches;

    /// <summary>True when the user chose the settings tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnSettings), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool WantsSettings { get; set; }

    public bool IsOnSettings => WantsSettings && HasInstalled && HasSettingsTab;

    [RelayCommand]
    private async Task ShowSettingsAsync()
    {
        (WantsAchievements, WantsSettings) = (false, true);
        if (Sound is { IsLoaded: false } sound)
        {
            await sound.LoadAsync();
        }

        if (MachineSettings is { IsLoading: true } settings)
        {
            await settings.LoadAsync();
        }
    }

    /// <summary>Opens the preferences window of the table the tab is about.</summary>
    [RelayCommand]
    private async Task OpenPreferencesAsync()
    {
        if (_settingsServices is { } services && _settingsTable is { } table)
        {
            await services.OpenPreferences(table);
            await services.RefreshLibrary();
        }
    }

    /// <summary>Looks what the tab has to offer for the player's table, and reads it again when the tab is open.</summary>
    private async Task ReadSettingsAsync(AppServices services, IReadOnlyList<LocalTable> tables)
    {
        var asked = ++_settingsAsked;
        var program = services.Settings.Read(settings => settings.VisualPinballPath);

        // The first table is the one the page is about: the primary one when there are several.
        var table = tables.Count == 0 ? null : tables[0];
        var switches = table is not null && await Task.Run(() => VpxStudio.Core.Firmware.MachineSettings.HasSwitches(program, table));
        if (asked != _settingsAsked)
        {
            return;
        }

        (_settingsServices, _settingsTable) = (services, table);
        if (table is null)
        {
            (HasSettingsTab, Sound, MachineSettings, HasSwitches, HasMenu, WantsSettings) = (false, null, null, false, false, false);
            return;
        }

        HasMenu = table.RequiredRom is not null && (table.Emulator is null || table.Emulator.Equals("VPinMAME", StringComparison.OrdinalIgnoreCase));
        if (Sound is not { } heard || heard.TablePath != table.TablePath)
        {
            Sound = new TableSoundViewModel(services, table);
        }

        // Changes that are not saved yet stay as they are: a game played in the meantime is found out when they are saved.
        if (!switches)
        {
            MachineSettings = null;
        }
        else if (MachineSettings is not { } shown || shown.TablePath != table.TablePath)
        {
            MachineSettings = new MachineSettingsViewModel(services, table);
        }

        (HasSwitches, HasSettingsTab) = (switches, true);
        if (IsOnSettings || Sound is { IsLoaded: true })
        {
            await Sound!.LoadAsync();
        }

        if (MachineSettings is { HasChanges: false } settings && (IsOnSettings || !settings.IsLoading))
        {
            await settings.LoadAsync();
        }
    }
}
