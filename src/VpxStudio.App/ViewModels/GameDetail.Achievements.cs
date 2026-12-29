using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>The two tabs of a game's page: the table itself, and what the player has reached on it.</summary>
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
    public bool IsOnAchievements => WantsAchievements && !WantsBoard && HasInstalled;

    /// <summary>True when the user chose the leaderboard tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnAchievements), nameof(IsOnBoard), nameof(IsOnTable), nameof(ShowsInstalled))]
    public partial bool WantsBoard { get; set; }

    public bool IsOnBoard => WantsBoard && HasInstalled;

    /// <summary>The leaderboard tab. It only asks the server while it is open.</summary>
    [ObservableProperty]
    public partial LeaderboardViewModel? Board { get; set; }

    partial void OnWantsBoardChanged(bool value) => LoadBoard();

    private void ShowBoard(AppServices services, IReadOnlyList<LocalTable> tables)
    {
        Board ??= new LeaderboardViewModel(services);
        Board.Take(tables);
        LoadBoard();
    }

    private void LoadBoard()
    {
        if (IsOnBoard)
        {
            _ = Board?.LoadAsync();
        }
    }

    public bool IsOnTable => !IsOnAchievements && !IsOnBoard;
    public bool ShowsInstalled => IsOnTable && HasInstalled;

    [RelayCommand]
    private void ShowTable() => (WantsAchievements, WantsBoard) = (false, false);

    [RelayCommand]
    private void ShowAchievements() => (WantsAchievements, WantsBoard) = (true, false);

    [RelayCommand]
    private void ShowLeaderboard() => WantsBoard = true;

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
