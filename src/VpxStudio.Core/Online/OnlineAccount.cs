using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Online;

/// <summary>
/// The player's online account. Its key is kept in the system's password store; the settings only note that there is one,
/// with the initials and the picture, so that nothing has to be asked for when the app starts.
/// </summary>
public sealed class OnlineAccount(OnlineServer server, SettingsStore settings, ISecretStore secrets)
{
    private const string Site = "vpx-studio-online";
    private const string Name = "player";

    private string? _token;

    public bool IsSignedIn => settings.Read(current => current.OnlineSignedIn);

    /// <summary>The initials as last heard from the server.</summary>
    public string? Initials => settings.Read(current => current.OnlineInitials);

    /// <summary>The number of the picture as last heard from the server.</summary>
    public int? Avatar => settings.Read(current => current.OnlineAvatar);

    public ISecretStore Secrets => secrets;

    /// <summary>How long to wait before asking again whether the player has finished signing in.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(3);

    public OnlineServer Server => server;

    /// <summary>Waits until the player has signed in on the page. False when the time for it ran out.</summary>
    public async Task<bool> FinishSignInAsync(OnlineSignIn started, CancellationToken cancel)
    {
        var until = DateTime.UtcNow.AddSeconds(started.Seconds);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(Interval, cancel).ConfigureAwait(false);
            string? token;
            try
            {
                token = await server.CollectAsync(started.Secret, cancel).ConfigureAwait(false);
            }
            catch (OnlineException error) when (error.IsPassing)
            {
                continue;
            }

            if (token is not null)
            {
                _token = token;
                await secrets.SaveAsync(Site, Name, token, CancellationToken.None).ConfigureAwait(false);
                settings.Update(current => current.OnlineSignedIn = true);
                return true;
            }
        }

        return false;
    }

    public Task<OnlinePlayer> LoadAsync(CancellationToken cancel = default) => NotedAsync(token => server.MeAsync(token, cancel));

    public Task<OnlinePlayer> ChangeAsync(string initials, int? avatar, long? place, CancellationToken cancel = default) =>
        NotedAsync(token => server.ChangeAsync(token, initials, avatar, place, cancel));

    /// <summary>Signs this computer out. The account and its scores stay. It also works without a connection.</summary>
    public async Task SignOutAsync()
    {
        try
        {
            if (await KeyAsync().ConfigureAwait(false) is { } token)
            {
                await server.SignOutAsync(token).ConfigureAwait(false);
            }
        }
        catch (OnlineException)
        {
        }

        await ForgetAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes the account and everything the server has of it.</summary>
    public async Task DeleteAsync()
    {
        await WithKeyAsync(async token =>
        {
            await server.DeleteAsync(token).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        await ForgetAsync().ConfigureAwait(false);
    }

    /// <summary>Everyone's best scores among the player and their friends.</summary>
    public Task<OnlineComparison> ComparisonAsync() => WithKeyAsync(token => server.ComparisonAsync(token));

    public Task<IReadOnlyList<BoardScore>> BoardOfFriendsAsync(string table, string period) => WithKeyAsync(token => server.BoardOfFriendsAsync(token, table, period));

    public Task<IReadOnlyDictionary<string, BoardPlace?>> PlacesOnAsync(string table) => WithKeyAsync(token => server.PlacesOnAsync(token, table));

    /// <summary>The online scores to chase in a game on a table. Empty when they can't be had: a game never waits for them.</summary>
    public async Task<IReadOnlyList<Play.ScoreToBeat>> RivalsAsync(string table)
    {
        try
        {
            var (board, friends, own, me) = (server.BoardAsync(table, "all"), BoardOfFriendsAsync(table, "all"), PlacesOnAsync(table), LoadAsync());
            await Task.WhenAll(board, friends, own, me).ConfigureAwait(false);
            return OnlineRivals.From(await board.ConfigureAwait(false), await friends.ConfigureAwait(false), (await me.ConfigureAwait(false)).Player, (await own.ConfigureAwait(false)).GetValueOrDefault("all")?.Score);
        }
        catch (OnlineException)
        {
            return [];
        }
    }

    /// <summary>Follows the player with this friend code.</summary>
    public Task FollowAsync(string code) => WithKeyAsync(async token =>
    {
        await server.FollowAsync(token, code).ConfigureAwait(false);
        return true;
    });

    public Task UnfollowAsync(long player) => WithKeyAsync(async token =>
    {
        await server.UnfollowAsync(token, player).ConfigureAwait(false);
        return true;
    });

    private async Task<string?> KeyAsync() => _token ??= await secrets.LoadAsync(Site, Name).ConfigureAwait(false);

    private async Task<OnlinePlayer> NotedAsync(Func<string, Task<OnlinePlayer>> ask)
    {
        var player = await WithKeyAsync(ask).ConfigureAwait(false);
        if (player.Initials != Initials || player.Avatar != Avatar)
        {
            settings.Update(current =>
            {
                current.OnlineInitials = player.Initials;
                current.OnlineAvatar = player.Avatar;
            });
        }

        return player;
    }

    internal async Task<T> WithKeyAsync<T>(Func<string, Task<T>> ask)
    {
        if (await KeyAsync().ConfigureAwait(false) is not { } token)
        {
            await ForgetAsync().ConfigureAwait(false);
            throw new OnlineException("You are signed out. Sign in again to go on.", "signed-out");
        }

        try
        {
            return await ask(token).ConfigureAwait(false);
        }
        catch (OnlineException error) when (error.IsSignedOut)
        {
            await ForgetAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ForgetAsync()
    {
        _token = null;
        await secrets.DeleteAsync(Site, Name).ConfigureAwait(false);
        settings.Update(current =>
        {
            current.OnlineSignedIn = false;
            current.OnlineInitials = null;
            current.OnlineAvatar = null;
        });
    }
}
