using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>
/// The settings tab of a game's page. It is there for a table whose machine has its options on switches on a circuit
/// board: such a machine has no menu to change them in, and nobody should have to edit a table's script for them.
/// </summary>
public sealed partial class GameDetail
{
    private int _settingsAsked;

    /// <summary>True when the player's table of this game has a machine with switches.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnSettings), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool HasSettingsTab { get; set; }

    /// <summary>The machine's settings, for the tab to show. Null for a game that has no such tab.</summary>
    [ObservableProperty]
    public partial MachineSettingsViewModel? MachineSettings { get; set; }

    /// <summary>True when the user chose the settings tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnSettings), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool WantsSettings { get; set; }

    public bool IsOnSettings => WantsSettings && HasInstalled && HasSettingsTab;

    [RelayCommand]
    private async Task ShowSettingsAsync()
    {
        (WantsAchievements, WantsSettings) = (false, true);
        if (MachineSettings is { IsLoading: true } settings)
        {
            await settings.LoadAsync();
        }
    }

    /// <summary>Looks whether the player's table has such a machine, and reads its settings again when the tab is open.</summary>
    private async Task ReadSettingsAsync(AppServices services, IReadOnlyList<LocalTable> tables)
    {
        var asked = ++_settingsAsked;
        var program = services.Settings.Read(settings => settings.VisualPinballPath);

        // The first table is the one the page is about: the primary one when there are several.
        var table = tables.Count == 0 ? null : await Task.Run(() => VpxStudio.Core.Firmware.MachineSettings.HasSwitches(program, tables[0]) ? tables[0] : null);
        if (asked != _settingsAsked)
        {
            return;
        }

        if (table is null)
        {
            (HasSettingsTab, MachineSettings, WantsSettings) = (false, null, false);
            return;
        }

        // Changes that are not saved yet stay as they are: a game played in the meantime is found out when they are saved.
        if (MachineSettings is not { } shown || shown.TablePath != table.TablePath)
        {
            MachineSettings = new MachineSettingsViewModel(services, table);
        }
        else if (shown.HasChanges)
        {
            HasSettingsTab = true;
            return;
        }

        HasSettingsTab = true;
        if (IsOnSettings || MachineSettings is { IsLoading: false })
        {
            await MachineSettings.LoadAsync();
        }
    }
}
