using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace VpxStudio.Core.Online;

/// <summary>A place a player can pick: a city, a state, or a whole country.</summary>
public sealed record OnlinePlace(long Id, string? City, string? State, string Country)
{
    /// <summary>The place in full, such as "Springfield, Illinois, United States".</summary>
    public string Name => string.Join(", ", new[] { City, State, CountryName }.Where(part => !string.IsNullOrEmpty(part)));

    private string CountryName
    {
        get
        {
            try
            {
                return new RegionInfo(Country).EnglishName;
            }
            catch (ArgumentException)
            {
                return Country;
            }
        }
    }
}

/// <summary>The player as the server knows them. The initials are null until some were picked, or when they are no longer allowed.</summary>
public sealed record OnlinePlayer(long Player, string? Initials, int? Avatar, OnlinePlace? Place, string Code);

/// <summary>A sign-in that was started: the page to open, the code it shows, and the secret that fetches the result.</summary>
public sealed record OnlineSignIn(string Secret, string Code, Uri Url, int Seconds);

/// <summary>What the server answered when it did not do what was asked, in words for the player.</summary>
public sealed class OnlineException(string message, string code = "", Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
    public bool IsSignedOut => Code == "signed-out";

    /// <summary>True when trying again later can help.</summary>
    public bool IsPassing => Code is "wait" or "unreachable" or "failed" or "full-today";
}

/// <summary>Talks to the server that keeps the online scores.</summary>
public sealed class OnlineServer(HttpClient http, Uri? address = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Uri _address = address ?? new Uri("https://pinball.emutastic.com/");

    public async Task<OnlineSignIn> StartSignInAsync(CancellationToken cancel = default)
    {
        var started = await SendAsync<OnlineSignIn>(HttpMethod.Post, "v1/signin", null, null, cancel).ConfigureAwait(false);

        // Only a page of the server itself is ever opened in the browser.
        return started.Url is { } url && url.Scheme == _address.Scheme && url.Authority == _address.Authority && started.Secret is { Length: > 0 }
            ? started
            : throw Unreadable();
    }

    /// <summary>The player's key once they have signed in on the page, or null while they have not.</summary>
    public async Task<string?> CollectAsync(string secret, CancellationToken cancel = default) =>
        (await SendAsync<Collected>(HttpMethod.Post, "v1/signin/collect", null, new { secret }, cancel).ConfigureAwait(false)).Token;

    public Task<OnlinePlayer> MeAsync(string token, CancellationToken cancel = default) => SendAsync<OnlinePlayer>(HttpMethod.Get, "v1/me", token, null, cancel);

    public Task<OnlinePlayer> ChangeAsync(string token, string initials, int? avatar, long? place, CancellationToken cancel = default) =>
        SendAsync<OnlinePlayer>(HttpMethod.Patch, "v1/me", token, new { initials, avatar, place }, cancel);

    public Task SignOutAsync(string token, CancellationToken cancel = default) => SendAsync<JsonElement>(HttpMethod.Post, "v1/signout", token, null, cancel);

    public Task DeleteAsync(string token, CancellationToken cancel = default) => SendAsync<JsonElement>(HttpMethod.Delete, "v1/me", token, null, cancel);

    /// <summary>The places that start with what was typed, the largest first.</summary>
    public async Task<IReadOnlyList<OnlinePlace>> PlacesAsync(string text, CancellationToken cancel = default) =>
        (await SendAsync<Found>(HttpMethod.Get, "v1/places?q=" + Uri.EscapeDataString(text), null, null, cancel).ConfigureAwait(false)).Places ?? [];

    private async Task<T> SendAsync<T>(HttpMethod method, string path, string? token, object? body, CancellationToken cancel)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        patience.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(_address, path));
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: Json);
            }

            using var answer = await http.SendAsync(request, patience.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode)
            {
                throw await RefusalAsync(answer, patience.Token).ConfigureAwait(false);
            }

            return await answer.Content.ReadFromJsonAsync<T>(Json, patience.Token).ConfigureAwait(false) ?? throw Unreadable();
        }
        catch (Exception error) when (error is HttpRequestException or IOException || (error is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new OnlineException("The server can't be reached. Check your internet connection and try again.", "unreachable", error);
        }
        catch (JsonException error)
        {
            throw Unreadable(error);
        }
    }

    private static async Task<OnlineException> RefusalAsync(HttpResponseMessage answer, CancellationToken cancel)
    {
        try
        {
            if (await answer.Content.ReadFromJsonAsync<Refusal>(Json, cancel).ConfigureAwait(false) is { Message.Length: > 0 } refusal)
            {
                return new OnlineException(refusal.Message, refusal.Code ?? "");
            }
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
        }

        return answer.StatusCode == HttpStatusCode.TooManyRequests
            ? new OnlineException("Too many requests. Try again in a minute.", "wait")
            : new OnlineException("Something went wrong on the server. Try again later.", "failed");
    }

    private static OnlineException Unreadable(Exception? inner = null) => new("The server's answer could not be read. There may be a newer version of VPX Studio.", "unreadable", inner);

    private sealed record Collected(bool Done, string? Token);

    private sealed record Found(IReadOnlyList<OnlinePlace>? Places);

    private sealed record Refusal(string? Code, string? Message);
}
