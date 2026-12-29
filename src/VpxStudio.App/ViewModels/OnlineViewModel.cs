using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.App.Views;
using VpxStudio.Core.Online;

namespace VpxStudio.App.ViewModels;

/// <summary>A picture to pick.</summary>
public sealed partial class AvatarChoice(int avatar, string name, IRelayCommand command) : ObservableObject
{
    public int? Avatar => avatar;
    public string Name => name;
    public IRelayCommand Command => command;

    [ObservableProperty]
    public partial bool IsPicked { get; set; }
}

/// <summary>A group of pictures, such as the characters. One group is shown at a time.</summary>
public sealed partial class AvatarGroup(string name, IReadOnlyList<AvatarChoice> pictures, IRelayCommand command) : ObservableObject
{
    public string Name => name;
    public IReadOnlyList<AvatarChoice> Pictures => pictures;
    public IRelayCommand Command => command;

    [ObservableProperty]
    public partial bool IsPicked { get; set; }
}

/// <summary>A place the search found.</summary>
public sealed record PlaceChoice(OnlinePlace Place, IRelayCommand Command)
{
    public string Name => Place.Name;
}

/// <summary>The window of the online account: signing in, and the initials, picture and place other players see.</summary>
public sealed partial class OnlineViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly OnlineAccount _account;
    private CancellationTokenSource? _waiting;
    private OnlineSignIn? _started;
    private OnlinePlayer? _saved;
    private OnlinePlace? _place;
    private int _search;

    public OnlineViewModel(AppServices services)
    {
        _services = services;
        _account = services.Online;
        var groups = new List<AvatarGroup>();
        foreach (var (name, numbers) in AvatarPictures.Groups)
        {
            var at = groups.Count;
            var pictures = numbers.Select((number, i) => new AvatarChoice(number, $"{name} {i + 1}", new RelayCommand(() => Pick(number)))).ToList();
            groups.Add(new AvatarGroup(name, pictures, new RelayCommand(() => ShowGroup(groups[at]))));
        }

        Groups = groups;
        SendScores = services.Settings.Read(settings => settings.SendScores);
        ShowPicture();
    }

    [RelayCommand]
    private Task OpenPrivacyAsync() => _services.OpenLink(new Uri("https://github.com/codingncaffeine/VPX-Studio/blob/main/PRIVACY.md"));

    /// <summary>Whether scores go to the server. It is kept as soon as it is changed.</summary>
    [ObservableProperty]
    public partial bool SendScores { get; set; }

    partial void OnSendScoresChanged(bool value) => _ = Task.Run(() =>
    {
        if (_services.Settings.Read(settings => settings.SendScores) != value)
        {
            _services.Settings.Update(settings => settings.SendScores = value);
        }
    });

    /// <summary>The pictures to pick from, in groups.</summary>
    public IReadOnlyList<AvatarGroup> Groups { get; }

    public bool HasPictures => Groups.Count > 0;

    /// <summary>The pictures of the group that is open.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AvatarChoice> Pictures { get; set; } = [];

    /// <summary>How long the search waits for the next letter.</summary>
    public TimeSpan TypingPause { get; set; } = TimeSpan.FromMilliseconds(300);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut), nameof(IsWaiting), nameof(IsProfile), nameof(IsUnreachable))]
    public partial OnlineStep Step { get; set; } = OnlineStep.Loading;

    public bool IsSignedOut => Step == OnlineStep.SignedOut;
    public bool IsWaiting => Step == OnlineStep.Waiting;
    public bool IsProfile => Step == OnlineStep.Profile;
    public bool IsUnreachable => Step == OnlineStep.Unreachable;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(SaveCommand), nameof(SignOutCommand), nameof(DeleteCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>What went wrong, or what was done.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial bool IsError { get; set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    /// <summary>The code the page has to show too.</summary>
    [ObservableProperty]
    public partial string Code { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Initials { get; set; } = "";

    [ObservableProperty]
    public partial int? Avatar { get; set; }

    [ObservableProperty]
    public partial string PlaceQuery { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoPlaces))]
    public partial IReadOnlyList<PlaceChoice>? Places { get; set; }

    public bool HasNoPlaces => Places is { Count: 0 };

    public string? PlaceName => _place?.Name;
    public bool HasPlace => _place is not null;

    [ObservableProperty]
    public partial string FriendCode { get; set; } = "";

    [ObservableProperty]
    public partial bool IsNew { get; set; }

    [ObservableProperty]
    public partial bool IsAskingToDelete { get; set; }

    /// <summary>Said when the computer has no password store.</summary>
    public string? KeyNote => _account.Secrets.Remembers ? null : "This computer has no password store, so you will have to sign in again the next time you start VPX Studio.";
    public bool HasKeyNote => KeyNote is not null;

    /// <summary>What is left of a text as initials: three capital letters at most.</summary>
    public static string Clean(string? text) => string.Concat((text ?? "").ToUpperInvariant().Where(letter => letter is >= 'A' and <= 'Z').Take(3));

    partial void OnInitialsChanged(string value) => ClearDone();

    partial void OnPlaceQueryChanged(string value) => _ = FindPlacesAsync();

    public async Task LoadAsync()
    {
        if (!await Task.Run(() => _account.IsSignedIn))
        {
            Step = OnlineStep.SignedOut;
            return;
        }

        await TryAsync(async () => Show(await Task.Run(() => _account.LoadAsync())));
        if (Step == OnlineStep.Loading)
        {
            Step = OnlineStep.Unreachable;
        }
    }

    [RelayCommand]
    private Task RetryAsync()
    {
        Step = OnlineStep.Loading;
        return LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(IsFree))]
    private async Task SignInAsync()
    {
        using var waiting = new CancellationTokenSource();
        _waiting = waiting;
        await TryAsync(async () =>
        {
            var started = await Task.Run(() => _account.Server.StartSignInAsync(waiting.Token));
            _started = started;
            Code = started.Code;
            Step = OnlineStep.Waiting;
            await _services.OpenLink(started.Url);
            if (await Task.Run(() => _account.FinishSignInAsync(started, waiting.Token)))
            {
                Show(await Task.Run(() => _account.LoadAsync()));
                _services.OnlineChanged();
            }
            else
            {
                Step = OnlineStep.SignedOut;
                Say("The sign-in ran out of time. Try again when you are ready.", error: true);
            }
        });
        _waiting = null;
        _started = null;
        if (Step is OnlineStep.Waiting or OnlineStep.Loading)
        {
            Step = OnlineStep.SignedOut;
        }
    }

    [RelayCommand]
    private async Task OpenPageAsync()
    {
        if (_started is { } started)
        {
            await _services.OpenLink(started.Url);
        }
    }

    /// <summary>Stops waiting for the browser. The window calls it when it closes, too.</summary>
    [RelayCommand]
    public void CancelSignIn() => _waiting?.Cancel();

    [RelayCommand]
    private void RemovePlace() => Choose(null);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var (initials, avatar, place) = (Initials, Avatar, _place?.Id);
        await TryAsync(async () =>
        {
            Show(await Task.Run(() => _account.ChangeAsync(initials, avatar, place)));
            Say("Saved.", error: false);
            _services.OnlineChanged();
        });
    }

    [RelayCommand(CanExecute = nameof(IsFree))]
    private Task SignOutAsync() => TryAsync(async () =>
    {
        await Task.Run(_account.SignOutAsync);
        Step = OnlineStep.SignedOut;
        Say("You are signed out. Your account and your scores are still there.", error: false);
        _services.OnlineChanged();
    });

    [RelayCommand]
    private void AskToDelete() => IsAskingToDelete = !IsAskingToDelete;

    [RelayCommand(CanExecute = nameof(IsFree))]
    private Task DeleteAsync() => TryAsync(async () =>
    {
        await Task.Run(_account.DeleteAsync);
        Step = OnlineStep.SignedOut;
        Say("Your online account and everything in it has been deleted.", error: false);
        _services.OnlineChanged();
    });

    private bool IsFree() => !IsBusy;

    private bool CanSave() => !IsBusy && Initials.Length == 3 && _saved is { } saved
        && (Initials != saved.Initials || Avatar != saved.Avatar || _place?.Id != saved.Place?.Id);

    private void Show(OnlinePlayer player)
    {
        _saved = player;
        Initials = player.Initials ?? "";
        IsNew = player.Initials is null;
        FriendCode = player.SpacedCode;
        Avatar = player.Avatar;
        ShowPicture();
        Choose(player.Place);
        IsAskingToDelete = false;
        Step = OnlineStep.Profile;
    }

    private void Pick(int number)
    {
        Avatar = number;
        foreach (var choice in Groups.SelectMany(group => group.Pictures))
        {
            choice.IsPicked = choice.Avatar == number;
        }

        ClearDone();
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Marks the player's picture and opens the group it is in, or the first one.</summary>
    private void ShowPicture()
    {
        AvatarGroup? own = null;
        foreach (var group in Groups)
        {
            foreach (var choice in group.Pictures)
            {
                choice.IsPicked = choice.Avatar == Avatar;
                own = choice.IsPicked ? group : own;
            }
        }

        if ((own ?? Groups.FirstOrDefault()) is { } shown)
        {
            ShowGroup(shown);
        }
    }

    private void ShowGroup(AvatarGroup shown)
    {
        foreach (var group in Groups)
        {
            group.IsPicked = group == shown;
        }

        Pictures = shown.Pictures;
    }

    private void Choose(OnlinePlace? place)
    {
        _place = place;
        PlaceQuery = "";
        Places = null;
        ClearDone();
        OnPropertyChanged(nameof(PlaceName));
        OnPropertyChanged(nameof(HasPlace));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private async Task FindPlacesAsync()
    {
        var version = ++_search;
        var query = PlaceQuery.Trim();
        if (query.Length < 3)
        {
            Places = null;
            return;
        }

        await Task.Delay(TypingPause);
        if (version != _search)
        {
            return;
        }

        try
        {
            var found = await Task.Run(() => _account.Server.PlacesAsync(query));
            // The same answer leaves the list as it is, so that nothing moves away under a click.
            if (version == _search && !(Places?.Select(choice => choice.Place).SequenceEqual(found) ?? false))
            {
                Places = found.Select(place => new PlaceChoice(place, new RelayCommand(() => Choose(place)))).ToList();
            }
        }
        catch (OnlineException error) when (version == _search)
        {
            Say(error.Message, error: true);
        }
        catch (OnlineException)
        {
        }
    }

    private async Task TryAsync(Func<Task> work)
    {
        IsBusy = true;
        Status = null;
        try
        {
            await work();
        }
        catch (OnlineException error)
        {
            if (error.IsSignedOut)
            {
                Step = OnlineStep.SignedOut;
                _services.OnlineChanged();
            }

            Say(error.Message, error: true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say($"This could not be saved on your computer: {error.Message}", error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Say(string text, bool error)
    {
        IsError = error;
        Status = text;
    }

    /// <summary>"Saved" goes away as soon as something is changed again.</summary>
    private void ClearDone()
    {
        if (!IsError)
        {
            Status = null;
        }
    }
}

public enum OnlineStep
{
    Loading,
    Unreachable,
    SignedOut,
    Waiting,
    Profile,
}
