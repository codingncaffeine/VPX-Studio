using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.Core.Library;

namespace VpxStudio.App.ViewModels;

/// <summary>The page with the achievements of the whole collection, and what the grid shows of them.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The places of the achievements among the choices of the grid.</summary>
    private const int NotStarted = 6;
    private const int InProgress = 7;
    private const int Finished = 8;
    private const int ReachedSort = 7;

    private int _collectionVersion;

    /// <summary>What the player has reached so far. Null until it has been read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownCollection))]
    public partial CollectionAchievements? Collection { get; set; }

    /// <summary>True while the page of the collection covers the grid. A table opened from it lies on top, and going back leads here again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownCollection), nameof(BackText))]
    public partial bool IsOnCollection { get; set; }

    /// <summary>The page is only made while it is open.</summary>
    public CollectionAchievements? ShownCollection => IsOnCollection && !IsOnFriends ? Collection : null;

    /// <summary>Where the way back from a table's page leads.</summary>
    public string BackText => !IsOnCollection ? "All tables" : IsOnFriends ? "Friends" : "Achievements";

    [RelayCommand]
    private void OpenCollection() => IsOnCollection = true;

    /// <summary>The other tab of the page.</summary>
    public FriendsViewModel Friends => field ??= new FriendsViewModel(_services, OpenAchievements);

    /// <summary>True while the page shows the friends in place of the achievements.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnReached), nameof(ShownCollection), nameof(BackText))]
    public partial bool IsOnFriends { get; set; }

    public bool IsOnReached => !IsOnFriends;

    [RelayCommand]
    private void ShowReachedTab() => IsOnFriends = false;

    [RelayCommand]
    private void ShowFriendsTab()
    {
        IsOnFriends = true;
        _ = Friends.LoadAsync();
    }

    /// <summary>The scores of friends may have changed while the page was closed, or while a table was open.</summary>
    partial void OnIsOnCollectionChanged(bool value) => LoadFriends();

    private void LoadFriends()
    {
        if (IsOnCollection && IsOnFriends && !IsViewing)
        {
            _ = Friends.LoadAsync();
        }
    }

    /// <summary>Opens a game on its achievements, whether the grid shows it at the moment or not.</summary>
    private void OpenAchievements(string id)
    {
        if (_services.Listed?.Games.FirstOrDefault(game => game.Id == id) is { } game)
        {
            Select(CardOf(game));
            Selected?.ShowAchievementsCommand.Execute(null);
            IsViewing = true;
        }
    }

    private async Task ReadCollectionAsync(LocalLibrary library, string? program)
    {
        var version = ++_collectionVersion;
        var read = await Task.Run(() => CollectionAchievements.Read(_services, library, program, OpenAchievements));

        // The folder may have been read again in the meantime.
        if (version != _collectionVersion || read is null)
        {
            return;
        }

        Collection = read;
        foreach (var card in _cards.Values)
        {
            ShowReached(card);
        }

        if (Show is NotStarted or InProgress or Finished || Sort == ReachedSort)
        {
            await ApplyQueryAsync();
        }
    }

    private void ShowReached(GameCard card) => card.Reached = Collection?.ByGame.TryGetValue(card.Game.Id, out var reached) == true ? reached : default;
}
