using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class MachineSettingsWindowTests
{
    private const string Folder = "third";

    private static string MemoryPath(Rig rig) => Path.Combine(rig.Tables, Folder, "pinmame", "nvram", StandInMachine.Rom + ".nv");

    /// <summary>Opens the window the way a player does: the game, then the button on its table's row.</summary>
    private static MachineSettingsWindow Open(Rig rig, byte[]? memory, string? script = null, Action? prepare = null)
    {
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", script ?? StandInMachine.Script());
        prepare?.Invoke();
        StandInMachine.WriteMaps(rig.Program);
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        if (memory is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath(rig))!);
            File.WriteAllBytes(MemoryPath(rig), memory);
        }

        var main = rig.OpenMain();
        MachineSettingsWindow? opened = null;
        rig.Services.OpenPreferences = async table =>
        {
            var machine = new MachineSettingsViewModel(rig.Services, table);
            opened = Ui.Show(new MachineSettingsWindow { DataContext = machine });
            await machine.LoadAsync();
        };
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("machine").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Ui.Click(main, detail.Shown<Button>("machine").Single());
        Assert.True(Ui.PumpUntil(() => opened?.DataContext is MachineSettingsViewModel { IsLoading: false }));
        Ui.Pump(0.2);

        // The window opens on the table's volume. These tests are about the machine's settings, which begin on the page after it.
        var pages = opened!.FindControl<ListBox>("PageList")!;
        if (pages.ItemCount > 1)
        {
            pages.SelectedIndex = 1;
            Ui.Pump(0.2);
        }

        return opened!;
    }

    private static MachineSettingsViewModel Model(MachineSettingsWindow window) => (MachineSettingsViewModel)window.DataContext!;

    private static List<string?> Names(MachineSettingsWindow window) => window.Shown<TextBlock>("name").Select(text => text.Text).ToList();

    private static Border Row(MachineSettingsWindow window, string name) =>
        window.Shown<Border>("setting").Single(row => row.All<TextBlock>("name").Single().Text == name);

    /// <summary>Picks a choice from a row's list with the mouse.</summary>
    private static void Pick(MachineSettingsWindow window, string name, string choice)
    {
        var list = Row(window, name).Shown<ComboBox>().Single();
        list.Focus();
        var options = ((IEnumerable<VpxStudio.Core.Firmware.SettingOption>)list.ItemsSource!).Select(option => option.Text).ToList();
        for (var step = options.IndexOf(choice) - list.SelectedIndex; step != 0; step -= Math.Sign(step))
        {
            window.KeyPressQwerty(step > 0 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowUp, RawInputModifiers.None);
            Ui.Pump(0.03);
        }

        Assert.Equal(choice, ((VpxStudio.Core.Firmware.SettingOption)list.SelectedItem!).Text);
    }

    private static string? Status(MachineSettingsWindow window) => window.FindControl<TextBlock>("Status")!.Text;

    [Fact]
    public Task SettingsAreReadChangedAndSavedFromTheTablesRow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, StandInMachine.Memory());

        // The basics are up first, each with what it does in words beside it.
        Assert.Equal(["Volume", "Balls per game", "Free play"], Names(window));
        Assert.Contains("How many balls each player gets in a game.", window.ShownTexts());
        Assert.Contains("40 of 63", window.ShownTexts());
        var tip = (string)ToolTip.GetTip(Row(window, "Balls per game").Shown<StackPanel>().First(panel => ToolTip.GetTip(panel) is string))!;
        Assert.Contains("How many balls each player gets in a game.", tip);
        Assert.Contains("The maker set it to: 3.", tip);
        Assert.Contains("The machine's own name for it: Balls Per Game", tip);
        var save = window.FindControl<Button>("Save")!;
        Assert.False(save.IsEffectivelyEnabled);

        // A change is marked, counted, and nothing is written until it is saved.
        Pick(window, "Balls per game", "5");
        Pick(window, "Free play", "Yes");
        Row(window, "Volume").Shown<Slider>().Single().Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Ui.Pump(0.1);
        Assert.Contains("41 of 63", window.ShownTexts());
        Assert.Equal("3 changes, not saved yet", window.FindControl<TextBlock>("ChangeText")!.Text);
        Assert.Equal(["Was: 40", "Was: 3", "Was: No"], window.Shown<TextBlock>("was").Select(text => text.Text));
        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath(rig)));

        // One of them is taken back.
        Ui.Click(window, Row(window, "Free play").Shown<Button>("undo").Single());
        Assert.Equal("2 changes, not saved yet", window.FindControl<TextBlock>("ChangeText")!.Text);

        Ui.Click(window, save);
        Assert.True(Ui.PumpUntil(() => Status(window)?.StartsWith("Saved. The 2 changes will be there the next time you play.", StringComparison.Ordinal) == true), Status(window));
        var saved = File.ReadAllBytes(MemoryPath(rig));
        Assert.Equal((41, 5, 0), (saved[0], saved[2], saved[4]));
        Assert.Equal((byte)~saved[0], saved[1]);
        Assert.Single(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(MemoryPath(rig))!, "before-changes")));
        Assert.Empty(window.Shown<TextBlock>("was"));
        Assert.False(save.IsEffectivelyEnabled);

        // The maker's own setting is one press away.
        var factory = Row(window, "Balls per game").Shown<Button>("factory").Single();
        Assert.Equal("Maker's setting: 3", factory.Content);
        Ui.Click(window, factory);
        Assert.Equal("1 change, not saved yet", window.FindControl<TextBlock>("ChangeText")!.Text);
    });

    [Fact]
    public Task HeadingsAndTheSearchFindASettingByWhatItDoes() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, StandInMachine.Memory());
        var pages = window.FindControl<ListBox>("PageList")!;
        Assert.Equal(["Volume", "The basics", "Free games and extra balls", "High scores", "How this game plays", "The real machine's hardware"], Model(window).Pages.Select(page => page.Title));

        Ui.Click(window, pages.Shown<ListBoxItem>()[4]);
        Assert.Equal(["Wozzle Kick Style"], Names(window));
        Assert.Contains("A setting of this game's own. The machine's menu calls it \"Wozzle Kick Style\", and doesn't say more about it.", window.ShownTexts());
        Ui.Click(window, pages.Shown<ListBoxItem>()[5]);
        Assert.Contains("These were made for the real machine's parts. Most make no difference in Visual Pinball.", window.ShownTexts());

        // Words from the explanation find it, and so does the maker's own short label.
        window.FindControl<TextBox>("FindBox")!.Focus();
        window.KeyTextInput("without putting in coins");
        Assert.True(Ui.PumpUntil(() => Names(window).SequenceEqual(["Free play"])), string.Join(" | ", Names(window)));
        window.FindControl<TextBox>("FindBox")!.Text = "";
        window.KeyTextInput("B.I.P.");
        Assert.True(Ui.PumpUntil(() => Names(window).SequenceEqual(["Most extra balls won on one ball"])));
        window.FindControl<TextBox>("FindBox")!.Text = "";
        window.KeyTextInput("zebra");
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("ShownTitle")!.Text == "Nothing here is about \"zebra\""));

        // A heading ends the search.
        Ui.Click(window, pages.Shown<ListBoxItem>()[3]);
        Assert.Equal(["Best score after a reset"], Names(window));
        Assert.Equal("", window.FindControl<TextBox>("FindBox")!.Text);
    });

    private static void RightClick(Window window, Control control)
    {
        var point = control.TranslatePoint(new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        Ui.Pump(0.2);
    }

    private static ContextMenu? Menu(Window window) =>
        window.All<Control>().Select(control => control.ContextMenu).Append(Opened).FirstOrDefault(menu => menu?.IsOpen == true);

    private static ContextMenu? Opened { get; set; }

    [Fact]
    public Task ARightClickOnATableOffersItsPreferences() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", StandInMachine.Script());
        rig.AddTable("fifth a", "Sample Table 0005 (Eastwick 1975).vpx", StandInMachine.Script());
        rig.AddTable("fifth b", "Sample Table 0005 (Eastwick 1975) v2.vpx", StandInMachine.Script());
        using var watch = ContextMenu.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) => Opened = menu);
        var main = rig.OpenMain();
        var asked = new List<string>();
        rig.Services.OpenPreferences = table =>
        {
            asked.Add(table.Name);
            return Task.CompletedTask;
        };
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count(card => card.Shown<Border>("badge").Count == 1) == 2));
        static List<string?> Entries(ItemsControl menu) => menu.Items.OfType<MenuItem>().Select(item => item.Header is TextBlock text ? text.Text : item.Header as string).ToList();

        // On a card in the grid: the game is picked, and its table's preferences are one entry away.
        RightClick(main, BrowseWindowTests.Card(main, 2));
        Assert.Equal("Sample Table 0003", ((MainViewModel)main.DataContext!).Selected!.Title);
        var menu = Menu(main)!;
        Assert.Equal(["View table", "Play", "Preferences…", "Add to favorites", "Choose its game…", "Show folder", "Remove…"], Entries(menu));
        Assert.False(main.FindControl<Grid>("TablePage")!.IsVisible);
        menu.Items.OfType<MenuItem>().ElementAt(2).Command!.Execute(null);
        Ui.Pump(0.1);
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)"], asked);
        menu.Close();

        // "View table" gives it the whole window, where the table's own row has the same menu.
        menu.Items.OfType<MenuItem>().First().Command!.Execute(null);
        Ui.Pump(0.1);
        Assert.True(main.FindControl<Grid>("TablePage")!.IsVisible);
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        var row = detail.Shown<Button>("launch").Single();
        row.BringIntoView();
        Ui.Pump(0.1);
        RightClick(main, row);
        Assert.Equal(["Play", "Preferences…", "Add to favorites", "Choose its game…", "Show folder", "Remove…"], Entries(Menu(main)!));
        Menu(main)!.Close();

        // A game with two tables names them; a game the player has none of can only be looked at.
        RightClick(main, BrowseWindowTests.Card(main, 4));
        menu = Menu(main)!;
        Assert.Equal(["Sample Table 0005 (Eastwick 1975)", "Sample Table 0005 (Eastwick 1975) v2", "View table"], Entries(menu).Order());
        Assert.Equal(["Play", "Preferences…", "Add to favorites", "Make primary table", "Choose its game…", "Show folder", "Remove…"], Entries(menu.Items.OfType<MenuItem>().Last()));
        menu.Close();
        Opened = null;
        RightClick(main, BrowseWindowTests.Card(main, 0));
        Assert.Equal(["View table"], Entries(Menu(main)!));
    });

    [Fact]
    public Task LookingAtSettingsChangesNone() => Ui.Run(() =>
    {
        // Every kind of setting, each standing somewhere other than at its first choice.
        var memory = StandInMachine.Memory();
        (memory[4], memory[5]) = (1, 254);
        (memory[^6], memory[^5], memory[^3]) = (0x4D, 0x80, 0x02);
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, memory, StandInMachine.Script(withForm: true));
        var pages = window.FindControl<ListBox>("PageList")!;
        foreach (var turn in new[] { 0, 1 })
        {
            for (var page = 0; page < Model(window).Pages.Count; page++)
            {
                Ui.Click(window, pages.Shown<ListBoxItem>()[page]);
                Ui.Pump(0.1);
                Assert.True(Model(window).ChangeCount == 0, $"round {turn}, {Model(window).Pages[page].Title}: " + string.Join(", ", Model(window).Shown.Where(row => row.IsChanged).Select(row => row.Name + " " + row.WasText)));
            }
        }

        // What the lists show is what the machine has.
        Ui.Click(window, pages.Shown<ListBoxItem>()[1]);
        Assert.Equal("Yes", ((VpxStudio.Core.Firmware.SettingOption)Row(window, "Free play").Shown<ComboBox>().Single().SelectedItem!).Text);

        // One change is one change, wherever the player looks next.
        Pick(window, "Balls per game", "4");
        for (var page = 0; page < Model(window).Pages.Count; page++)
        {
            Ui.Click(window, pages.Shown<ListBoxItem>()[page]);
            Ui.Pump(0.1);
        }

        Assert.Equal(1, Model(window).ChangeCount);
    });

    [Fact]
    public Task ATypedScoreBecomesOneTheMachineCanKeep() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, StandInMachine.Memory());
        Ui.Click(window, window.FindControl<ListBox>("PageList")!.Shown<ListBoxItem>()[3]);
        var number = window.Shown<NumericUpDown>().Single();
        Assert.Equal(75_000_000, number.Value);
        number.Value = 82_400_000;
        Ui.Pump(0.1);
        Assert.Equal(82_000_000, number.Value);
        number.Value = null;
        Ui.Pump(0.1);
        Assert.Equal(82_000_000, Model(window).Shown.Single().Stored);
    });

    [Fact]
    public Task NothingIsSavedWhileVisualPinballIsOpenOrOverANewerGame() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, StandInMachine.Memory());
        Pick(window, "Balls per game", "4");
        rig.VisualPinballRunning = true;
        Ui.Click(window, window.FindControl<Button>("Save")!);
        Assert.True(Ui.PumpUntil(() => Status(window)?.StartsWith("Visual Pinball is running. Close it first", StringComparison.Ordinal) == true), Status(window));
        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath(rig)));

        // The change is still there to save, but the machine has written its memory since.
        rig.VisualPinballRunning = false;
        var played = StandInMachine.Memory();
        played[0x39] = 1;
        File.WriteAllBytes(MemoryPath(rig), played);

        // The words are there a moment before the first save is over, and a press that comes before that is not taken.
        Assert.True(Ui.PumpUntil(() => !Model(window).SaveCommand.IsRunning && window.FindControl<Button>("Save")!.IsEffectivelyEnabled));
        Ui.Click(window, window.FindControl<Button>("Save")!);
        Assert.True(Ui.PumpUntil(() => Status(window)?.StartsWith("The table has been played since", StringComparison.Ordinal) == true),
            $"{Status(window)} (saving: {Model(window).SaveCommand.IsRunning}, changes: {Model(window).ChangeCount}, button on: {window.FindControl<Button>("Save")!.IsEffectivelyEnabled}, Visual Pinball running: {rig.VisualPinballRunning})");
        Assert.Equal(played, File.ReadAllBytes(MemoryPath(rig)));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
        rig.Services.EndPlaying();
    });

    [Fact]
    public Task ClosingWithChangesAsksFirst() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, StandInMachine.Memory());
        Pick(window, "Free play", "Yes");
        window.Close();
        Ui.Pump(0.1);
        Assert.True(window.IsVisible);
        Assert.Equal("1 change, not saved yet. Close anyway?", window.FindControl<TextBlock>("DiscardText")!.Text);
        Ui.Click(window, window.FindControl<Button>("Discard")!);
        Assert.True(Ui.PumpUntil(() => !window.IsVisible));
        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath(rig)));
    });

    [Fact]
    public Task ATableThatWasNeverPlayedSaysWhatToDo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, memory: null);
        Assert.StartsWith("The machine saves its settings the first time it is turned off, and VPX Studio could not start it for that. Play this table once", window.FindControl<TextBlock>("Reason")!.Text);
        Assert.False(window.FindControl<Button>("Save")!.IsEffectivelyVisible);
    });

    [Fact]
    public Task AMachineThatDoesNotStartInItsFirstRunIsPointedOutBeforeAnyoneTriesToPlayIt() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", StandInMachine.Script());
        var roms = Directory.CreateDirectory(Path.Combine(rig.Tables, Folder, "pinmame", "roms")).FullName;
        File.WriteAllBytes(Path.Combine(roms, StandInMachine.Rom + ".zip"), [1]);
        foreach (var library in new[] { "libpinmame.so", "pinmame64.dll", "libpinmame.dylib" })
        {
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(rig.Program)!, "plugins", "pinmame")).FullName, library), []);
        }

        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));

        // The table was never played. Its machine is started in the background when the app has read the folder, and does not start.
        var runs = 0;
        rig.Services.AllowsFirstRuns = true;
        rig.Services.RunMachine = (_, _, _, _, _) =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult<IReadOnlyList<int>?>(null);
        };
        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("VPX Studio started this machine once without a window, and it did not start. Its ROM may be damaged, or made for another version of the emulator.")), string.Join(" | ", detail.ShownTexts()));

        // It is tried once, not at every look at the folder, and playing is not held up by it.
        _ = rig.Services.RefreshLibrary();
        Ui.Pump(0.5);
        Assert.Equal(1, runs);
        Assert.True(rig.Services.TryBeginPlaying());
        rig.Services.EndPlaying();
    });

    [Fact]
    public Task ATableThatWasNeverPlayedHasItsSettingsAfterASilentFirstRun() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var roms = Directory.CreateDirectory(Path.Combine(rig.Tables, Folder, "pinmame", "roms")).FullName;
        File.WriteAllBytes(Path.Combine(roms, StandInMachine.Rom + ".zip"), [1]);
        foreach (var library in new[] { "libpinmame.so", "pinmame64.dll", "libpinmame.dylib" })
        {
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(rig.Program)!, "plugins", "pinmame")).FullName, library), []);
        }

        var runs = 0;
        rig.Services.AllowsFirstRuns = true;
        rig.Services.RunMachine = (_, rom, folder, _, _) =>
        {
            // What a machine leaves when it is turned off for the first time: its memory and its sound levels.
            Interlocked.Increment(ref runs);
            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInMachine.Memory());
            var levels = new byte[120];
            "MAMECFG"u8.CopyTo(levels);
            levels.AsSpan(levels.Length - 50).Fill(0xFF);
            (levels[^50], levels[^25]) = (100, 100);
            File.WriteAllBytes(Path.Combine(folder, "cfg", rom + ".cfg"), levels);
            return Task.FromResult<IReadOnlyList<int>?>([]);
        };
        var window = Open(rig, memory: null);

        // Nobody played it, and its settings are there all the same.
        Assert.Equal(["Volume", "Balls per game", "Free play"], Names(window));
        Assert.Equal(StandInMachine.Memory(), File.ReadAllBytes(MemoryPath(rig)));
        Assert.Equal(1, runs);
    });

    [Fact]
    public Task ATableThatShowsTheScoreTwiceCanBeToldWhichDisplayToShow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var plugin = Directory.CreateDirectory(Path.Combine(rig.Downloads, "..", "own", "vpx-plugin")).FullName;
        File.WriteAllText(Path.Combine(plugin, OperatingSystem.IsWindows() ? "plugin-vpxstudio-live64.dll" : "plugin-vpxstudio-live.so"), "plugin");
        File.WriteAllText(Path.Combine(plugin, "plugin.cfg"), "[configuration]");
        rig.Services.FindLivePlugin = () => plugin;
        rig.ControlsFile = Path.Combine(plugin, "..", "VPinballX.ini");
        File.WriteAllText(rig.ControlsFile, "[ScoreView]\nScoreViewOutput = 2\n");
        rig.Settings.Update(settings => settings.ShowLive = false);
        const string file = "Sample Table 0003 (Eastwick 1973).vpx";
        var window = Open(rig, StandInMachine.Memory(), prepare: () =>
            File.WriteAllBytes(Path.Combine(rig.Tables, Folder, file), TableFile.WithParts(StandInMachine.Script(), TableFile.Part(4, "DesktopDMD", ("IDMD", 1)))));
        var pages = window.FindControl<ListBox>("PageList")!;
        Assert.Equal(["Volume", "Score display"], pages.Items.OfType<SettingPage>().Take(2).Select(page => page.Title));
        List<RadioButton> Choices() => window.Shown<RadioButton>("display").ToList();
        Assert.True(Ui.PumpUntil(() => Choices().Count == 3));
        Assert.Equal([true, false, false], Choices().Select(choice => choice.IsChecked == true));
        Picture(window, "score-display");

        var settings = Path.Combine(rig.Tables, Folder, Path.ChangeExtension(file, ".ini"));
        Ui.Click(window, Choices()[2]);
        Assert.True(Ui.PumpUntil(() => window.FindControl<ContentControl>("DisplayPart")!.ShownTexts().Any(text => text?.StartsWith("Saved.", StringComparison.Ordinal) == true)));
        Assert.Contains("ScoreViewOutput = 0", File.ReadAllText(settings), StringComparison.Ordinal);
        Ui.Click(window, Choices()[1]);
        Assert.True(Ui.PumpUntil(() => File.ReadAllText(settings).Contains("HideTableDisplay = 1", StringComparison.Ordinal)));
        Assert.DoesNotContain("ScoreViewOutput", File.ReadAllText(settings), StringComparison.Ordinal);

        // The game is started with the script, and with the plugin that runs it, although achievements during a game are off.
        var table = new VpxStudio.Core.Library.LocalTable(Path.Combine(rig.Tables, Folder, file), [], false, false);
        var script = rig.Services.PrepareDisplay(rig.Program!, table);
        Assert.Contains("[DesktopDMD].Visible = False", File.ReadAllText(script!), StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(Path.GetDirectoryName(rig.Program!)!, "plugins", "vpxstudio-live")));

        // An older Visual Pinball would not know what to do with it.
        Rig.WriteProgram(rig.Program!, VpxStudio.Core.Library.TableDisplays.FirstRevision - 1);
        Assert.Null(rig.Services.PrepareDisplay(rig.Program!, table));
    });

    [Fact]
    public Task ATableWithoutAMachineStillHasItsVolumeThere() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var window = Open(rig, memory: null, script: "Sub Table_Init\r\nEnd Sub\r\n");

        // Only the playfield makes a sound that Visual Pinball can turn up or down for it, and the window says why the rest is not there.
        Assert.Equal(["Volume"], window.FindControl<ListBox>("PageList")!.Items.OfType<SettingPage>().Select(page => page.Title));
        Assert.Equal(["The playfield's sounds"], window.Shown<TextBlock>("name").Select(text => text.Text));
        Assert.StartsWith("This table doesn't run a real machine's software", window.FindControl<TextBlock>("Reason")!.Text);
        Assert.False(window.FindControl<Button>("Save")!.IsEffectivelyVisible);
    });

    [Fact]
    public Task AMachineTheEmulatorPlaysSoftlyIsPointedOutAndTurnedUpWithOnePress() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", StandInMachine.Script());
        StandInMachine.WriteMaps(rig.Program);
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath(rig))!);
        File.WriteAllBytes(MemoryPath(rig), StandInMachine.Memory());
        var levels = Path.Combine(rig.Tables, Folder, "pinmame", "cfg", StandInMachine.Rom + ".cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(levels)!);
        var file = new byte[120];
        "MAMECFG"u8.CopyTo(file);
        file.AsSpan(file.Length - 50).Fill(0xFF);
        (file[^50], file[^25]) = (20, 20);
        File.WriteAllBytes(levels, file);

        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 1), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("The emulator plays this machine's sound at 20% of what it could, so it is much quieter than your other tables. Machines of its age had a volume knob inside and no setting for it.", detail.ShownTexts());
        Assert.Equal("Turn it up", ((TextBlock)detail.Shown<Button>("fix").Single().Content!).Text);
        Picture(main, "soft-sound");

        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("The machine's sound is turned up. You can change it under Preferences, on the Volume page.")), string.Join(" | ", detail.ShownTexts()));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("fix").Count == 0), string.Join(" | ", detail.ShownTexts()));
        Assert.DoesNotContain(detail.ShownTexts(), text => text?.StartsWith("The emulator plays this machine's sound", StringComparison.Ordinal) == true);
        Assert.Equal(100, File.ReadAllBytes(levels)[^25]);
        Assert.Empty(detail.Shown<Button>("fix"));
    });

    [Fact]
    public Task ASoundSetCanBeTurnedOffAndOnAndHasAVolumeOfItsOwn() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var place = Path.Combine(rig.Tables, Folder, "altsound");
        Directory.CreateDirectory(Path.Combine(place, StandInMachine.Rom));
        File.WriteAllText(Path.Combine(place, StandInMachine.Rom, "altsound.csv"), "x");
        var ini = Path.Combine(rig.Tables, Folder, "Sample Table 0003 (Eastwick 1973).ini");
        var window = Open(rig, StandInMachine.Memory());
        window.FindControl<ListBox>("PageList")!.SelectedIndex = 0;
        CheckBox Box() => window.Shown<CheckBox>().Single(one => one.Name == "SoundSetBox");
        string? Text(string name) => window.Shown<TextBlock>().SingleOrDefault(text => text.Name == name)?.Text;
        Assert.True(Ui.PumpUntil(() => window.Shown<CheckBox>().Any(one => one.Name == "SoundSetBox")));
        Assert.True(Box().IsChecked);
        Assert.Contains("The sound set's volume", Names(window));
        Picture(window, "sound-set");

        // The slider is for what plays.
        window.Shown<Slider>().Single(one => one.Name == "MachineVolume").Focus();
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        Assert.True(Ui.PumpUntil(() => File.Exists(ini) && File.ReadAllText(ini).Contains("AudioSource.AltSound.Gain = 2", StringComparison.Ordinal)));

        Ui.Click(window, Box());
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus") == "The sound set is off, and the machine's own sound is back."), Text("SoundStatus"));
        Assert.False(Box().IsChecked);
        Assert.Equal("100%", Text("MachineVolumeText"));
        Assert.Contains("The machine's sound", Names(window));
        Assert.True(File.Exists(Path.Combine(place, StandInMachine.Rom + " (off)", "altsound.csv")));

        // While Visual Pinball runs it has the files open, so nothing is moved.
        rig.Services.IsVisualPinballRunning = () => true;
        Ui.Click(window, Box());
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus")!.StartsWith("Visual Pinball is running.", StringComparison.Ordinal)));
        Assert.False(Box().IsChecked);
        rig.Services.IsVisualPinballRunning = () => false;
        Ui.Click(window, Box());
        Assert.True(Ui.PumpUntil(() => Directory.Exists(Path.Combine(place, StandInMachine.Rom))));
        Assert.True(Ui.PumpUntil(() => Text("MachineVolumeText") == "200%"));
    });

    [Fact]
    public Task AMachineTheEmulatorStartsSoftCanBeTurnedUpFurther() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));

        // The emulator's own file for the machine: one sound channel, at a fifth of what it can be.
        var levels = Path.Combine(rig.Tables, Folder, "pinmame", "cfg", StandInMachine.Rom + ".cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(levels)!);
        var file = new byte[120];
        "MAMECFG"u8.CopyTo(file);
        file.AsSpan(file.Length - 50).Fill(0xFF);
        (file[^50], file[^25]) = (20, 20);
        File.WriteAllBytes(levels, file);
        var window = Open(rig, StandInMachine.Memory());
        window.FindControl<ListBox>("PageList")!.SelectedIndex = 0;
        Ui.Pump(0.2);
        var slider = window.Shown<Slider>().Single(one => one.Name == "MachineVolume");
        string? Text(string name) => window.Shown<TextBlock>().SingleOrDefault(text => text.Name == name)?.Text;

        Assert.Equal(500, slider.Maximum);
        Assert.Equal("The emulator starts this machine much softer than most, so it can go up to 500% here without distorting.", Text("MachineVolumeNote"));
        Assert.Equal("100%", Text("MachineVolumeText"));

        // All the way up is the emulator's own doing: the channel is at its top, and Visual Pinball adds nothing.
        slider.Focus();
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        Ui.Pump(0.1);
        Assert.Equal("500%", Text("MachineVolumeText"));
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus") == "Saved. It counts from the next time you start the table."), Text("SoundStatus"));
        Assert.Equal(100, File.ReadAllBytes(levels)[^25]);
        Assert.Contains("AudioSource.PinMAME.Gain = 1", File.ReadAllText(Path.Combine(rig.Tables, Folder, "Sample Table 0003 (Eastwick 1973).ini")));

        // Given back to the volume for all tables, the channel is where the emulator started it.
        Ui.Click(window, window.Shown<Button>().Single(button => button.Name == "MachineVolumeReset"));
        Assert.True(Ui.PumpUntil(() => File.ReadAllBytes(levels)[^25] == 20));
        Assert.Equal("100%", Text("MachineVolumeText"));
    });

    [Fact]
    public Task ATablesVolumeIsTheFirstPageAndIsItsOwnOnceASliderIsMoved() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.ControlsFile = Path.Combine(Path.GetDirectoryName(rig.Program)!, "user", "VPinballX.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(rig.ControlsFile)!);
        File.WriteAllText(rig.ControlsFile, "[Player]\nSoundVolume = 80\nAudioSource.PinMAME.Gain = \n");
        var options = Path.Combine(rig.Tables, Folder, "Sample Table 0003 (Eastwick 1973).ini");
        Directory.CreateDirectory(Path.GetDirectoryName(options)!);
        File.WriteAllText(options, "[Player]\nBallTrailStrength = 0.5\n\n[TableOption]\nDIP___Match_feature = 1\n");
        var window = Open(rig, StandInMachine.Memory());
        var pages = window.FindControl<ListBox>("PageList")!;
        Assert.Equal("Volume", pages.Items.OfType<SettingPage>().First().Title);
        pages.SelectedIndex = 0;
        Ui.Pump(0.2);
        Slider Named(string name) => window.Shown<Slider>().Single(slider => slider.Name == name);
        string? Text(string name) => window.Shown<TextBlock>().SingleOrDefault(text => text.Name == name)?.Text;

        // Until a slider is moved the table goes by what counts for every table, and there is nothing to take back or to save.
        Assert.Equal("Volume", window.FindControl<TextBlock>("ShownTitle")!.Text);
        Assert.Equal(["The machine's sound", "The playfield's sounds"], window.Shown<TextBlock>("name").Select(text => text.Text));
        Assert.Equal(("100%", "80%"), (Text("MachineVolumeText"), Text("PlayfieldVolumeText")));
        Assert.DoesNotContain(window.Shown<Button>(), button => button.Name is "MachineVolumeReset" or "PlayfieldVolumeReset");
        Assert.False(window.FindControl<Button>("Save")!.IsEffectivelyEnabled);
        Picture(window, "preferences-volume");

        // The machine is turned up past what the emulator plays. That is saved by itself, beside what the file had.
        Named("MachineVolume").Focus();
        for (var press = 0; press < 6; press++)
        {
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Ui.Pump(0.03);
        }

        Assert.Equal("130%", Text("MachineVolumeText"));
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus") == "Saved. It counts from the next time you start the table."), Text("SoundStatus"));
        Assert.Equal("[Player]\nBallTrailStrength = 0.5\nAudioSource.PinMAME.Gain = 1.3\n\n[TableOption]\nDIP___Match_feature = 1\n", File.ReadAllText(options));
        Assert.Equal("Same as all tables (100%)", window.Shown<Button>().Single(button => button.Name == "MachineVolumeReset").Content);

        // The playfield is turned down, and then the machine is given back to the volume for all tables.
        Named("PlayfieldVolume").Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Ui.Pump(0.05);
        Assert.True(Ui.PumpUntil(() => File.ReadAllText(options).Contains("SoundVolume = 75", StringComparison.Ordinal)), File.ReadAllText(options));
        Ui.Click(window, window.Shown<Button>().Single(button => button.Name == "MachineVolumeReset"));
        Assert.True(Ui.PumpUntil(() => !File.ReadAllText(options).Contains("Gain", StringComparison.Ordinal)), File.ReadAllText(options));
        Assert.Equal("[Player]\nBallTrailStrength = 0.5\nSoundVolume = 75\n\n[TableOption]\nDIP___Match_feature = 1\n", File.ReadAllText(options));
        Assert.Equal("100%", Text("MachineVolumeText"));

        // While Visual Pinball runs nothing is written: it would put back what it had when the table closes.
        rig.VisualPinballRunning = true;
        Named("PlayfieldVolume").Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.True(Ui.PumpUntil(() => Text("SoundStatus")?.StartsWith("Visual Pinball is running.", StringComparison.Ordinal) == true), Text("SoundStatus"));
        Assert.Contains("SoundVolume = 75", File.ReadAllText(options));

        // The machine's own settings are on the pages after it.
        pages.SelectedIndex = 1;
        Ui.Pump(0.2);
        Assert.Equal(["Volume", "Balls per game", "Free play"], Names(window));
        Assert.DoesNotContain(window.Shown<Slider>(), slider => slider.Name is "MachineVolume" or "PlayfieldVolume");
    });

    /// <summary>
    /// Pictures of the window for looking at the design, taken only when asked: VPXSTUDIO_SHOT is a folder,
    /// VPXSTUDIO_SHOT_MACHINE a table file to read (a copy, with its memory), VPXSTUDIO_SHOT_PROGRAM a Visual Pinball.
    /// </summary>
    [Fact]
    public Task SavesPicturesOfTheMachineSettingsWhenAsked() => Ui.Run(() =>
    {
        var (shots, table, program) = (Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT"), Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_MACHINE"), Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT_PROGRAM"));
        if (string.IsNullOrEmpty(shots) || string.IsNullOrEmpty(table) || string.IsNullOrEmpty(program))
        {
            return;
        }

        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Settings.Update(settings => settings.VisualPinballPath = program);
        var found = VpxStudio.Core.Library.TableScanner.Scan(Path.GetDirectoryName(table)!).Single(entry => entry.TablePath == table);
        var model = new MachineSettingsViewModel(rig.Services, found);
        var window = Ui.Show(new MachineSettingsWindow { DataContext = model });
        Ui.Wait(model.LoadAsync());
        void Shoot(string name)
        {
            Ui.Pump(0.3);
            BrowseWindowTests.Save(window, Path.Combine(shots, name + ".png"));
        }

        Shoot("machine-basics");
        var changed = model.Shown.First(row => row.IsChoice && row.Options.Count > 1);
        changed.Choice = changed.Options.First(option => option.Value != changed.Stored);
        Shoot("machine-changed");
        for (var page = 1; page < model.Pages.Count; page++)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            model.Page = model.Pages[page];
            Ui.Pump(0.01);
            TestContext.Current.TestOutputHelper?.WriteLine($"{model.Pages[page].Title}: {model.Shown.Count} settings in {timer.ElapsedMilliseconds} ms");
            Shoot("machine-page-" + page);
        }

        // Whatever the machine, one change is one change after every page has been looked at.
        Assert.Equal(1, model.ChangeCount);
    });

    /// <summary>A picture for looking at the design, taken only when VPXSTUDIO_SHOT names a folder.</summary>
    internal static void Picture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("VPXSTUDIO_SHOT") is { Length: > 0 } shots)
        {
            Ui.Pump(0.4);
            BrowseWindowTests.Save(window, Path.Combine(shots, name + ".png"));
        }
    }

    /// <summary>A stand-in for the machine that gets through its setup once it is let go.</summary>
    private sealed class SetupMachine
    {
        public TaskCompletionSource Go { get; } = new();
        public byte Credits { get; set; } = 2;

        public async Task<IReadOnlyList<int>?> RunAsync(string library, string rom, string folder, IReadOnlyList<VpxStudio.Core.Firmware.MachineStep> steps, CancellationToken cancel)
        {
            await Go.Task.WaitAsync(cancel);
            if (steps.Any(step => step.What == "read"))
            {
                return [0, Credits];
            }

            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInMenu.Memory());
            return [];
        }
    }

    /// <summary>A table whose machine was never set up, shown in the main window.</summary>
    private static (MainWindow Main, ScrollViewer Detail, string Memory) OpenNeverSetUp(Rig rig, SetupMachine machine)
    {
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", StandInMenu.Script());
        StandInMenu.WriteMaps(rig.Program);
        StandInMenu.WriteArchive(Path.Combine(rig.Tables, Folder, "pinmame", "roms", StandInMenu.Rom + ".zip"));
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        rig.Services.RunMachine = machine.RunAsync;
        var main = rig.OpenMain();
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("setup").Count == 1), string.Join(" | ", detail.ShownTexts()));
        return (main, detail, Path.Combine(rig.Tables, Folder, "pinmame", "nvram", StandInMenu.Rom + ".nv"));
    }

    [Fact]
    public Task AMachineThatTakesNoCoinsIsSetUpAlongWithItsRom() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        rig.AddTable(Folder, "Sample Table 0003 (Eastwick 1973).vpx", StandInMenu.Script());
        StandInMenu.WriteMaps(rig.Program);
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        var machine = new SetupMachine();
        machine.Go.SetResult();
        rig.Services.RunMachine = machine.RunAsync;
        var main = rig.OpenMain();
        var bar = main.FindControl<Border>("ArrivalsBar")!;
        List<string?> Lines() => bar.IsEffectivelyVisible ? bar.Shown<TextBlock>("arrival").Select(text => text.Text).ToList() : [];
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 2));

        // The ROM the table asks for lands in the Downloads folder, and installing it is all the user does.
        var name = StandInMenu.Rom + ".zip";
        StandInMenu.WriteArchive(Path.Combine(rig.Downloads, name));
        Assert.True(Ui.PumpUntil(() => Lines().Count == 1), string.Join(" | ", Lines()));
        Ui.Click(main, bar.Shown<Button>().First(button => button.Content as string == "Install it"));
        Assert.True(Ui.PumpUntil(() => Lines().SingleOrDefault()?.StartsWith("Installed", StringComparison.Ordinal) == true), string.Join(" | ", Lines()));
        Assert.Contains("This machine takes no coins until it has been set up, so VPX Studio did that too.", Lines().Single());
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(Path.Combine(rig.Tables, Folder, "pinmame", "nvram", StandInMenu.Rom + ".nv")));

        // The table's own row has nothing left to offer.
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(detail.Shown<Button>("setup"));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task AMachineThatTakesNoCoinsIsSetUpFromTheTablesRow() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var machine = new SetupMachine();
        var (main, detail, memory) = OpenNeverSetUp(rig, machine);
        Assert.Contains("This table won't take coins until it has been set up.", detail.ShownTexts());
        Picture(main, "setup-offered");

        // While it runs there is a way out instead of the button, and no table can be played.
        Ui.Click(main, detail.Shown<Button>("setup").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<Button>("cancelsetup").Count == 1));
        Assert.Empty(detail.Shown<Button>("setup"));
        Picture(main, "setup-running");
        Assert.False(rig.Services.TryBeginPlaying());
        Ui.Click(main, detail.Shown<Button>("cancelsetup").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Stopped. Nothing was changed.")), string.Join(" | ", detail.ShownTexts()));
        Assert.False(File.Exists(memory));

        // Asked again, it is seen through.
        Ui.Click(main, detail.Shown<Button>("setup").Single());
        machine.Go.SetResult();
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("This table is set up. Coins buy credits now.")), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(memory));
        Assert.Empty(detail.Shown<Button>("setup"));
        Assert.DoesNotContain("This table won't take coins until it has been set up.", detail.ShownTexts());
        Picture(main, "setup-done");
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task PreferencesOfferTheSetupAndThenShowTheSettings() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var machine = new SetupMachine { Credits = 0 };
        machine.Go.SetResult();
        var (main, detail, memory) = OpenNeverSetUp(rig, machine);
        MachineSettingsWindow window = null!;
        rig.Services.OpenPreferences = async table =>
        {
            var model = new MachineSettingsViewModel(rig.Services, table);
            window = Ui.Show(new MachineSettingsWindow { DataContext = model });
            await model.LoadAsync();
        };
        Ui.Click(main, detail.Shown<Button>("machine").Single());
        Assert.True(Ui.PumpUntil(() => window?.Shown<Button>("setup").Count == 1));
        Assert.StartsWith("This table won't take coins until its machine has been set up", window.FindControl<TextBlock>("Reason")!.Text);

        Picture(window, "setup-preferences");

        // Coins that still buy nothing leave the table as it was, and it says so.
        Ui.Click(window, window.Shown<Button>("setup").Single());
        Assert.True(Ui.PumpUntil(() => window.Shown<TextBlock>("setupstatus").Any(text => text.Text!.Contains("nothing was changed"))), string.Join(" | ", window.ShownTexts()));
        Assert.False(File.Exists(memory));

        machine.Credits = 3;
        Ui.Click(window, window.Shown<Button>("setup").Single());
        Assert.True(Ui.PumpUntil(() => Model(window) is { IsReady: true, IsLoading: false }), string.Join(" | ", window.ShownTexts()));
        Assert.Equal(["Balls per game", "Tilt warnings", "Free play", "How hard the game is"], Names(window));
    });
}
