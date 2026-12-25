using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using VpxStudio.App.Views;

namespace VpxStudio.App.Tests;

public sealed class FilterWindowTests
{
    private static string Count(MainWindow window) => window.FindControl<TextBlock>("ResultCount")!.Text ?? "";

    private static string FirstCard(MainWindow window) =>
        BrowseWindowTests.Card(window, 0).All<TextBlock>().First(text => text.FontSize == 13 && text.IsVisible).Text ?? "";

    private static void Choose(MainWindow window, string box, string choice)
    {
        var combo = window.FindControl<ComboBox>(box)!;
        Assert.Contains(choice, combo.Items.Cast<string>());
        combo.SelectedItem = choice;
        Ui.Pump(0.05);
    }

    private static MainWindow Open(Rig rig)
    {
        var window = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count > 0 && window.FindControl<ComboBox>("MakerBox")!.ItemCount > 1));
        return window;
    }

    [Fact]
    public Task TheGridCanBeNarrowedToInstalledOrNotInstalledTables() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx");
        rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979).vpx");
        var window = Open(rig);
        var mine = window.FindControl<ToggleButton>("MineToggle")!;
        Assert.True(Ui.PumpUntil(() => mine.Content as string == "My tables (2)"));
        Assert.False(window.FindControl<Button>("ClearChoices")!.IsEffectivelyVisible);

        Choose(window, "ShowBox", "Not installed");
        Assert.True(Ui.PumpUntil(() => Count(window) == "28 tables"), Count(window));
        Assert.False(mine.IsChecked);

        // "Installed" and the "My tables" switch are the same choice, whichever is used.
        Choose(window, "ShowBox", "Installed");
        Assert.True(Ui.PumpUntil(() => Count(window) == "2 tables"), Count(window));
        Assert.True(mine.IsChecked);
        Ui.Click(window, mine);
        Assert.True(Ui.PumpUntil(() => Count(window) == "30 tables"), Count(window));
        Assert.Equal("All tables", window.FindControl<ComboBox>("ShowBox")!.SelectedItem as string);
    });

    [Fact]
    public Task TheGridCanBeNarrowedByMakerOriginalOrRealAndByDecade() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig);

        Assert.Equal(["All makers", "Original tables", "Real machines", "Eastwick", "Northwind"], window.FindControl<ComboBox>("MakerBox")!.Items.Cast<string>());
        Assert.Equal(["Any year", "2000s", "1990s", "1980s", "1970s"], window.FindControl<ComboBox>("YearsBox")!.Items.Cast<string>());

        Choose(window, "MakerBox", "Northwind");
        Assert.True(Ui.PumpUntil(() => Count(window) == "12 tables"), Count(window));
        Choose(window, "MakerBox", "Original tables");
        Assert.True(Ui.PumpUntil(() => Count(window) == "3 tables"), Count(window));
        Choose(window, "MakerBox", "Real machines");
        Assert.True(Ui.PumpUntil(() => Count(window) == "27 tables"), Count(window));

        // The choices add up, and so does the search.
        Choose(window, "YearsBox", "1970s");
        Assert.True(Ui.PumpUntil(() => Count(window) == "9 tables"), Count(window));
        Choose(window, "MakerBox", "Eastwick");
        Assert.True(Ui.PumpUntil(() => Count(window) == "5 tables"), Count(window));
        window.FindControl<TextBox>("SearchBox")!.Text = "0007";
        Assert.True(Ui.PumpUntil(() => Count(window) == "1 table"), Count(window));
        window.FindControl<TextBox>("SearchBox")!.Text = "";

        Choose(window, "YearsBox", "2000s");
        Assert.True(Ui.PumpUntil(() => Count(window) == "0 tables"), Count(window));
        Assert.True(Ui.PumpUntil(() => window.ShownTexts().Contains("No tables match these choices")));

        // One press shows everything again.
        Ui.Click(window, window.FindControl<Button>("ClearChoices")!);
        Assert.True(Ui.PumpUntil(() => Count(window) == "30 tables"), Count(window));
        Assert.Equal("All makers", window.FindControl<ComboBox>("MakerBox")!.SelectedItem as string);
        Assert.Equal("Any year", window.FindControl<ComboBox>("YearsBox")!.SelectedItem as string);
        Assert.False(window.FindControl<Button>("ClearChoices")!.IsEffectivelyVisible);
    });

    [Fact]
    public Task TheGridCanBeOrderedByYearMakerAndLastPlayed() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var played = rig.AddTable("ninth", "Sample Table 0009 (Eastwick 1979).vpx");
        File.WriteAllText(Path.ChangeExtension(played, ".info"), """{ "VPX": { "LastRun": "2026-12-20T10:00:00Z", "RunCount": 1 } }""");
        var recent = rig.AddTable("fourth", "Sample Table 0004 (Northwind 1974).vpx");
        File.WriteAllText(Path.ChangeExtension(recent, ".info"), """{ "VPX": { "LastRun": "2026-12-23T10:00:00Z", "RunCount": 1 } }""");
        rig.AddTable("second", "Sample Table 0002 (Northwind 1972).vpx");
        var window = Open(rig);
        Assert.True(Ui.PumpUntil(() => window.FindControl<ToggleButton>("MineToggle")!.Content as string == "My tables (3)"));
        Assert.Equal("Sample Table 0001", FirstCard(window));

        Choose(window, "SortBox", "Newest first");
        Assert.True(Ui.PumpUntil(() => FirstCard(window) == "Sample Table 0030"), FirstCard(window));

        Choose(window, "SortBox", "Oldest first");
        Assert.True(Ui.PumpUntil(() => FirstCard(window) == "Sample Table 0001"), FirstCard(window));

        Choose(window, "SortBox", "Maker");
        Choose(window, "MakerBox", "Real machines");
        Assert.True(Ui.PumpUntil(() => Count(window) == "27 tables" && FirstCard(window) == "Sample Table 0001"), FirstCard(window));
        Choose(window, "MakerBox", "All makers");

        // The table played last comes first, then the one before it, then the installed one never played.
        Choose(window, "SortBox", "Last played");
        Assert.True(Ui.PumpUntil(() => FirstCard(window) == "Sample Table 0004"), FirstCard(window));
        var names = BrowseWindowTests.Cards(window).Take(4)
            .Select(card => card.All<TextBlock>().First(text => text.FontSize == 13 && text.IsVisible).Text)
            .ToList();
        Assert.Equal(["Sample Table 0004", "Sample Table 0009", "Sample Table 0002", "Sample Table 0001"], names);

        Choose(window, "SortBox", "Name");
        Assert.True(Ui.PumpUntil(() => FirstCard(window) == "Sample Table 0001"), FirstCard(window));
    });

    /// <summary>Four games. One author's name is spelled two ways, and one game has a table by each of two people.</summary>
    private static VpxStudio.Core.Catalog.GameCatalog Authored()
    {
        static string Table(string id, int updated, string authors) =>
            $$"""{ "id": "{{id}}", "version": "1.0", "tableFormat": "VPX", "updatedAt": {{updated}}, "authors": [{{authors}}], "urls": [ { "url": "https://tables.example/{{id}}" } ] }""";
        static string Game(string id, string name, params string[] tables) =>
            $$"""{ "id": "{{id}}", "name": "{{name}}", "manufacturer": "Eastwick", "year": 1980, "updatedAt": 1, "tableFiles": [{{string.Join(",", tables)}}] }""";
        var json = "[" + string.Join(
            ",",
            Game("a", "Amber Sample", Table("a1", 1, "\"tidewater\"")),
            Game("b", "Blue Sample", Table("b1", 1, "\"Quillmaker1\", \"tidewater\"")),
            Game("c", "Coral Sample", Table("c1", 1, "\"quillmaker\""), Table("c2", 2, "\"Ashby\"")),
            Game("d", "Dune Sample", Table("d1", 1, "\"Quillmaker1\""))) + "]";
        return VpxStudio.Core.Catalog.GameCatalog.LoadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).GetAwaiter().GetResult();
    }

    private static List<string?> Names(MainWindow window) => BrowseWindowTests.Cards(window).Select(card => ((VpxStudio.App.ViewModels.GameCard)card.DataContext!).Name).ToList()!;

    private static void TypeAuthor(MainWindow window, string text)
    {
        var box = window.FindControl<AutoCompleteBox>("AuthorBox")!;
        box.Focus();
        Ui.Pump(0.1);
        window.KeyTextInput(text);
        Ui.Pump(0.1);
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        window.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        Ui.Pump(0.1);
    }

    [Fact]
    public Task TheGridCanBeNarrowedToOneAuthorHoweverTheNameIsSpelled() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Authored()));
        var window = Open(rig);
        var box = window.FindControl<AutoCompleteBox>("AuthorBox")!;
        Assert.Equal(["Quillmaker1", "tidewater", "Ashby"], box.ItemsSource!.Cast<object>().Select(author => author.ToString()));

        // Part of a name is enough, and both spellings are found.
        TypeAuthor(window, "quill");
        Assert.True(Ui.PumpUntil(() => Names(window).SequenceEqual(["Blue Sample", "Coral Sample", "Dune Sample"])), string.Join(", ", Names(window)));
        Assert.Equal("Quillmaker1", box.Text);
        Assert.True(window.FindControl<Button>("ClearChoices")!.IsEffectivelyVisible);

        // Typing begins a new name. One nobody has changes nothing.
        TypeAuthor(window, "zzz");
        Assert.Equal("Quillmaker1", box.Text);
        Assert.Equal(3, Names(window).Count);
        TypeAuthor(window, "TIDE");
        Assert.True(Ui.PumpUntil(() => Names(window).SequenceEqual(["Amber Sample", "Blue Sample"])), string.Join(", ", Names(window)));

        // It is still chosen after a restart.
        window.Close();
        window = rig.Reopen();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 2), string.Join(", ", Names(window)));
        Assert.Equal("tidewater", window.FindControl<AutoCompleteBox>("AuthorBox")!.Text);

        Ui.Click(window, window.FindControl<Button>("ClearChoices")!);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 4));
        Assert.True(string.IsNullOrEmpty(window.FindControl<AutoCompleteBox>("AuthorBox")!.Text));
    });

    [Fact]
    public Task TheGridCanBeOrderedByTableAuthorAndThenSaysWhoThatIs() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Authored()));
        var window = Open(rig);

        Choose(window, "SortBox", "Table author");

        // A game goes by the first name on its newest table.
        Assert.True(Ui.PumpUntil(() => Names(window).SequenceEqual(["Coral Sample", "Blue Sample", "Dune Sample", "Amber Sample"])), string.Join(", ", Names(window)));
        Assert.Contains("by Ashby", BrowseWindowTests.Card(window, 0).ShownTexts());
        Assert.Contains("by Quillmaker1", BrowseWindowTests.Card(window, 1).ShownTexts());

        Choose(window, "SortBox", "Name");
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Card(window, 0).ShownTexts().Contains("Eastwick · 1980")));
    });
}
