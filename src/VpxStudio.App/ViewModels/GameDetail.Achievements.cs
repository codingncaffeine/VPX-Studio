using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>The tabs of a game's page: the table itself, and what the player has reached on it. The settings tab is in a part of its own.</summary>
public sealed partial class GameDetail
{
    private int _achievementsAsked;

    /// <summary>What the achievements tab shows. Null until it has been read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AchievementsTitle))]
    public partial TableAchievements? Achievements { get; set; }

    public string AchievementsTitle => Achievements is { } read ? $"Achievements  {read.Unlocked}/{read.Cards.Count}" : "Achievements";

    /// <summary>True when the user chose the achievements tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnAchievements), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool WantsAchievements { get; set; }

    /// <summary>Only a game with a table on this computer has the tab.</summary>
    public bool IsOnAchievements => WantsAchievements && HasInstalled;

    public bool IsOnTable => !IsOnAchievements && !IsOnSettings;
    public bool ShowsInstalled => IsOnTable && HasInstalled;

    [RelayCommand]
    private void ShowTable() => (WantsAchievements, WantsSettings) = (false, false);

    [RelayCommand]
    private void ShowAchievements() => (WantsSettings, WantsAchievements) = (false, true);

    private async Task ReadAchievementsAsync(AppServices services, IReadOnlyList<LocalTable> tables)
    {
        var asked = ++_achievementsAsked;
        var read = tables.Count == 0 ? null : await Task.Run(() => TableAchievements.Read(services, tables, Game.Id));

        // The folder may have been read again in the meantime.
        if (asked == _achievementsAsked)
        {
            Achievements = read;
        }
    }
}
