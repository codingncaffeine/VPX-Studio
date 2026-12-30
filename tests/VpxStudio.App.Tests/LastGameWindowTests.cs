using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Settings;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class LastGameWindowTests
{
    private const string TableName = "Sample Table 0003 (Eastwick 1973)";

    private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>A table with a machine's memory beside it. Each play leaves the next of these behind.</summary>
    private static void AddMachine(Rig rig, params byte[][] left)
    {
        var table = rig.AddTable("third", TableName + ".vpx", StandInMachine.Script());
        StandInMachine.WriteMaps(rig.Program);
        var memory = Path.Combine(Path.GetDirectoryName(table)!, "pinmame", "nvram", StandInMachine.Rom + ".nv");
        Directory.CreateDirectory(Path.GetDirectoryName(memory)!);
        File.WriteAllBytes(memory, StandInMachine.Memory());
        var plays = new Queue<byte[]>(left);
        rig.Services.PlayTable = (_, _, _, _) =>
        {
            File.WriteAllBytes(memory, plays.Dequeue());
            return Task.FromResult(0);
        };
    }

    [Fact]
    public Task ThePageShowsTheScoreAfterAGameAndTheNextOneIsHeldAgainstIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig, StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(345678, 2, lanes: 5, over: false),
            StandInMachine.MemoryAfter(234567, 3, lanes: 5), StandInMachine.MemoryAfter(150000, 4));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Empty(detail.Shown<Border>("lastgame"));

        IEnumerable<string?> Scores() => detail.Shown<TextBlock>("highscore").Select(score => score.Text);
        Assert.Empty(Scores());

        void Play()
        {
            Ui.Click(window, detail.Shown<Button>("launch").Single());
            Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
            Ui.Pump(0.1);
        }

        Play();
        var texts = detail.ShownTexts();
        Assert.Contains(Number(1234560), texts);
        Assert.Contains("HIGH SCORE!", texts);
        Assert.Contains("It's the first score on your list for this table.", texts);
        Assert.True(Ui.PumpUntil(() => Scores().SequenceEqual([Number(1234560)])));
        Assert.Contains("Wozzle lanes: 3", texts);

        // The table was only opened this time, so there is nothing to show.
        Play();
        Assert.Empty(detail.Shown<Border>("lastgame"));

        // A game that is left early is shown, and its score goes nowhere.
        Play();
        texts = detail.ShownTexts();
        Assert.Contains(Number(3456780), texts);
        Assert.Contains("You left before the game was over, so this score doesn't go on your list.", texts);
        Assert.DoesNotContain("HIGH SCORE!", texts);
        Assert.Equal([Number(1234560)], Scores());

        Play();
        texts = detail.ShownTexts();
        Assert.Contains(Number(2345670), texts);
        Assert.Contains($"You beat your best score of {Number(1234560)}.", texts);
        Assert.True(Ui.PumpUntil(() => Scores().SequenceEqual([Number(2345670), Number(1234560)])));
        MachineSettingsWindowTests.Picture(window, "last-game-page");

        // A game that is not the best one gets its place on the list.
        Play();
        texts = detail.ShownTexts();
        Assert.Contains("YOUR GAME", texts);
        Assert.DoesNotContain("HIGH SCORE!", texts);
        Assert.Contains($"Number 2 on your list. Your best score is {Number(2345670)}.", texts);

        Ui.Click(window, detail.Shown<Button>("putaway").Single());
        Ui.Pump(0.1);
        Assert.Empty(detail.Shown<Border>("lastgame"));
    });

    [Fact]
    public Task TheAchievementsTabShowsProgressScoresToBeatAndTheOwnList() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig, StandInMachine.WithList(StandInMachine.MemoryAfter(150000, 1), 2000, 1000, "ABC"));
        rig.AddTable("fourth", "Sample Table 0004 (Eastwick 1974).vpx");
        var memoryFile = Directory.EnumerateFiles(rig.Tables, "*.nv", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(memoryFile, StandInMachine.WithList(StandInMachine.Memory(), 2000, 1000, "ABC"));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (2)"));

        // A game that isn't on this computer has no tabs.
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Assert.True(Ui.PumpUntil(() => window.FindControl<Grid>("TablePage")!.IsVisible));
        Assert.Empty(detail.Shown<Button>("tab"));
        Ui.Click(window, window.FindControl<Button>("BackButton")!);

        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("tab").Any(tab => tab.Content as string == "Achievements  0/3")));
        IEnumerable<string?> Texts(string style) => detail.Shown<TextBlock>(style).Select(text => text.Text);
        void Open(string name)
        {
            Ui.Click(window, window.FindControl<Button>(name)!);
            Ui.Pump(0.1);
        }

        Open("AchievementsTab");
        Assert.Empty(detail.Shown<Button>("launch"));
        Assert.Equal(3, detail.Shown<Border>("achievement").Count);
        Assert.Contains("0 of 3 unlocked", detail.ShownTexts());
        Assert.All(Texts("achievementstate"), state => Assert.Equal("Locked", state));
        Assert.Equal([Number(2000000), Number(1000000)], Texts("tobeat"));
        Assert.Equal(["", ""], Texts("beaten"));
        Assert.Contains("Your scores show up here once you've finished a game.", detail.ShownTexts());

        Open("TableTab");
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("tab").Any(tab => tab.Content as string == "Achievements  2/3")));
        Open("AchievementsTab");
        Assert.Equal(["First Plunge", "Name in Lights"], detail.Shown<Border>("achievement").Where(card => card.Classes.Contains("unlocked")).Select(card => ((AchievementCard)card.DataContext!).Name));
        Assert.Single(Texts("achievementstate"), "Locked");
        Assert.Equal(["", "✓ Beaten"], Texts("beaten"));
        Assert.Equal([Number(1500000)], Texts("ownscore"));
        MachineSettingsWindowTests.Picture(window, "achievements-tab");

        // The next table opens on the same tab, and the page starts on the table again after going back.
        Ui.Click(window, window.FindControl<Button>("NextTable")!);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Border>("achievement").Count == 1 && detail.ShownTexts().Contains("0 of 1 unlocked")));
        Assert.Contains("VPX Studio can't read a high score list from this table, so your own best score is the one to beat.", detail.ShownTexts());
        Ui.Click(window, window.FindControl<Button>("BackButton")!);
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Assert.Empty(detail.Shown<Border>("achievement"));
    });

    [Fact]
    public Task TheCollectionPageShowsEveryTableAndLeadsToItAndBack() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig, StandInMachine.WithList(StandInMachine.MemoryAfter(150000, 1), 2000, 1000, "ABC"));
        rig.AddTable("fourth", "Sample Table 0004 (Eastwick 1974).vpx");
        var memoryFile = Directory.EnumerateFiles(rig.Tables, "*.nv", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(memoryFile, StandInMachine.WithList(StandInMachine.Memory(), 2000, 1000, "ABC"));
        var model = (MainViewModel)window.DataContext!;
        Ui.Wait(model.RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => model.Collection is { Games.Count: 2 }));

        // Nothing is unlocked yet, so no card says so.
        Assert.Empty(window.Shown<Border>("reached"));
        var show = window.FindControl<ComboBox>("ShowBox")!;
        var count = window.FindControl<TextBlock>("ResultCount")!;
        show.SelectedItem = "No achievements yet";
        Assert.True(Ui.PumpUntil(() => count.Text == "2 tables"), count.Text);
        show.SelectedItem = "Some achievements";
        Assert.True(Ui.PumpUntil(() => count.Text == "0 tables"), count.Text);
        show.SelectedItem = "All tables";
        Assert.True(Ui.PumpUntil(() => count.Text == "30 tables"), count.Text);

        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => model.Collection!.Unlocked == 2));
        Ui.Click(window, window.FindControl<Button>("BackButton")!);
        Ui.Pump(0.1);
        Assert.Equal(["2/3"], window.Shown<Border>("reached").Select(chip => ((TextBlock)chip.Child!).Text));
        show.SelectedItem = "Some achievements";
        Assert.True(Ui.PumpUntil(() => count.Text == "1 table"), count.Text);
        show.SelectedItem = "All tables";

        Ui.Click(window, window.FindControl<Button>("CollectionButton")!);
        var page = window.FindControl<Grid>("CollectionPage")!;
        Assert.True(Ui.PumpUntil(() => page.IsVisible && page.Shown<Button>("gamereached").Count == 2));
        var own = VpxStudio.Core.Play.Achievements.All.Count(one => !one.IsPerTable);
        Assert.Contains($"2 of {4 + own} unlocked", page.ShownTexts());
        Assert.Equal(["2 of 3", "0 of 1"], page.Shown<TextBlock>("reachedstate").Select(text => text.Text));
        Assert.Equal(["First Plunge", "Name in Lights"], page.Shown<TextBlock>("latestname").Select(text => text.Text).Order());
        Assert.Contains("1 of 5", page.Shown<TextBlock>("achievementstate").Select(text => text.Text));
        MachineSettingsWindowTests.Picture(window, "collection-page");

        // A table opens on its achievements, and the way back leads here first and then to the grid.
        Ui.Click(window, page.Shown<Button>("gamereached")[0]);
        Assert.True(Ui.PumpUntil(() => detail.Shown<Border>("achievement").Count == 3));
        Assert.Contains("Achievements", window.FindControl<Button>("BackButton")!.ShownTexts());
        Ui.Click(window, window.FindControl<Button>("BackButton")!);
        Ui.Pump(0.1);
        Assert.True(page.IsVisible);
        Assert.False(window.FindControl<Grid>("TablePage")!.IsVisible);
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
        Ui.Pump(0.1);
        Assert.False(page.IsVisible);
        Ui.Click(window, BrowseWindowTests.Card(window, 0));
        Ui.Pump(0.1);
        Assert.Contains("All tables", window.FindControl<Button>("BackButton")!.ShownTexts());
    });

    [Fact]
    public Task TheTablesPageSwitchesItsSoundSet() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig);
        var model = (MainViewModel)window.DataContext!;
        Ui.Wait(model.RefreshLibraryAsync());
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Pump(0.2);
        Assert.Empty(detail.Shown<Button>("soundset"));

        var set = Path.Combine(rig.Tables, "third", "altsound", StandInMachine.Rom);
        Directory.CreateDirectory(set);
        File.WriteAllText(Path.Combine(set, "altsound.csv"), "x");
        Ui.Wait(model.RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("soundset").SingleOrDefault()?.Content as string == "Turn off sound set"));
        Ui.Click(window, detail.Shown<Button>("soundset").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("soundset").Single().Content as string == "Turn on sound set"));
        Assert.False(Directory.Exists(set));
        MachineSettingsWindowTests.Picture(window, "sound-set-page");
        Ui.Click(window, detail.Shown<Button>("soundset").Single());
        Assert.True(Ui.PumpUntil(() => Directory.Exists(set)));

        // One in the second place Visual Pinball looks in goes off with it.
        var second = Path.Combine(rig.Tables, "third", "pinmame", "altsound", StandInMachine.Rom);
        Directory.CreateDirectory(second);
        File.WriteAllText(Path.Combine(second, "altsound.csv"), "x");
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("soundset").Single().Content as string == "Turn off sound set"));
        Ui.Click(window, detail.Shown<Button>("soundset").Single());
        Assert.True(Ui.PumpUntil(() => !Directory.Exists(set) && !Directory.Exists(second)));
    });

    [Fact]
    public Task TheTablesPageSwitchesItsDisplayColors() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig);
        var set = Path.Combine(rig.Tables, "third", "serum", StandInMachine.Rom);
        Directory.CreateDirectory(set);
        File.WriteAllText(Path.Combine(set, StandInMachine.Rom + ".cRZ"), "x");
        var model = (MainViewModel)window.DataContext!;
        Ui.Wait(model.RefreshLibraryAsync());
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;

        // Colors that can't be loaded are named, and there is nothing to switch.
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("oldcolors").Count == 1));
        Assert.Empty(detail.Shown<Button>("displaycolors"));

        File.WriteAllText(Path.Combine(set, StandInMachine.Rom + ".cROMc"), "x");
        Ui.Wait(model.RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("displaycolors").SingleOrDefault()?.Content as string == "Turn off display colors"));
        Assert.Empty(detail.Shown<TextBlock>("oldcolors"));
        rig.Services.IsVisualPinballRunning = () => true;
        Ui.Click(window, detail.Shown<Button>("displaycolors").Single());
        Ui.Pump(0.3);
        Assert.True(Directory.Exists(set));
        rig.Services.IsVisualPinballRunning = () => false;
        Ui.Click(window, detail.Shown<Button>("displaycolors").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("displaycolors").Single().Content as string == "Turn on display colors"));
        Assert.False(Directory.Exists(set));
        MachineSettingsWindowTests.Picture(window, "display-colors-page");
        Ui.Click(window, detail.Shown<Button>("displaycolors").Single());
        Assert.True(Ui.PumpUntil(() => Directory.Exists(set)));
    });

    [Fact]
    public Task TheTopBarFitsTheSmallestWindow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0));
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Ui.Pump(0.2);
        MachineSettingsWindowTests.Picture(window, "smallest-window");
        var last = window.FindControl<Button>("OnlineButton")!;
        var right = Avalonia.VisualExtensions.TranslatePoint(last, new Avalonia.Point(last.Bounds.Width, 0), window)!.Value.X;
        Assert.True(right <= window.ClientSize.Width, $"The last button ends at {right}");
        var search = window.FindControl<TextBox>("SearchBox")!.Bounds.Width;
        Assert.True(search >= 140, $"The search field is {search} wide");
    });

    [Fact]
    public void AGoalThatOnlySwitchesTellOfSaysSoWhileTheAppCantSeeThem()
    {
        var now = DateTimeOffset.UnixEpoch;
        var bySwitch = VpxStudio.Core.Play.MachineGoals.Of("grgar_l1").First(goal => goal.Goal!.Switches.Count > 0 || goal.Goal.Each.Count > 0);
        var locked = new VpxStudio.Core.Play.AchievementProgress(bySwitch, 0, null);
        Assert.Equal("Locked", new AchievementCard(locked, now, seesSwitches: true).State);
        Assert.Equal(AchievementCard.NeedsLive, new AchievementCard(locked, now, seesSwitches: false).State);
        Assert.StartsWith("Unlocked", new AchievementCard(locked with { UnlockedAt = now }, now, seesSwitches: false).State);

        // One that the machine counts itself is found without the plugin.
        Assert.Equal("Locked", new AchievementCard(new(VpxStudio.Core.Play.MachineGoals.Of("afm_113b").First(goal => goal.Goal!.Counters.Count > 0), 0, null), now, seesSwitches: false).State);
    }

    [Fact]
    public void OnlyTheBestFiftyScoresAreListed()
    {
        var now = new DateTimeOffset(2026, 5, 4, 20, 0, 0, TimeSpan.Zero);
        var own = Enumerable.Range(0, 60).Select(index => new VpxStudio.Core.Play.HighScore(6000 - index, now)).ToList();
        var scores = new TableScores(null, [new(7000, "ABC"), new(6000, null), new(10, null)], own, now);
        Assert.Equal(50, scores.Own.Count);
        Assert.Equal("Your best 50 of 60 scores.", scores.OwnNote);
        Assert.Equal(["", "Your best", "✓ Beaten"], scores.ToBeat.Select(row => row.State));
        Assert.Equal("The machine's scores show up here after your first game.", new TableScores(null, null, [], now).ToBeatNote);
    }

    [Fact]
    public Task TheWheelShowsTheScoreUntilTheNextButton() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var main = rig.OpenMain();
        AddMachine(rig, StandInMachine.MemoryAfter(123456, 1, lanes: 3), StandInMachine.MemoryAfter(200000, 3));
        rig.AddTable("fourth", "Sample Table 0004 (Eastwick 1974).vpx");
        Ui.Wait(((MainViewModel)main.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => rig.Services.Library.GameCount == 2));
        var model = new WheelViewModel(rig.Services) { Settling = TimeSpan.Zero };
        var wheel = Ui.Show(new WheelWindow { DataContext = model, Width = 1600, Height = 900 });
        var card = wheel.FindControl<Border>("WheelLastGame")!;
        void Press(Key key)
        {
            wheel.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Ui.Pump(0.1);
        }

        Press(Key.Home);
        Assert.False(card.IsVisible);
        Press(Key.Enter);
        Assert.True(Ui.PumpUntil(() => card.IsEffectivelyVisible));
        Assert.Contains(Number(1234560), wheel.ShownTexts());
        Assert.Contains("Unlocked: First Plunge", wheel.ShownTexts());
        Assert.Contains("HIGH SCORE!", wheel.ShownTexts());
        Assert.True(Ui.PumpUntil(() => wheel.FindControl<TextBlock>("WheelBest")!.Text == "Your high score: " + Number(1234560)));
        var reached = wheel.FindControl<StackPanel>("WheelReached")!;
        Assert.True(reached.IsVisible);
        Assert.Matches("^[1-9] of [0-9]+ achievements$", Assert.Single(reached.ShownTexts())!);
        MachineSettingsWindowTests.Picture(wheel, "wheel-achievements");
        MachineSettingsWindowTests.Picture(wheel, "last-game-wheel");

        // The first press of the close button puts the card away, and the wheel stays.
        Press(Key.Escape);
        Assert.False(card.IsVisible);
        Assert.True(wheel.IsVisible);

        Press(Key.Enter);
        Assert.True(Ui.PumpUntil(() => card.IsEffectivelyVisible));
        Assert.Contains("You played 2 games. The machine only keeps the score of the last one.", wheel.ShownTexts());
        Press(Key.Right);
        Assert.False(card.IsVisible);
        Press(Key.Escape);
        Assert.False(wheel.IsVisible);
    });

    [Fact]
    public Task AnAchievementIsShownOverTheGameAsSoonAsItIsUnlocked() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig);
        var memoryFile = Directory.EnumerateFiles(rig.Tables, "*.nv", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(memoryFile, StandInMachine.WithList(StandInMachine.Memory(), 50, 1, "ABC"));
        rig.Settings.Update(settings => settings.ShowLive = true);
        var closing = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? request = null;
        rig.Services.PlayTable = (_, _, live, _) =>
        {
            Volatile.Write(ref request, live);
            return closing.Task;
        };
        var badge = Ui.Show(new UnlockWindow(rig.Services.Unlocks, rig.Services.Chase, null));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => Volatile.Read(ref request) is not null));

        // The plugin's side: it writes what the machine's memory holds.
        void Machine(byte[] memory)
        {
            var lines = File.ReadAllLines(request!);
            var bytes = lines.Skip(2).Select(line => line.Split(' ')).SelectMany(range => memory.Skip(Convert.ToInt32(range[0], 16) - 0x1000).Take(Convert.ToInt32(range[1], 16)));
            File.WriteAllText(lines[0], $"{StandInMachine.Rom} {StandInMachine.Rom} {Convert.ToHexStringLower([.. bytes])}.\n");
        }

        Machine(StandInMachine.Memory());
        Ui.Pump(0.6);
        Assert.False(rig.Services.Chase.IsShowing);
        Assert.False(rig.Services.Unlocks.IsShowing);

        Machine(StandInMachine.MemoryAfter(0, 1, over: false));
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains("First Plunge")));
        Assert.True(Ui.PumpUntil(() => rig.UnlockSounds == 1));
        Ui.Pump(0.6);
        MachineSettingsWindowTests.Picture(badge, "unlock-badge");

        // Three quarters of the way to the best score on the machine, which comes up at once and follows the game.
        Assert.DoesNotContain("CLOSING IN", badge.ShownTexts());
        Machine(StandInMachine.MemoryAfter(2600, 1, over: false));
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains("HALFWAY THERE")));
        Assert.Contains($"{Number(24000)} points to go", badge.ShownTexts());
        MachineSettingsWindowTests.Picture(badge, "score-chase-halfway");
        Machine(StandInMachine.MemoryAfter(4400, 1, over: false));
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains($"{Number(6000)} points to go")));
        Assert.Contains("CLOSING IN", badge.ShownTexts());
        Assert.Contains("ABC's score", badge.ShownTexts());
        Assert.Contains("#1", badge.ShownTexts());
        Assert.InRange(rig.Services.Chase.BarWidth, 245 + (732 * 0.87), 245 + (732 * 0.89));
        rig.Services.Unlocks.Clear();
        MachineSettingsWindowTests.Picture(badge, "score-chase");
        Machine(StandInMachine.MemoryAfter(4700, 1, over: false));
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains($"{Number(3000)} points to go")));
        Assert.Contains("ALMOST THERE", badge.ShownTexts());
        MachineSettingsWindowTests.Picture(badge, "score-chase-almost");
        Machine(StandInMachine.MemoryAfter(5100, 1, over: false));
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains("SCORE BEATEN")));
        Assert.Contains("Nobody has done better on this machine.", badge.ShownTexts());
        rig.Services.Unlocks.Clear();
        MachineSettingsWindowTests.Picture(badge, "score-beaten");

        // The achievements for a high score come when the game is over.
        Assert.Equal(["table-games-1"], rig.Services.UnlockLog.Read().Select(unlock => unlock.Achievement));
        Machine(StandInMachine.MemoryAfter(5100, 1));
        Assert.True(Ui.PumpUntil(() => rig.Services.UnlockLog.Read().Count == 3));

        // Nothing of it is in the app's own window, and it is gone when the table is closed.
        Assert.DoesNotContain("First Plunge", window.ShownTexts());
        closing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => !rig.Services.IsPlaying && !rig.Services.Unlocks.IsShowing));
        Assert.False(rig.Services.Chase.IsShowing);
        Assert.Equal(["table-games-1", "table-topped", "table-listed"], rig.Services.UnlockLog.Read().Select(unlock => unlock.Achievement).OrderBy(id => id == "table-listed").ThenBy(id => id));
        Assert.False(File.Exists(request));
    });

    [Fact]
    public Task ItSaysSoWhenTheRulesWereChangedAndNothingIsUnlocked() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig);
        var memoryFile = Directory.EnumerateFiles(rig.Tables, "*.nv", SearchOption.AllDirectories).Single();
        static byte[] FiveBalls(byte[] memory)
        {
            (memory[2], memory[3]) = (5, 250);
            return memory;
        }

        File.WriteAllBytes(memoryFile, FiveBalls(StandInMachine.Memory()));
        rig.Settings.Update(settings => settings.ShowLive = true);
        var closing = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? request = null;
        rig.Services.PlayTable = (_, _, live, _) =>
        {
            Volatile.Write(ref request, live);
            return closing.Task;
        };
        var badge = Ui.Show(new UnlockWindow(rig.Services.Unlocks, rig.Services.Chase, null));
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));
        Ui.Click(window, detail.Shown<Button>("launch").Single());
        Assert.True(Ui.PumpUntil(() => Volatile.Read(ref request) is not null));

        // It waits until the machine runs, and then it comes without the sound of an achievement.
        Ui.Pump(0.6);
        Assert.False(rig.Services.Unlocks.IsShowing);
        var lines = File.ReadAllLines(request!);
        var memory = FiveBalls(StandInMachine.MemoryAfter(0, 1, over: false));
        var bytes = lines.Skip(2).Select(line => line.Split(' ')).SelectMany(range => memory.Skip(Convert.ToInt32(range[0], 16) - 0x1000).Take(Convert.ToInt32(range[1], 16)));
        File.WriteAllText(lines[0], $"{StandInMachine.Rom} {StandInMachine.Rom} {Convert.ToHexStringLower([.. bytes])}.\n");
        Assert.True(Ui.PumpUntil(() => badge.ShownTexts().Contains("ACHIEVEMENTS ARE OFF")));
        Assert.Contains("\"Balls per game\" is set to 5 instead of 3. Your score won't go on your list, either.", badge.ShownTexts());
        Ui.Pump(0.6);
        MachineSettingsWindowTests.Picture(badge, "achievements-off");
        Assert.Equal(0, rig.UnlockSounds);

        File.WriteAllBytes(memoryFile, FiveBalls(StandInMachine.MemoryAfter(300, 1)));
        closing.SetResult(0);
        Assert.True(Ui.PumpUntil(() => window.ShownTexts().Any(text => text?.Contains("doesn't go on your list, and achievements were off", StringComparison.Ordinal) == true)));
        Assert.Empty(rig.Services.UnlockLog.Read());
        MachineSettingsWindowTests.Picture(window, "achievements-off-card");
    });

    [Fact]
    public Task TheRecordingOfTheBestGameIsKeptWithWhatItWasPlayedWith() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = rig.OpenMain();
        AddMachine(rig);
        var table = Directory.EnumerateFiles(rig.Tables, TableName + ".vpx", SearchOption.AllDirectories).Single();
        File.WriteAllText(Path.ChangeExtension(table, ".info"), $$"""{ "VPXStudio": { "{{TableName}}.vpx": { "Id": "file-3", "Version": "1.0" } } }""");
        var settings = Path.Combine(rig.Tables, "..", "VPinballX.ini");
        File.WriteAllText(settings, "[Editor]\nThrowBallsAlwaysOn = 1\n");
        rig.Services.FindControlsFile = () => settings;
        rig.Settings.Update(current => current.ShowLive = true);
        var pinmame = Path.Combine(Path.GetDirectoryName(table)!, "pinmame");
        var games = new Queue<int>([123456, 100000, 200000]);
        var count = 0;
        rig.Services.PlayTable = (_, _, live, _) =>
        {
            // The app has made the folder that the emulator records into.
            Assert.NotNull(live);
            File.WriteAllText(Path.Combine(pinmame, "inp", "vpxstudio.sw"), $"game {StandInMachine.Rom}\n2500 22 1\n{++count}00000 22 0\n");
            File.WriteAllBytes(Path.Combine(pinmame, "inp", "vpxstudio.inp"), new byte[100]);
            File.WriteAllBytes(Path.Combine(pinmame, "inp", "vpxstudio.nv"), new byte[100]);
            File.WriteAllBytes(Path.Combine(pinmame, "nvram", StandInMachine.Rom + ".nv"), StandInMachine.MemoryAfter(games.Dequeue(), (byte)count));
            return Task.FromResult(0);
        };
        Ui.Wait(((MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (1)"));
        Ui.Click(window, BrowseWindowTests.Card(window, 2));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Count == 1));

        VpxStudio.Core.Play.ScoreProof Play()
        {
            Ui.Click(window, detail.Shown<Button>("launch").Single());
            Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("launch").Single().IsEffectivelyEnabled));
            Ui.Pump(0.1);
            Assert.False(Directory.Exists(Path.Combine(pinmame, "inp")));
            return rig.Services.Proofs.Find("file-3")!.Value.Proof;
        }

        var proof = Play();
        Assert.Equal((1234560, StandInMachine.Rom, 100), (proof.Score, proof.Rom, proof.MachineSeconds));
        Assert.Equal([VpxStudio.Core.Play.PlayAid.ThrownBalls], proof.Fair.Aids);
        Assert.Equal(VpxStudio.Core.Play.FairPlay.Read(table, null)!.Table, proof.Fair.Table);

        // A lower score changes nothing, and a higher one takes its place.
        Assert.Equal(1234560, Play().Score);
        Assert.Equal((2000000, 300), (Play().Score, rig.Services.Proofs.Find("file-3")!.Value.Proof.MachineSeconds));
    });

    [Theory]
    [InlineData(SettingsTab.Logins, "Logins")]
    [InlineData(SettingsTab.VisualPinball, "Visual Pinball")]
    [InlineData(SettingsTab.Achievements, "Achievements")]
    [InlineData(SettingsTab.App, "VPX Studio")]
    public Task TheSettingsOpenOnTheTabThatIsAskedFor(SettingsTab tab, string header) => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        Assert.Equal(header, (rig.OpenSettings(tab).FindControl<TabControl>("Tabs")!.SelectedItem as TabItem)?.Header);
    });

    [Fact]
    public Task TheBadgeIsShownInTheCornerThatIsChosenInTheSettings() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.Settings.Update(settings => settings.ShowLive = true);
        var window = Ui.Show(new SettingsWindow { DataContext = new SettingsViewModel(rig.Services), Width = 620, Height = 640 });
        var tabs = window.FindControl<TabControl>("Tabs")!;
        Ui.Click(window, window.FindControl<TabItem>("AchievementsTab")!);
        Ui.Pump(0.1);
        Assert.Equal("Achievements", (tabs.SelectedItem as TabItem)?.Header);
        var box = window.FindControl<ComboBox>("UnlockCornerBox")!;
        Assert.True(box.IsEffectivelyVisible);
        Assert.Equal("Top right", box.SelectedItem);
        MachineSettingsWindowTests.Picture(window, "unlock-corner");
        foreach (var (name, corner) in new[] { ("Top left", ScreenCorner.TopLeft), ("Bottom right", ScreenCorner.BottomRight), ("Bottom left", ScreenCorner.BottomLeft), ("Top right", ScreenCorner.TopRight) })
        {
            box.SelectedItem = name;
            Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.UnlockCorner) == corner));
        }

        // The button plays the sound as loud as the slider says.
        var slider = window.FindControl<Slider>("UnlockVolumeSlider")!;
        Assert.Equal(80, slider.Value);
        slider.Value = 55;
        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(settings => settings.UnlockVolume) == 55));
        window.FindControl<Button>("TryUnlockSoundButton")!.BringIntoView();
        Ui.Pump(0.2);
        MachineSettingsWindowTests.Picture(window, "unlock-volume");
        Ui.Click(window, window.FindControl<Button>("TryUnlockSoundButton")!);
        Assert.True(Ui.PumpUntil(() => rig.UnlockSounds == 1));
        Assert.Equal(55, rig.UnlockVolume);

        var (screen, size) = (new PixelRect(1920, 100, 3440, 1440), new PixelSize(300, 200));
        Assert.Equal(new PixelPoint(5060, 100), UnlockWindow.CornerOf(screen, size, isLeft: false, isBottom: false));
        Assert.Equal(new PixelPoint(1920, 100), UnlockWindow.CornerOf(screen, size, isLeft: true, isBottom: false));
        Assert.Equal(new PixelPoint(5060, 1340), UnlockWindow.CornerOf(screen, size, isLeft: false, isBottom: true));
        Assert.Equal(new PixelPoint(1920, 1340), UnlockWindow.CornerOf(screen, size, isLeft: true, isBottom: true));
    });

    [Fact]
    public Task ThePluginIsOfferedOnceAndPutIntoVisualPinball() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var name = OperatingSystem.IsWindows() ? "plugin-vpxstudio-live64.dll" : "plugin-vpxstudio-live.so";
        var source = Directory.CreateDirectory(Path.Combine(rig.Downloads, "..", "own", "vpx-plugin")).FullName;
        File.WriteAllText(Path.Combine(source, name), "plugin");
        File.WriteAllText(Path.Combine(source, "plugin.cfg"), "[configuration]");
        rig.ControlsFile = Path.Combine(source, "..", "VPinballX.ini");
        File.WriteAllText(rig.ControlsFile, "[Player]\n");
        rig.Services.FindLivePlugin = () => source;
        var window = rig.OpenMain();
        Ui.Wait(((MainViewModel)window.DataContext!).CheckVisualPinballAsync());
        var notice = window.FindControl<Border>("NoticeBar")!;
        Assert.Contains("VPX Studio can show your achievements while you play. That takes a small plugin for Visual Pinball.", notice.ShownTexts());
        MachineSettingsWindowTests.Picture(window, "live-offer");

        Ui.Click(window, window.FindControl<Button>("NoticeAction")!);
        var installed = Path.Combine(Path.GetDirectoryName(rig.Program!)!, "plugins", "vpxstudio-live", name);
        Assert.True(Ui.PumpUntil(() => File.Exists(installed) && rig.Settings.Read(settings => settings.ShowLive) == true));
        Assert.Contains("Enable = 1", File.ReadAllText(rig.ControlsFile), StringComparison.Ordinal);
        Assert.True(Ui.PumpUntil(() => !notice.ShownTexts().Any(text => text?.Contains("plugin", StringComparison.Ordinal) == true)));
        Assert.False(rig.Services.ShouldOfferLive());
    });
}
