using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;

namespace VpxStudio.App.Tests;

public sealed class OnlineWindowTests
{
    /// <summary>Stands in for the server: it keeps one player and answers the way the real one does.</summary>
    private sealed class StandInServer
    {
        private const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        public JsonObject Player { get; } = new() { ["player"] = 7, ["initials"] = null, ["avatar"] = null, ["place"] = null, ["code"] = "ABCD2345", ["unlocks"] = new JsonArray() };
        public string Page { get; set; } = "https://pinball.emutastic.com/signin?t=ticket";
        public int Seconds { get; set; } = 900;
        public bool HasSignedIn { get; set; }
        public int PlaceSearches { get; private set; }
        public bool IsKnown { get; set; } = true;
        public bool IsDown { get; set; }
        public List<string> Asked { get; } = [];
        public JsonNode? Changed { get; private set; }

        public async Task<HttpResponseMessage?> AnswerAsync(HttpRequestMessage request)
        {
            if (request.RequestUri!.Host != "pinball.emutastic.com")
            {
                return null;
            }

            if (IsDown)
            {
                throw new HttpRequestException("down");
            }

            var what = $"{request.Method} {request.RequestUri.AbsolutePath}";
            lock (Asked)
            {
                Asked.Add(what);
            }

            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync());
            switch (what)
            {
                case "POST /v1/signin":
                    return Said(new JsonObject { ["secret"] = "secret", ["code"] = "WXYZ-2345", ["url"] = Page, ["seconds"] = Seconds });
                case "POST /v1/signin/collect":
                    return HasSignedIn ? Said(new JsonObject { ["done"] = true, ["token"] = Token }) : Said(new JsonObject { ["done"] = false }, HttpStatusCode.Accepted);
                case "GET /v1/places":
                    PlaceSearches++;
                    return Said(new JsonObject
                    {
                        ["places"] = request.RequestUri.Query.Contains("spring", StringComparison.OrdinalIgnoreCase)
                            ? new JsonArray(Place(2, "Springfield", "Missouri", "US"), Place(1, "Springfield", "Illinois", "US"))
                            : [],
                    });
            }

            if (!IsKnown || request.Headers.Authorization?.ToString() != "Bearer " + Token)
            {
                return Said(new JsonObject { ["code"] = "signed-out", ["message"] = "You are signed out. Sign in again to go on." }, HttpStatusCode.Unauthorized);
            }

            switch (what)
            {
                case "PATCH /v1/me":
                    if ((string?)body!["initials"] == "BAD")
                    {
                        return Said(new JsonObject { ["code"] = "initials", ["message"] = "Please pick other initials." }, HttpStatusCode.UnprocessableEntity);
                    }

                    Changed = body.DeepClone();
                    Player["initials"] = body["initials"]!.DeepClone();
                    Player["avatar"] = body["avatar"]?.DeepClone();
                    Player["place"] = body["place"] is null ? null : Place(1, "Springfield", "Illinois", "US");
                    return Said(Player.DeepClone());
                case "GET /v1/me":
                    return Said(Player.DeepClone());
                default:
                    IsKnown = false;
                    return Said(new JsonObject { ["done"] = true });
            }
        }

        private static JsonObject Place(int id, string city, string state, string country) => new() { ["id"] = id, ["city"] = city, ["state"] = state, ["country"] = country };

        private static HttpResponseMessage Said(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(body) };
    }

    private static (Rig Rig, StandInServer Server, OnlineWindow Window, OnlineViewModel Model, List<Uri> Opened) Open(Action<StandInServer>? prepare = null)
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        var server = new StandInServer();
        prepare?.Invoke(server);
        rig.Host.AnswerRequest = server.AnswerAsync;
        rig.Services.Online.Interval = TimeSpan.FromMilliseconds(30);
        var opened = new List<Uri>();
        rig.Services.OpenLink = uri =>
        {
            opened.Add(uri);
            return Task.CompletedTask;
        };
        var (window, model) = OpenWindow(rig);
        return (rig, server, window, model, opened);
    }

    private static (OnlineWindow Window, OnlineViewModel Model) OpenWindow(Rig rig)
    {
        var model = new OnlineViewModel(rig.Services) { TypingPause = TimeSpan.FromMilliseconds(20) };
        _ = model.LoadAsync();
        var window = Ui.Show(new OnlineWindow { DataContext = model });
        Assert.True(Ui.PumpUntil(() => model.Step != OnlineStep.Loading));
        return (window, model);
    }

    private static T Named<T>(Window window, string name)
        where T : Control => window.FindControl<T>(name)!;

    private static string? Status(OnlineWindow window) => Named<TextBlock>(window, "StatusText") is { IsEffectivelyVisible: true } text ? text.Text : null;

    private static void Type(Window window, TextBox box, string text)
    {
        box.BringIntoView();
        box.Focus();
        box.SelectAll();
        foreach (var letter in text)
        {
            window.KeyTextInput(letter.ToString());
            Ui.Pump(0.02);
        }
    }

    private static void SignIn(StandInServer server, OnlineWindow window, OnlineViewModel model)
    {
        server.HasSignedIn = true;
        Ui.Click(window, Named<Button>(window, "SignInButton"));
        Assert.True(Ui.PumpUntil(() => model.IsProfile), Status(window));
    }

    [Fact]
    public Task SigningInShowsTheCodeOfThePageAndThenAsksForInitials() => Ui.Run(() =>
    {
        var (rig, server, window, model, opened) = Open();
        using var _ = rig;
        Assert.True(Named<StackPanel>(window, "SignedOutPart").IsVisible);
        Assert.Empty(server.Asked);
        MachineSettingsWindowTests.Picture(window, "online-signed-out");

        Ui.Click(window, Named<Button>(window, "SignInButton"));
        Assert.True(Ui.PumpUntil(() => model.IsWaiting));
        Assert.Equal("WXYZ-2345", Named<SelectableTextBlock>(window, "SignInCode").Text);
        Assert.Equal([new Uri(server.Page)], opened);
        MachineSettingsWindowTests.Picture(window, "online-waiting");

        // The page can be opened once more, for whoever closed it.
        Ui.Click(window, Named<Button>(window, "OpenPageButton"));
        Assert.Equal(2, opened.Count);

        server.HasSignedIn = true;
        Assert.True(Ui.PumpUntil(() => model.IsProfile));
        Assert.True(Named<TextBlock>(window, "Welcome").IsVisible);
        Assert.False(Named<Button>(window, "SaveButton").IsEffectivelyEnabled);
        Assert.Equal("ABCD-2345", Named<SelectableTextBlock>(window, "FriendCode").Text);

        // The key is not in the settings, where anyone could read it.
        Assert.Contains("\"onlineSignedIn\": true", File.ReadAllText(rig.SettingsFile), StringComparison.Ordinal);
        Assert.DoesNotContain("0123456789abcdef", File.ReadAllText(rig.SettingsFile), StringComparison.Ordinal);
    });

    [Fact]
    public Task InitialsPictureAndPlaceAreSavedAndTheMainWindowShowsTheInitials() => Ui.Run(() =>
    {
        var (rig, server, window, model, _) = Open();
        using var __ = rig;
        var main = rig.OpenMain();
        var online = main.FindControl<Button>("OnlineButton")!;
        Assert.Equal("Sign in", online.Content);
        SignIn(server, window, model);
        Assert.Equal("Profile", online.Content);

        // Only three letters fit, and they become capitals. Anything else is left out.
        var initials = Named<TextBox>(window, "InitialsBox");
        Type(window, initials, "a1");
        Assert.Equal("A", initials.Text);
        Assert.False(Named<Button>(window, "SaveButton").IsEffectivelyEnabled);
        Type(window, initials, "a1-bäcd");
        Assert.Equal("ABC", initials.Text);

        Ui.Click(window, Named<ItemsControl>(window, "DrawingChoices").Shown<Button>("avatar")[3]);
        Ui.Click(window, Named<ItemsControl>(window, "ColorChoices").Shown<Button>("avatar")[5]);
        Assert.Equal(AvatarView.Number(3, 5), Named<AvatarView>(window, "Picture").Avatar);

        Type(window, Named<TextBox>(window, "PlaceBox"), "Springfield");
        Assert.True(Ui.PumpUntil(() => model.Places is { Count: 2 }));
        MachineSettingsWindowTests.Picture(window, "online-places");

        // Typing on without a different answer leaves the list alone, even for somebody who is just clicking it.
        var listed = model.Places;
        var asked = server.PlaceSearches;
        model.PlaceQuery = "Springfield ill";
        Assert.True(Ui.PumpUntil(() => server.PlaceSearches > asked));
        Ui.Pump(0.3);
        Assert.Same(listed, model.Places);
        Ui.Click(window, Named<ItemsControl>(window, "PlaceChoices").Shown<Button>("place")[1]);
        Assert.Equal("Springfield, Illinois, United States", Named<TextBlock>(window, "PlaceName").Text);
        Assert.Null(model.Places);

        Ui.Click(window, Named<Button>(window, "SaveButton"));
        Assert.True(Ui.PumpUntil(() => Status(window) == "Saved."), Status(window));
        Assert.Equal("""{"initials":"ABC","avatar":53,"place":1}""", server.Changed!.ToJsonString());
        Assert.False(Named<Button>(window, "SaveButton").IsEffectivelyEnabled);
        Assert.False(Named<TextBlock>(window, "Welcome").IsVisible);
        Assert.Equal("ABC", online.Content);
        MachineSettingsWindowTests.Picture(window, "online-profile");
        MachineSettingsWindowTests.Picture(main, "online-main");

        // All of it is there when the window is opened again, and a place can be taken off.
        window.Close();
        var (again, second) = OpenWindow(rig);
        Assert.Equal(("ABC", 53, "Springfield, Illinois, United States"), (second.Initials, second.Avatar, second.PlaceName));
        Ui.Click(again, Named<Button>(again, "RemovePlaceButton"));
        Ui.Click(again, Named<Button>(again, "SaveButton"));
        Assert.True(Ui.PumpUntil(() => Status(again) == "Saved."), Status(again));
        Assert.Null(server.Changed!["place"]);
        Assert.False(second.HasPlace);
    });

    [Fact]
    public Task WhatTheServerRefusesIsSaidInItsWordsAndNothingTypedIsLost() => Ui.Run(() =>
    {
        var (rig, server, window, model, _) = Open();
        using var __ = rig;
        SignIn(server, window, model);
        Type(window, Named<TextBox>(window, "InitialsBox"), "bad");
        Ui.Click(window, Named<Button>(window, "SaveButton"));
        Assert.True(Ui.PumpUntil(() => Status(window) == "Please pick other initials."), Status(window));
        Assert.Contains("error", Named<TextBlock>(window, "StatusText").Classes);
        Assert.Equal("BAD", model.Initials);

        Type(window, Named<TextBox>(window, "PlaceBox"), "nowhere");
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>(window, "NoPlaces").IsEffectivelyVisible));
    });

    [Fact]
    public Task ASignInCanBeCanceledAndRunsOutByItself() => Ui.Run(() =>
    {
        var (rig, server, window, model, _) = Open();
        using var __ = rig;
        Ui.Click(window, Named<Button>(window, "SignInButton"));
        Assert.True(Ui.PumpUntil(() => model.IsWaiting));
        Ui.Click(window, Named<Button>(window, "CancelButton"));
        Assert.True(Ui.PumpUntil(() => model.IsSignedOut));
        Assert.Null(Status(window));

        server.Seconds = 0;
        Assert.True(Ui.PumpUntil(() => Named<Button>(window, "SignInButton").IsEffectivelyEnabled));
        Ui.Click(window, Named<Button>(window, "SignInButton"));
        Assert.True(Ui.PumpUntil(() => Status(window) == "The sign-in ran out of time. Try again when you are ready."), Status(window));
        Assert.True(model.IsSignedOut);

        // Closing the window stops the waiting too.
        server.Seconds = 900;
        Ui.Click(window, Named<Button>(window, "SignInButton"));
        Assert.True(Ui.PumpUntil(() => model.IsWaiting));
        window.Close();
        Assert.True(Ui.PumpUntil(() => !model.IsBusy));
        Assert.False(rig.Services.Online.IsSignedIn);
    });

    [Fact]
    public Task APageOfAnotherSiteIsNeverOpened() => Ui.Run(() =>
    {
        foreach (var page in new[] { "https://example.com/signin", "http://pinball.emutastic.com/signin", "file:///etc/passwd" })
        {
            var (rig, _, window, model, opened) = Open(server => server.Page = page);
            using var __ = rig;
            Ui.Click(window, Named<Button>(window, "SignInButton"));
            Assert.True(Ui.PumpUntil(() => Status(window) is not null));
            Assert.StartsWith("The server's answer could not be read.", Status(window));
            Assert.Empty(opened);
            Assert.True(model.IsSignedOut);
            window.Close();
        }
    });

    [Fact]
    public Task AnAccountIsDeletedOnlyAfterAskingAndSigningOutKeepsIt() => Ui.Run(() =>
    {
        var (rig, server, window, model, _) = Open();
        using var __ = rig;
        SignIn(server, window, model);
        Assert.False(Named<Button>(window, "DeleteButton").IsEffectivelyVisible);
        Ui.Click(window, Named<Button>(window, "AskToDeleteButton"));
        MachineSettingsWindowTests.Picture(window, "online-delete");
        Assert.DoesNotContain("DELETE /v1/me", server.Asked);
        Ui.Click(window, Named<Button>(window, "DeleteButton"));
        Assert.True(Ui.PumpUntil(() => Status(window) == "Your online account and everything in it has been deleted."), Status(window));
        Assert.Contains("DELETE /v1/me", server.Asked);
        Assert.False(rig.Services.Online.IsSignedIn);

        server.IsKnown = true;
        SignIn(server, window, model);

        // Signing out works without a connection as well.
        server.IsDown = true;
        Ui.Click(window, Named<Button>(window, "SignOutButton"));
        Assert.True(Ui.PumpUntil(() => model.IsSignedOut && Status(window) == "You are signed out. Your account and your scores are still there."), Status(window));
        Assert.Single(server.Asked, "DELETE /v1/me");
    });

    [Fact]
    public Task WithoutAConnectionItCanBeTriedAgainAndAnOldKeyLeadsBackToSigningIn() => Ui.Run(() =>
    {
        var (rig, server, window, model, _) = Open();
        using var __ = rig;
        SignIn(server, window, model);
        window.Close();

        server.IsDown = true;
        var (again, second) = OpenWindow(rig);
        Assert.True(second.IsUnreachable);
        Assert.StartsWith("The server can't be reached.", Status(again));
        Assert.True(rig.Services.Online.IsSignedIn);
        server.IsDown = false;
        Ui.Click(again, Named<Button>(again, "RetryButton"));
        Assert.True(Ui.PumpUntil(() => second.IsProfile));
        again.Close();

        server.IsKnown = false;
        var (last, third) = OpenWindow(rig);
        Assert.True(third.IsSignedOut);
        Assert.Equal("You are signed out. Sign in again to go on.", Status(last));
        Assert.False(rig.Services.Online.IsSignedIn);
    });

    [Fact]
    public void EveryPictureHasANumberOfItsOwnAndAnUnknownOneIsLeftOut()
    {
        var all = Enumerable.Range(0, AvatarView.DrawingNames.Count).SelectMany(drawing => Enumerable.Range(0, AvatarView.Colors.Count).Select(color => AvatarView.Number(drawing, color))).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, number => Assert.InRange(number, 0, 1023));
        Assert.Equal((3, 5), AvatarView.Parts(53));
        Assert.Null(AvatarView.Parts(null));
        Assert.Null(AvatarView.Parts(-1));
        Assert.Null(AvatarView.Parts(1023));
    }
}
