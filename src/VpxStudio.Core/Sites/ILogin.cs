namespace VpxStudio.Core.Sites;

/// <summary>A place the user has a login for, as the settings show it.</summary>
public interface ILogin
{
    string Name { get; }
    string Address { get; }

    /// <summary>What the login is for, where that needs saying.</summary>
    string? Note { get; }
    string? Username { get; }
    bool IsSignedIn { get; }

    /// <summary>Tries a login, and keeps it when it is accepted.</summary>
    Task<SignInResult> SaveAndSignInAsync(string username, string password);

    /// <summary>Tries the login that is kept.</summary>
    Task<SignInResult> CheckAsync();
    Task RemoveAsync();
}

/// <summary>The login of one of the member sites.</summary>
public sealed class SiteLogin(SiteInfo site, SiteAccounts accounts) : ILogin
{
    public string Name => site.Name;
    public string Address => site.Host;
    public string? Note => null;
    public string? Username => accounts.Username(site);
    public bool IsSignedIn => accounts.IsSignedIn(site);

    public Task<SignInResult> SaveAndSignInAsync(string username, string password) => accounts.SaveAndSignInAsync(site, username, password);

    public async Task<SignInResult> CheckAsync()
    {
        try
        {
            await accounts.SignedInAsync(site, again: true).ConfigureAwait(false);
            return new SignInResult(SignInOutcome.SignedIn);
        }
        catch (AccountException error)
        {
            return new SignInResult(SignInOutcome.Refused, error.Message);
        }
    }

    public Task RemoveAsync() => accounts.RemoveAsync(site);
}
