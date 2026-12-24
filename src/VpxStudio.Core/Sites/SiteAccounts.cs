using VpxStudio.Core.Settings;

namespace VpxStudio.Core.Sites;

/// <summary>Why a site could not be used for a download, in a form the window can act on.</summary>
public enum AccountProblem
{
    /// <summary>No login has been saved for the site.</summary>
    NoLogin,

    /// <summary>The site turned the saved login down.</summary>
    Refused,
    BrowserCheck,
    Unreachable,
}

public sealed class AccountException(AccountProblem problem, SiteInfo site, string message) : Exception(message)
{
    public AccountProblem Problem { get; } = problem;
    public SiteInfo Site { get; } = site;
}

/// <summary>The user's logins for the sites: the names in the settings, the passwords in the system's store, one visit per site.</summary>
public sealed class SiteAccounts : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly Func<SiteInfo, HttpMessageHandler?> _handlers;
    private readonly string? _logFolder;
    private readonly Dictionary<SiteId, SiteSession> _sessions = [];
    private readonly Dictionary<SiteId, SemaphoreSlim> _gates = KnownSites.All.ToDictionary(site => site.Id, _ => new SemaphoreSlim(1));

    public SiteAccounts(SettingsStore settings, ISecretStore secrets, Func<SiteInfo, HttpMessageHandler?>? handlers = null, string? logFolder = null)
    {
        _settings = settings;
        Secrets = secrets;
        _handlers = handlers ?? (_ => null);
        _logFolder = logFolder;
    }

    public ISecretStore Secrets { get; }

    public string? Username(SiteInfo site) => _settings.Read(settings => settings.Usernames.GetValueOrDefault(site.Key));

    public bool IsSignedIn(SiteInfo site)
    {
        lock (_sessions)
        {
            return _sessions.TryGetValue(site.Id, out var session) && session.IsSignedIn;
        }
    }

    /// <summary>Tries a login, and keeps it when the site accepts it.</summary>
    public async Task<SignInResult> SaveAndSignInAsync(SiteInfo site, string username, string password, CancellationToken cancel = default)
    {
        username = username.Trim();
        if (username.Length == 0 || password.Length == 0)
        {
            return new SignInResult(SignInOutcome.Refused, "Enter both your member name and your password.");
        }

        await _gates[site.Id].WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var result = await Fresh(site).SignInAsync(username, password, cancel).ConfigureAwait(false);
            if (result.Ok)
            {
                if (Username(site) is { } previous && previous != username)
                {
                    await Secrets.DeleteAsync(site.Key, previous, cancel).ConfigureAwait(false);
                }

                _settings.Update(settings => settings.Usernames[site.Key] = username);
                await Secrets.SaveAsync(site.Key, username, password, cancel).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            _gates[site.Id].Release();
        }
    }

    /// <summary>Forgets a site's login: the name, the password and the visit.</summary>
    public async Task RemoveAsync(SiteInfo site, CancellationToken cancel = default)
    {
        await _gates[site.Id].WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (Username(site) is { } username)
            {
                await Secrets.DeleteAsync(site.Key, username, cancel).ConfigureAwait(false);
            }

            _settings.Update(settings => settings.Usernames.Remove(site.Key));
            Fresh(site);
        }
        finally
        {
            _gates[site.Id].Release();
        }
    }

    /// <summary>A visit to the site that is signed in, signing in with the saved login when needed.</summary>
    public async Task<SiteSession> SignedInAsync(SiteInfo site, bool again = false, CancellationToken cancel = default)
    {
        await _gates[site.Id].WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var session = Current(site);
            if (session.IsSignedIn && !again)
            {
                return session;
            }

            var username = Username(site);
            var password = username is null ? null : await Secrets.LoadAsync(site.Key, username, cancel).ConfigureAwait(false);
            if (username is null || password is null)
            {
                throw new AccountException(AccountProblem.NoLogin, site, $"Add your {site.Name} login to download from it.");
            }

            var result = await session.SignInAsync(username, password, cancel).ConfigureAwait(false);
            return result.Outcome switch
            {
                SignInOutcome.SignedIn => session,
                SignInOutcome.Refused => throw new AccountException(AccountProblem.Refused, site, result.Message ?? $"{site.Name} did not accept your login."),
                SignInOutcome.BrowserCheck => throw new AccountException(AccountProblem.BrowserCheck, site, result.Message!),
                _ => throw new AccountException(AccountProblem.Unreachable, site, result.Message ?? $"{site.Name} could not be reached."),
            };
        }
        finally
        {
            _gates[site.Id].Release();
        }
    }

    /// <summary>True when the site answers a page with a bot check, which no login gets past.</summary>
    public Task<bool> AsksForBrowserCheckAsync(SiteInfo site, Uri page, CancellationToken cancel = default) =>
        Current(site).AsksForBrowserCheckAsync(page, cancel);

    public void Dispose()
    {
        lock (_sessions)
        {
            foreach (var session in _sessions.Values)
            {
                session.Dispose();
            }

            _sessions.Clear();
        }
    }

    private SiteSession Current(SiteInfo site)
    {
        lock (_sessions)
        {
            return _sessions.TryGetValue(site.Id, out var session) ? session : _sessions[site.Id] = new SiteSession(site, _handlers(site), _logFolder);
        }
    }

    /// <summary>A new visit with no cookies from the last one.</summary>
    private SiteSession Fresh(SiteInfo site)
    {
        lock (_sessions)
        {
            if (_sessions.Remove(site.Id, out var old))
            {
                old.Dispose();
            }

            return _sessions[site.Id] = new SiteSession(site, _handlers(site), _logFolder);
        }
    }
}
