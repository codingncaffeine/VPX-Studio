using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using SkiaSharp;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Online;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class FriendsWindowTests
{
    private const string TableName = "Sample Table 0003 (Eastwick 1973)";

    /// <summary>Stands in for the server: the friends, everyone's scores, and what is sent.</summary>
    private sealed class StandInServer
    {
        private const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private readonly List<string> _followed = [];

        public bool IsDown { get; set; }
        public string? RefusesWith { get; set; }
        public string? Wants { get; set; }
        public List<JsonNode> Results { get; } = [];
        public List<int> Recordings { get; } = [];
        public int Begun { get; private set; }

        /// <summary>By game: the player's number and score.</summary>
        public Dictionary<string, (int Player, long Score)[]> Scores { get; } = [];

        /// <summary>The board of the one table there is, by period. Null for a table without one.</summary>
        public Dictionary<string, (int Player, string Initials, int Avatar, long Score)[]>? Board { get; set; } = [];

        /// <summary>Where the player stands on it, as the server says it.</summary>
        public JsonObject? Standing { get; set; }
        public List<string> BoardsAsked { get; } = [];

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
            if (what == "PUT /v1/recordings/file-3")
            {
                Recordings.Add((await request.Content!.ReadAsByteArrayAsync()).Length);
                return Said(new JsonObject { ["kept"] = true });
            }

            if (request.RequestUri.AbsolutePath.StartsWith("/v1/tables/file-3", StringComparison.Ordinal))
            {
                if (Board is null)
                {
                    return Said(new JsonObject { ["code"] = "unknown-table", ["message"] = "?" }, HttpStatusCode.NotFound);
                }

                var query = request.RequestUri.Query;
                BoardsAsked.Add(request.RequestUri.AbsolutePath["/v1/tables/file-3".Length..] + Uri.UnescapeDataString(query));
                if (request.RequestUri.AbsolutePath.EndsWith("/me", StringComparison.Ordinal))
                {
                    return Said(new JsonObject { ["places"] = Standing?.DeepClone() ?? new JsonObject { ["all"] = null } });
                }

                var rows = Board.GetValueOrDefault(query.Contains("period=week", StringComparison.Ordinal) ? "week" : "all") ?? [];
                rows = request.RequestUri.AbsolutePath.EndsWith("/friends", StringComparison.Ordinal) ? [.. rows.Where(row => row.Player is 1 or 2)] : rows;
                return Said(new JsonObject { ["scores"] = new JsonArray([.. rows.Select(row => new JsonObject { ["player"] = row.Player, ["initials"] = row.Initials, ["avatar"] = row.Avatar, ["score"] = row.Score, ["at"] = 1767225600, ["city"] = "Springfield", ["country"] = "US" })]) });
            }

            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync());
            lock (_followed)
            {
                switch (what)
                {
                    case "POST /v1/signin":
                        return Said(new JsonObject { ["secret"] = "secret", ["code"] = "WXYZ-2345", ["url"] = "https://pinball.emutastic.com/signin?t=ticket", ["seconds"] = 900 });
                    case "POST /v1/signin/collect":
                        return Said(new JsonObject { ["done"] = true, ["token"] = Token });
                    case "GET /v1/me":
                        return Said(new JsonObject { ["player"] = 1, ["initials"] = "OWN", ["avatar"] = 1112, ["place"] = null, ["code"] = "ABCD2345" });
                    case "GET /v1/friends/scores":
                        return Said(new JsonObject
                        {
                            ["player"] = 1,
                            ["friends"] = new JsonArray([.. _followed.Select(code => code == "TWOTWO22" ? Friend(2, "TWO", 1030) : Friend(3, "TRE", 1553))]),
                            ["games"] = new JsonArray([.. Scores.Select(game => new JsonObject
                            {
                                ["game"] = game.Key,
                                ["scores"] = new JsonArray([.. game.Value.Select(one => new JsonObject { ["player"] = one.Player, ["score"] = one.Score, ["at"] = 1 })]),
                            })]),
                        });
                    case "POST /v1/friends":
                        var code = ((string)body!["code"]!).ToUpperInvariant().Replace("-", "", StringComparison.Ordinal);
                        if (code is not ("TWOTWO22" or "TRETRE33"))
                        {
                            return Said(new JsonObject { ["code"] = "unknown-player", ["message"] = "Nobody has this friend code." }, HttpStatusCode.NotFound);
                        }

                        _followed.Add(code);
                        return Said(new JsonObject { ["friends"] = new JsonArray() });
                    case "DELETE /v1/friends/2":
                        _followed.Remove("TWOTWO22");
                        return Said(new JsonObject { ["friends"] = new JsonArray() });
                    case "POST /v1/games":
                        Assert.Equal("file-3", (string?)body!["table"]);
                        return Said(new JsonObject { ["ticket"] = $"ticket-{++Begun}" });
                    case "POST /v1/results":
                        if (RefusesWith is { } refusal)
                        {
                            return Said(new JsonObject { ["code"] = refusal, ["message"] = "That can't be." }, HttpStatusCode.UnprocessableEntity);
                        }

                        Results.Add(body!);
                        var answer = new JsonObject { ["score"] = new JsonObject { ["counted"] = true, ["places"] = new JsonObject { ["all"] = new JsonObject { ["score"] = 5, ["at"] = 1, ["place"] = 4 }, ["month"] = null } } };
                        if (Wants is { } wanted)
                        {
                            answer["wants"] = wanted;
                        }

                        return Said(answer);
                }
            }

            return Said(new JsonObject { ["code"] = "not-found", ["message"] = what }, HttpStatusCode.NotFound);
        }

        private static JsonObject Friend(int player, string initials, int avatar) => new() { ["player"] = player, ["initials"] = initials, ["avatar"] = avatar, ["city"] = "Springfield", ["state"] = "Illinois", ["country"] = "US" };

        private static HttpResponseMessage Said(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(body) };
    }

    private static (Rig Rig, StandInServer Server, MainWindow Window, MainViewModel Model) Open()
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var server = new StandInServer();
        rig.Host.AnswerRequest = server.AnswerAsync;
        rig.Services.Online.Interval = TimeSpan.FromMilliseconds(10);
        rig.Services.OpenLink = _ => Task.CompletedTask;
        var window = rig.OpenMain();
        return (rig, server, window, (MainViewModel)window.DataContext!);
    }

    private static void SignIn(Rig rig) => Ui.Wait(Task.Run(async () =>
    {
        var started = await rig.Services.Online.Server.StartSignInAsync();
        Assert.True(await rig.Services.Online.FinishSignInAsync(started, CancellationToken.None));
        await rig.Services.Online.LoadAsync();
    }));

    private static byte[] Painted(SKColor color, int width = 160, int height = 60)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// <summary>A table that was installed by the app, with a logo and a machine. Each play leaves the next of these behind.</summary>
    private static void AddMachine(Rig rig, MainViewModel model, bool isKnown, params byte[][] left)
    {
        var table = rig.AddTable("third", TableName + ".vpx", StandInMachine.Script());
        StandInMachine.WriteMaps(rig.Program);
        var folder = Path.GetDirectoryName(table)!;
        var memory = Path.Combine(folder, "pinmame", "nvram", StandInMachine.Rom + ".nv");
        Directory.CreateDirectory(Path.GetDirectoryName(memory)!);
        File.WriteAllBytes(memory, StandInMachine.Memory());
        Directory.CreateDirectory(Path.Combine(folder, "medias"));
        File.WriteAllBytes(Path.Combine(folder, "medias", $"(Wheel) {TableName}.png"), Painted(SKColors.DeepSkyBlue));
        if (isKnown)
        {
            File.WriteAllText(Path.ChangeExtension(table, ".info"), $$"""{ "VPXStudio": { "{{TableName}}.vpx": { "Id": "file-3", "Version": "1.0" } } }""");
        }

        var plays = new Queue<byte[]>(left);
        rig.Services.PlayTable = (_, _, _, _) =>
        {
            File.WriteAllBytes(memory, plays.Dequeue());
            return Task.FromResult(0);
        };
        Ui.Wait(model.RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => model.Collection is { Games.Count: >= 1 }));
    }

    private static string? Online(MainWindow window) => window.FindControl<ScrollViewer>("DetailScroll")!.Shown<TextBlock>("online").SingleOrDefault()?.Text;

    private static void Play(MainWindow window)
    {
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
        Ui.Pump(0.1);
    }

    [Fact]
    public Task TheTabComparesTheTablesThePlayerAndTheirFriendsShare() => Ui.Run(() =>
    {
        var (rig, server, window, model) = Open();
        using var _ = rig;
        AddMachine(rig, model, true, StandInMachine.MemoryAfter(150000, 1));
        rig.AddTable("fourth", "Sample Table 0004 (Eastwick 1974).vpx");
        Ui.Wait(model.RefreshLibraryAsync());
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Play(window);
        Ui.Click(window, window.FindControl<Button>("BackButton")!);

        // Signed out, there is a way in and nothing else.
        Ui.Click(window, window.FindControl<Button>("CollectionButton")!);
        Ui.Click(window, window.FindControl<Button>("FriendsTab")!);
        var page = window.FindControl<FriendsView>("FriendsPage")!;
        T Named<T>(string name) where T : Control => page.FindControl<T>(name)!;
        Assert.True(Ui.PumpUntil(() => Named<StackPanel>("SignedOutPart").IsEffectivelyVisible));
        Assert.False(window.FindControl<ScrollViewer>("CollectionScroll")!.IsVisible);

        SignIn(rig);
        rig.Services.OnlineChanged();
        Assert.True(Ui.PumpUntil(() => Named<StackPanel>("ReadyPart").IsEffectivelyVisible));
        Assert.Equal("ABCD-2345", Named<SelectableTextBlock>("OwnCodeText").Text);
        Assert.True(Named<TextBlock>("NoFriends").IsEffectivelyVisible);
        Assert.False(Named<Button>("AddButton").IsEffectivelyEnabled);

        // Nothing is sent before the player says so.
        Assert.False(rig.Settings.Read(settings => settings.SendScores));
        Ui.Click(window, Named<Button>("TurnOnButton"));
        Assert.True(Ui.PumpUntil(() => !Named<Border>("SendingPart").IsVisible));
        Assert.True(rig.Settings.Read(settings => settings.SendScores));

        void Add(string code)
        {
            model.Friends.Code = code;
            Ui.Pump(0.05);
            Ui.Click(window, Named<Button>("AddButton"));
            Assert.True(Ui.PumpUntil(() => !model.Friends.IsBusy));
        }

        Add("nobo-dy22");
        Assert.Equal("Nobody has this friend code.", Named<TextBlock>("StatusText").Text);

        // The third table was played here, the fourth is only installed, and the friends know one more.
        server.Scores["g3"] = [(2, 1600000), (3, 9000000)];
        server.Scores["g4"] = [(2, 500)];
        server.Scores["g9"] = [(3, 77)];
        Add("twot-wo22");
        Add("TRETRE33");
        Assert.True(Ui.PumpUntil(() => page.Shown<Button>("shared").Count == 2));
        Assert.Equal(["Everyone", "TWO", "TRE"], page.Shown<Button>("friend").Select(button => ((FriendChoice)button.DataContext!).Name));
        Assert.Equal(["Sample Table 0003", "Sample Table 0004"], page.Shown<TextBlock>("sharedname").Select(text => text.Text));
        Assert.Equal([$"{100000:N0} more to pass TWO", "You haven't finished a game here yet."], page.Shown<TextBlock>("news").Select(text => text.Text));
        Assert.Equal([$"{9000000:N0}", $"{1600000:N0}", $"{1500000:N0}", $"{500:N0}", "No score yet"], page.Shown<TextBlock>("friendscore").Select(text => text.Text));
        Assert.Equal("You share 1 table with your friends, and you lead on none so far.", Named<TextBlock>("SummaryText").Text);
        Assert.Contains("Your friends also play 1 table you don't have.", page.ShownTexts());
        MachineSettingsWindowTests.Picture(window, "friends-tab");

        // One friend at a time, and the way back from a table leads to the friends again.
        Ui.Click(window, page.Shown<Button>("friend")[2]);
        Assert.True(Ui.PumpUntil(() => page.Shown<Button>("shared").Count == 1));
        Assert.Contains("TRE also plays 1 table you don't have.", page.ShownTexts());
        Ui.Click(window, page.Shown<Button>("shared").Single());
        Assert.True(Ui.PumpUntil(() => window.FindControl<Grid>("TablePage")!.IsVisible));
        Assert.Contains("Friends", window.FindControl<Button>("BackButton")!.ShownTexts());
        Ui.Click(window, window.FindControl<Button>("BackButton")!);
        Ui.Pump(0.1);
        Assert.True(page.IsEffectivelyVisible);

        Ui.Click(window, page.Shown<Button>("friend")[1]);
        Assert.True(Ui.PumpUntil(() => Named<Button>("RemoveButton").Content as string == "Remove TWO"));
        Ui.Click(window, Named<Button>("RemoveButton"));
        Assert.True(Ui.PumpUntil(() => page.Shown<Button>("friend").Count == 2));

        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.2);
        MachineSettingsWindowTests.Picture(window, "friends-smallest");

        // The other tab is as it was.
        Ui.Click(window, window.FindControl<Button>("ReachedTab")!);
        Assert.True(Ui.PumpUntil(() => window.FindControl<Grid>("CollectionPage")!.Shown<Button>("gamereached").Count == 2));
        Assert.False(page.IsVisible);
    });

    [Fact]
    public Task AGameIsSentOnlyOnceThePlayerWantsItAndWaitsWhileTheServerIsAway() => Ui.Run(() =>
    {
        var (rig, server, window, model) = Open();
        using var _ = rig;
        rig.Services.Outbox.LongPause = TimeSpan.FromMilliseconds(300);
        AddMachine(rig, model, true, [.. Enumerable.Range(1, 5).Select(i => StandInMachine.MemoryAfter(100000 * i, (byte)i))]);
        SignIn(rig);
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Play(window);
        Assert.Equal((0, 0), (server.Begun, server.Results.Count));
        Assert.Null(Online(window));

        rig.Settings.Update(settings => settings.SendScores = true);
        Play(window);
        Assert.True(Ui.PumpUntil(() => Online(window) is not null));
        Assert.Equal("Your score was sent. Your best is number 4 among all players.", Online(window));
        var sent = Assert.Single(server.Results);
        Assert.Equal(("file-3", StandInMachine.Rom, 2000000L, "ticket-1"), ((string?)sent["table"], (string?)sent["rom"], (long?)sent["score"], (string?)sent["ticket"]));
        Assert.Equal((1, true, 64), ((int?)sent["players"], (bool?)sent["factoryRules"], ((string?)sent["fair"]!["table"])!.Length));
        Assert.Contains("table-games-1", sent["unlocks"]!.AsArray().Select(one => (string?)one));

        // Without a connection it waits, and goes out by itself.
        server.IsDown = true;
        Play(window);
        Assert.True(Ui.PumpUntil(() => Online(window) == "Your score will be sent as soon as the server can take it."), Online(window));
        Assert.Equal(1, rig.Services.Outbox.Waiting);
        server.IsDown = false;
        Assert.True(Ui.PumpUntil(() => server.Results.Count == 2));
        Assert.Equal((3000000L, null), ((long?)server.Results[1]["score"], (string?)server.Results[1]["ticket"]));
        Assert.True(Ui.PumpUntil(() => rig.Services.Outbox.Waiting == 0));

        // What is refused for good is said and not tried again.
        server.RefusesWith = "aids";
        Play(window);
        Assert.True(Ui.PumpUntil(() => Online(window) == "Your score isn't online. That can't be."), Online(window));
        Assert.Equal(0, rig.Services.Outbox.Waiting);

        // Turning it off stops it, also for what is still waiting.
        rig.Settings.Update(settings => settings.SendScores = false);
        Play(window);
        Assert.Null(Online(window));
        Assert.Equal(2, server.Results.Count);
    });

    [Fact]
    public Task ATableOfAnUnknownReleaseSaysWhyItsScoreStaysHere() => Ui.Run(() =>
    {
        var (rig, server, window, model) = Open();
        using var _ = rig;
        AddMachine(rig, model, false, StandInMachine.MemoryAfter(100000, 1));
        SignIn(rig);
        rig.Settings.Update(settings => settings.SendScores = true);
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Play(window);
        Assert.StartsWith("This score stays on this computer", Online(window));
        Assert.Empty(server.Results);
    });

    [Fact]
    public Task TheLeaderboardTabShowsTheBoardOfTheRelease() => Ui.Run(() =>
    {
        var (rig, server, window, model) = Open();
        using var _ = rig;
        AddMachine(rig, model, true, StandInMachine.MemoryAfter(100000, 1));
        server.Board = new() { ["all"] = [(3, "TRE", 1553, 9000000), (2, "TWO", 1030, 1600000), (1, "OWN", 1112, 5)], ["week"] = [] };
        var page = window.FindControl<LeaderboardView>("BoardPage")!;
        T Named<T>(string name) where T : Control => page.FindControl<T>(name)!;
        List<string?> Texts(string style) => page.Shown<TextBlock>(style).Select(text => text.Text).ToList();
        Button Choice(string group, string name) => Named<ItemsControl>(group).Shown<Button>("choice").Single(button => button.Content as string == name);

        // Everyone can read it. Nothing is asked before the tab is open.
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Assert.True(Ui.PumpUntil(() => window.FindControl<StackPanel>("PageTabs")!.IsEffectivelyVisible));
        Assert.Empty(server.BoardsAsked);
        Assert.False(page.IsVisible);
        Ui.Click(window, window.FindControl<Button>("BoardTab")!);
        Assert.True(Ui.PumpUntil(() => Texts("boardname").Count == 3));
        Assert.Equal(["TRE", "TWO", "OWN"], Texts("boardname"));
        Assert.Equal(["1", "2", "3"], Texts("boardplace"));
        Assert.True(Named<Button>("BoardSignIn").IsEffectivelyVisible);
        Assert.Single(Named<ItemsControl>("ScopeChoices").Shown<Button>("choice"));

        // The player's own new score is there before the board has caught up.
        SignIn(rig);
        server.Standing = new JsonObject { ["all"] = new JsonObject { ["score"] = 2000000, ["at"] = 1767225600, ["place"] = 2 }, ["week"] = null };
        Ui.Click(window, Choice("PeriodChoices", "This week"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>("BoardNote").Text == "Nobody has a score here in this period yet."));
        Ui.Click(window, Choice("PeriodChoices", "All time"));
        Assert.True(Ui.PumpUntil(() => Texts("boardname").SequenceEqual(["TRE", "You", "TWO"])), string.Join(",", Texts("boardname")));
        Assert.Equal([$"{9000000:N0}", $"{2000000:N0}", $"{1600000:N0}"], Texts("boardscore"));
        MachineSettingsWindowTests.Picture(window, "leaderboard");
        Ui.Click(window, Choice("ScopeChoices", "Friends"));
        Assert.True(Ui.PumpUntil(() => Texts("boardname").SequenceEqual(["You", "TWO"])));

        // Far down there is a row below the others, and a score that is being checked is only said.
        Ui.Click(window, Choice("ScopeChoices", "Everyone"));
        server.Board["all"] = [.. Enumerable.Range(10, 50).Select(i => (i, "ABC", 1030, 9000000L - i))];
        server.Standing["all"] = new JsonObject { ["score"] = 7, ["at"] = 1767225600, ["place"] = 2050, ["about"] = true };
        Ui.Click(window, Choice("PeriodChoices", "All time"));
        Assert.True(Ui.PumpUntil(() => Named<Border>("OwnRow").IsVisible));
        Assert.Equal($"~{2050:N0}", Texts("boardplace")[^1]);
        server.Standing["all"] = new JsonObject { ["score"] = 7, ["at"] = 1767225600, ["state"] = "checking" };
        Ui.Click(window, Choice("PeriodChoices", "All time"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>("BoardNote").Text == "Your score of 7 is being checked. Others will see it after that."));

        server.Board = null;
        Ui.Click(window, Choice("PeriodChoices", "All time"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>("BoardNote").Text!.StartsWith("This table doesn't have an online leaderboard.", StringComparison.Ordinal)));
        Assert.Empty(Texts("boardname"));

        // The other tabs lead away from it and back.
        Ui.Click(window, window.FindControl<Button>("AchievementsTab")!);
        Assert.False(page.IsVisible);
        Assert.True(window.FindControl<ContentControl>("AchievementsPage")!.IsVisible);
        Ui.Click(window, window.FindControl<Button>("TableTab")!);
        Assert.False(window.FindControl<ContentControl>("AchievementsPage")!.IsVisible);
    });

    [Fact]
    public Task TheBannerNamesTheFriendOrThePlaceOnline() => Ui.Run(() =>
    {
        var banner = new ChaseBanner();
        VpxStudio.Core.Play.ChaseNews News(long score, int? place, bool isFriend, long now) =>
            new(new VpxStudio.Core.Play.ScoreToBeat(score, place, "TWO", false) { Online = new VpxStudio.Core.Play.OnlineRival(1030, isFriend) }, now, 0.8, 0);
        var window = Ui.Show(new Window { Width = 640, Height = 200, Content = new ChasePopup { DataContext = banner } });
        banner.Show(News(1600000, null, true, 1500000));
        Assert.Equal(("TWO's score", 1030, false, $"{100000:N0} points to go"), (banner.Name, banner.Avatar, banner.HasNoPlace, banner.Text));
        Assert.True(Ui.PumpUntil(() => AvatarPictures.Ready(1030) is not null));
        Ui.Pump(0.5);
        Assert.Single(window.Shown<AvatarView>());
        MachineSettingsWindowTests.Picture(window, "chase-friend");
        banner.Show(News(1600000, null, true, 1600001));
        Assert.Equal(("SCORE BEATEN", "Finish the game to make it count."), (banner.Heading, banner.Text));
        banner.Clear();
        banner.Show(News(5000000, 10, false, 4500000));
        Assert.Equal(("The online top 10", null, "#10"), (banner.Name, banner.Avatar, banner.Place));
        Ui.Pump(0.5);
        Assert.Empty(window.Shown<AvatarView>());
        MachineSettingsWindowTests.Picture(window, "chase-place");
        banner.Clear();
        banner.Show(News(9000000, 1, false, 8500000));
        Assert.Equal("First place online", banner.Name);
        banner.Clear();
    });

    [Fact]
    public Task OnlineScoresAreOnlyFetchedForAPlayerWhoSendsTheirs() => Ui.Run(() =>
    {
        var (rig, server, window, model) = Open();
        using var _ = rig;
        AddMachine(rig, model, true, StandInMachine.MemoryAfter(100000, 1), StandInMachine.MemoryAfter(200000, 2));
        server.Board = new() { ["all"] = [(3, "TRE", 1553, 9000000), (2, "TWO", 1030, 1600000)] };
        SignIn(rig);
        rig.Settings.Update(settings => settings.ShowLive = true);
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Play(window);
        Assert.Empty(server.BoardsAsked);
        rig.Settings.Update(settings => settings.SendScores = true);
        Play(window);
        Assert.True(Ui.PumpUntil(() => server.BoardsAsked.Count == 3));
        Assert.Equal(["/friends?period=all", "/me", "?period=all"], server.BoardsAsked.Order(StringComparer.Ordinal));
        var rivals = Ui.Wait(Task.Run(() => rig.Services.Online.RivalsAsync("file-3")));
        Assert.Equal([(9000000, 1, false), (1600000L, (int?)null, true)], rivals.OrderByDescending(one => one.Score).Select(one => (one.Score, one.Place, one.Online!.IsFriend)));
        server.IsDown = true;
        Assert.Empty(Ui.Wait(Task.Run(() => rig.Services.Online.RivalsAsync("file-3"))));
    });

    [Fact]
    public Task ABadgeShowsTheTablesLogoOnlyForWhatTheTableAloneHas() => Ui.Run(() =>
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("vpxstudio-badge-").FullName, "wheel.png");
        File.WriteAllBytes(file, Painted(SKColors.DeepSkyBlue));
        var goal = VpxStudio.Core.Play.MachineGoals.Of("afm_113b")[0];
        var general = VpxStudio.Core.Play.Achievements.All[0];
        Assert.Null(new BadgeFace(general, file).Wheel);
        Assert.Null(new BadgeFace(goal, file).Own);

        BadgeView Show(BadgeFace face)
        {
            var view = new BadgeView { DataContext = face };
            Ui.Show(new Window { Width = 200, Height = 200, Content = view });
            return view;
        }

        var own = Show(new BadgeFace(goal, file)).FindControl<ArtView>("WheelArt")!;
        Assert.True(Ui.PumpUntil(() => own.Source is not null));
        Assert.False(own.IsMissing);
        Assert.Empty(((Panel)own.Parent!).ShownTexts());

        // What every table has, and what is about the collection, has a whole badge of its own.
        foreach (var one in VpxStudio.Core.Play.Achievements.All)
        {
            var whole = Show(new BadgeFace(one, file));
            var art = whole.FindControl<ArtView>("OwnArt")!;
            Assert.True(Ui.PumpUntil(() => art.Source is not null || art.IsMissing) && art.Source is not null, one.Id);
            Assert.False(((Panel)whole.FindControl<ArtView>("WheelArt")!.Parent!).IsVisible);
        }

        // Without a logo, or with one that can't be read, the letters stand there.
        Assert.Contains(goal.Symbol, Show(new BadgeFace(goal)).ShownTexts());
        File.WriteAllText(file + ".broken.png", "no picture");
        var broken = Show(new BadgeFace(goal, file + ".broken.png"));
        Assert.True(Ui.PumpUntil(() => broken.ShownTexts().Contains(goal.Symbol)));
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
    });
}
