using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.Core.Media;

/// <summary>ScreenScraper will not answer for now, for a reason the user can be told.</summary>
public sealed class ScreenScraperException(string message, bool refused = false) : Exception(message)
{
    /// <summary>True when it is the user's login that was turned down.</summary>
    public bool Refused { get; } = refused;
}

/// <summary>
/// Asks ScreenScraper for a table's pictures. The addresses it asks and the ones it is given carry both logins, so they are
/// never written down or shown: not in a log, not in a message, not in a file name.
/// </summary>
public sealed partial class ScreenScraper(HttpClient http, (string Id, string Password)? key = null)
{
    private const string Home = "https://www.screenscraper.fr/api2/";
    private const string VisualPinball = "198";
    private const int MostAtOnce = 16;

    /// <summary>Its playfields lie the other way round from everybody else's: they need half a turn.</summary>
    internal const string PlayfieldKind = "sstable";

    /// <summary>The machine's manual, among the things it has of a game.</summary>
    internal const string Manual = "Manual";

    /// <summary>Which edition of a manual is taken first. The rest follow in the order they come in.</summary>
    private static readonly string[] Regions = ["wor", "us", "uk", "eu"];

    private readonly (string Id, string Password) _key = key ?? ScreenScraperKey.Read();

    /// <summary>False in a build without the program's own login, which ScreenScraper would not answer.</summary>
    public bool IsAvailable => _key.Id.Length > 0 && _key.Password.Length > 0;

    /// <summary>
    /// Asks whether a user's login is right, and gives the number of requests the account may have running at once: one for
    /// most members, more for those who support the site. Throws <see cref="ScreenScraperException"/> when it is not, or when there is no answer.
    /// </summary>
    public async Task<int> CheckAsync(string username, string password, CancellationToken cancel = default)
    {
        using var answer = await AskAsync("ssuserInfos.php", username, password, "", cancel).ConfigureAwait(false);
        if (answer is null || Part(answer.RootElement, "response") is not { } response || Part(response, "ssuser") is not { } user)
        {
            throw new ScreenScraperException("ScreenScraper answered in a way VPX Studio doesn't understand. Try again later.");
        }

        return int.TryParse(Text(user, "maxthreads"), NumberStyles.None, CultureInfo.InvariantCulture, out var threads) ? Math.Clamp(threads, 1, MostAtOnce) : 1;
    }

    /// <summary>The pictures ScreenScraper has of a game, by the type they are for. Empty when it doesn't know the game.</summary>
    public async Task<IReadOnlyDictionary<string, MediaAsset>> FindAsync(CatalogGame game, string username, string password, CancellationToken cancel = default)
    {
        // Its search wants the words as it has them, without an edition or a subtitle, so the plain name is the second try.
        foreach (var name in new[] { game.Name, PlainName(game.Name) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var answer = await AskAsync("jeuRecherche.php", username, password, $"&systemeid={VisualPinball}&recherche={Uri.EscapeDataString(name)}", cancel).ConfigureAwait(false);
            if (answer is not null && Part(answer.RootElement, "response") is { } response && Best(Items(response, "jeux"), game, name) is { } best)
            {
                return PicturesOf(best);
            }
        }

        return new Dictionary<string, MediaAsset>();
    }

    [GeneratedRegex(@"\([^)]*\)|^\w{1,3}['’]s\s+|\s+[-–:]\s.*$", RegexOptions.CultureInvariant)]
    private static partial Regex Extras();

    [GeneratedRegex(@"^The\s+|\s+(Pro|Premium|LE|Limited Edition|Special Edition|Inc\.?)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Editions();

    internal static string PlainName(string name) => Editions().Replace(Extras().Replace(name, " ").Trim(), "").Trim() is { Length: > 2 } plain ? plain : name;

    private static Dictionary<string, MediaAsset> PicturesOf(JsonElement best)
    {
        var found = new Dictionary<string, MediaAsset>(StringComparer.Ordinal);

        // The round wheel is the one that looks like the wheels of other sources; the plain title does when there is none.
        var medias = Items(best, "medias").ToList();
        Take(TableArt.Wheel, "wheel-tarcisios", "wheel-steel", "wheel");
        Take(TableArt.Backglass, "ssfronton1-1");
        Take(TableArt.Playfield, PlayfieldKind);
        Take(Manual, "manuel");
        return found;

        void Take(string type, params string[] kinds)
        {
            foreach (var kind in kinds)
            {
                foreach (var media in medias.Where(one => Text(one, "type") == kind).OrderBy(one => kind == "manuel" && Array.IndexOf(Regions, Text(one, "region")) is >= 0 and var at ? at : Regions.Length))
                {
                    if (Text(media, "url") is { } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        found[type] = new MediaAsset(kind, url, Text(media, "md5"));
                        return;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The entry that is this game for sure, or null. A title alone is not enough: the same one can belong to a real machine
    /// and to an original table made years later.
    /// </summary>
    private static JsonElement? Best(IEnumerable<JsonElement> entries, CatalogGame game, string called)
    {
        var (name, words, maker) = (NameNormalizer.Normalize(called), NameNormalizer.Words(called), NameNormalizer.Normalize(game.Manufacturer));
        (JsonElement Entry, double Score)? best = null;
        foreach (var entry in entries)
        {
            var alike = Items(entry, "noms").Select(one => Text(one, "text")).OfType<string>()
                .Select(one => TableMatcher.Similarity(name, words, NameNormalizer.Normalize(one), NameNormalizer.Words(one)))
                .DefaultIfEmpty(0).Max();
            var entryMaker = Part(entry, "editeur") is { } by && Text(by, "text") is { } text ? NameNormalizer.Normalize(text) : "";
            var years = Items(entry, "dates").Select(one => Text(one, "text")).OfType<string>().Where(date => date.Length >= 4).Select(date => date[..4]).ToList();
            var sameMaker = maker.Length > 0 && entryMaker.Length > 0 && (entryMaker.Contains(maker, StringComparison.Ordinal) || maker.Contains(entryMaker, StringComparison.Ordinal));
            var sameYear = years.Contains(game.Year.ToString(CultureInfo.InvariantCulture));
            var saysNothing = entryMaker.Length == 0 && years.Count == 0;
            var score = alike + (sameMaker ? 0.1 : 0) + (sameYear ? 0.15 : 0);
            if (((alike >= 0.9 && (sameMaker || sameYear || saysNothing)) || (alike >= 0.6 && sameMaker && sameYear)) && (best is null || score > best.Value.Score))
            {
                best = (entry, score);
            }
        }

        return best?.Entry;
    }

    private async Task<JsonDocument?> AskAsync(string what, string username, string password, string more, CancellationToken cancel)
    {
        if (!IsAvailable)
        {
            throw new ScreenScraperException("This build of VPX Studio can't use ScreenScraper. There is nothing wrong with your login.");
        }

        string body;
        HttpStatusCode status;
        try
        {
            using var response = await PatientGet.SendAsync(http,
                $"{Home}{what}?devid={Uri.EscapeDataString(_key.Id)}&devpassword={Uri.EscapeDataString(_key.Password)}&softname=VPXStudio&output=json"
                + $"&ssid={Uri.EscapeDataString(username)}&sspassword={Uri.EscapeDataString(password)}{more}", cancel).ConfigureAwait(false);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new ScreenScraperException("ScreenScraper could not be reached. Try again later.");
        }

        if (status == HttpStatusCode.NotFound)
        {
            return null;
        }

        if ((int)status is < 200 or >= 300)
        {
            // It says why in French, in plain text. The two login errors differ in one word: whose login it is.
            bool Says(string word) => body.Contains(word, StringComparison.OrdinalIgnoreCase);
            throw (int)status switch
            {
                403 when Says("utilisateur") => new ScreenScraperException("ScreenScraper did not accept that member name and password.", refused: true),
                403 when Says("veloppeur") => new ScreenScraperException("ScreenScraper turned this build of VPX Studio down. There is nothing wrong with your login."),
                430 or 431 => new ScreenScraperException("You have used up what ScreenScraper lets you download in a day. Try again tomorrow."),
                429 => new ScreenScraperException("ScreenScraper is busy with another download on your account. Try again in a moment."),
                _ => new ScreenScraperException("ScreenScraper is closed at the moment. Try again later."),
            };
        }

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new ScreenScraperException("ScreenScraper answered in a way VPX Studio doesn't understand. Try again later.");
        }
    }

    private static JsonElement? Part(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var part) && part.ValueKind == JsonValueKind.Object ? part : null;

    private static IEnumerable<JsonElement> Items(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static string? Text(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
}

/// <summary>Asks for something again when a server says there are too many requests at the moment, as when another program is using the same account.</summary>
internal static class PatientGet
{
    private const int Tries = 4;

    /// <summary>How long to wait before the second try. It doubles with each one.</summary>
    internal static TimeSpan FirstWait { get; set; } = TimeSpan.FromSeconds(1.5);

    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, string address, CancellationToken cancel)
    {
        for (var (attempt, wait) = (1, FirstWait); ; attempt++, wait *= 2)
        {
            var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == Tries)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(wait, cancel).ConfigureAwait(false);
        }
    }
}

/// <summary>The user's ScreenScraper login: the name in the settings, the password in the system's store.</summary>
public sealed class ScreenScraperAccount(ScreenScraper scraper, SettingsStore settings, ISecretStore secrets) : ILogin
{
    private const string Key = "screenscraper";

    public string Name => "ScreenScraper";
    public string Address => "screenscraper.fr";
    public string? Note => "This one is optional. VPX Studio uses it to get manuals, and pictures of your tables that its usual source doesn't have.";
    public bool IsAvailable => scraper.IsAvailable;
    public string? Username => settings.Read(current => current.Usernames.GetValueOrDefault(Key));
    public bool IsSignedIn { get; private set; }

    public async Task<SignInResult> SaveAndSignInAsync(string username, string password)
    {
        username = username.Trim();
        if (username.Length == 0 || password.Length == 0)
        {
            return new SignInResult(SignInOutcome.Refused, "Enter both your member name and your password.");
        }

        var result = await TryAsync(username, password).ConfigureAwait(false);
        if (result.Ok)
        {
            if (Username is { } previous && previous != username)
            {
                await secrets.DeleteAsync(Key, previous).ConfigureAwait(false);
            }

            settings.Update(current => current.Usernames[Key] = username);
            await secrets.SaveAsync(Key, username, password).ConfigureAwait(false);
        }

        return result;
    }

    public async Task<SignInResult> CheckAsync() => await LoginAsync().ConfigureAwait(false) is var (username, password)
        ? await TryAsync(username, password).ConfigureAwait(false)
        : new SignInResult(SignInOutcome.Refused, "Type your password again: it was not kept.");

    public async Task RemoveAsync()
    {
        if (Username is { } username)
        {
            await secrets.DeleteAsync(Key, username).ConfigureAwait(false);
        }

        settings.Update(current => current.Usernames.Remove(Key));
        IsSignedIn = false;
    }

    /// <summary>The pictures ScreenScraper has of a game. Empty without a login: it is only asked for those who have one.</summary>
    public async Task<IReadOnlyDictionary<string, MediaAsset>> FindAsync(CatalogGame game, CancellationToken cancel = default) =>
        IsAvailable && await LoginAsync().ConfigureAwait(false) is var (username, password)
            ? await scraper.FindAsync(game, username, password, cancel).ConfigureAwait(false)
            : new Dictionary<string, MediaAsset>();

    /// <summary>
    /// How many requests the account may have running at once, asked anew each time because it changes with the membership.
    /// Zero without a login.
    /// </summary>
    public async Task<int> AllowedAtOnceAsync(CancellationToken cancel = default) =>
        IsAvailable && await LoginAsync().ConfigureAwait(false) is var (username, password)
            ? await scraper.CheckAsync(username, password, cancel).ConfigureAwait(false)
            : 0;

    private async Task<(string Username, string Password)?> LoginAsync() =>
        Username is { } username && await secrets.LoadAsync(Key, username).ConfigureAwait(false) is { } password ? (username, password) : null;

    private async Task<SignInResult> TryAsync(string username, string password)
    {
        IsSignedIn = false;
        try
        {
            var atOnce = await scraper.CheckAsync(username, password).ConfigureAwait(false);
            IsSignedIn = true;
            return new SignInResult(SignInOutcome.SignedIn, atOnce > 1 ? $"Your account can download {atOnce} things at once, and VPX Studio will." : null);
        }
        catch (ScreenScraperException error)
        {
            return new SignInResult(error.Refused ? SignInOutcome.Refused : SignInOutcome.Failed, error.Message);
        }
    }
}
