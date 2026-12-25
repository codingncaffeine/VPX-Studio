using Avalonia.Controls;
using VpxStudio.App.Views;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class FirmwareTipsWindowTests
{
    /// <summary>Three games: one whose maker and year say what machine it is, one nothing is known about, one that is not a machine at all.</summary>
    private static VpxStudio.Core.Catalog.GameCatalog Catalog() =>
        VpxStudio.Core.Catalog.GameCatalog.LoadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            [
              { "id": "a", "name": "First Sample", "manufacturer": "Gottlieb", "year": 1993, "type": "SS", "designers": ["Ada Fields"], "updatedAt": 1,
                "tableFiles": [ { "id": "ta", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/a" } ] } ] },
              { "id": "b", "name": "Second Sample", "manufacturer": "Northwind", "year": 2011, "type": "SS", "updatedAt": 1,
                "tableFiles": [ { "id": "tb", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/b" } ] } ] },
              { "id": "c", "name": "Third Sample", "manufacturer": "Gottlieb", "year": 1965, "type": "EM", "updatedAt": 1,
                "tableFiles": [ { "id": "tc", "version": "1.0", "tableFormat": "VPX", "updatedAt": 1, "urls": [ { "url": "https://tables.example/c" } ] } ] }
            ]
            """))).GetAwaiter().GetResult();

    private static ScrollViewer Open(MainWindow window, string title)
    {
        BrowseWindowTests.Back(window);
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(window).Count == 3));
        Ui.Pump(0.2);
        Ui.Click(window, BrowseWindowTests.Cards(window).Single(button => button.All<TextBlock>().Any(text => text.Text == title && text.FontSize == 13)));
        var detail = window.FindControl<ScrollViewer>("DetailScroll")!;
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("DetailTitle")!.Text == title && detail.ShownTexts().Contains("TABLES")));
        return detail;
    }

    private static List<string?> TipTitles(ScrollViewer detail) => detail.Shown<TextBlock>("tip").Select(text => text.Text).ToList();

    [Fact]
    public Task AGameShowsWhatItsMachinesSoftwareNeedsRightUnderItsDesigners() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        var window = rig.OpenMain();
        var detail = Open(window, "First Sample");

        // The steps to take before a first game come first and stand out; the section sits between the designers and the files.
        var texts = detail.ShownTexts();
        Assert.Equal(["Before your first game", "Volume"], TipTitles(detail));
        Assert.Equal("Before your first game", detail.Shown<TextBlock>("first").Single().Text);
        Assert.Equal("For Gottlieb System 3 machines", window.FindControl<TextBlock>("TipsFor")!.Text);
        Assert.Contains("The keys are Visual Pinball's own, unless you changed them.", texts);
        Assert.Equal(["1.", "2.", "3.", "4.", "5."], texts.Where(text => text is { Length: 2 } && text[1] == '.').ToList());
        Assert.Contains("Start the table and press 7 to open the machine's menu.", texts);
        Assert.Contains("Close the table completely and start it again.", texts);
        Assert.Contains("Designed by Ada Fields", window.FindControl<Grid>("TablePage")!.ShownTexts().First(text => text?.Contains("Gottlieb", StringComparison.Ordinal) == true)!, StringComparison.Ordinal);
        Assert.True(texts.IndexOf("TABLE FIRMWARE TIPS") < texts.IndexOf("TABLES"));

        // A game whose machine is not known, and a machine with no electronics, show no such section.
        detail = Open(window, "Second Sample");
        Assert.DoesNotContain("TABLE FIRMWARE TIPS", detail.ShownTexts());
        Assert.Empty(TipTitles(detail));
        detail = Open(window, "Third Sample");
        Assert.DoesNotContain("TABLE FIRMWARE TIPS", detail.ShownTexts());
    });

    [Fact]
    public Task ATableOfYourOwnSaysWhatMachineItIsWhateverTheListSays() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        var window = rig.OpenMain();
        var detail = Open(window, "Second Sample");
        Assert.Empty(TipTitles(detail));

        // The table's script loads the hardware script of one kind of machine: its tips appear once the table is there.
        rig.AddTable("second", "Second Sample (Northwind 2011).vpx", "LoadVPM \"01560000\", \"sam.vbs\", 3.10\r\nConst cGameName = \"smpl_180\"\r\n");
        Ui.Wait(((ViewModels.MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => TipTitles(detail).Count == 2), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal(["Turn the volume up", "The machine's menu"], TipTitles(detail));
        Assert.Empty(detail.Shown<TextBlock>("first"));
        Assert.Equal("For Stern S.A.M. machines", window.FindControl<TextBlock>("TipsFor")!.Text);
        Assert.Contains("These tables often start out very quiet. While the table is waiting for a game, press 9 to turn the volume up and 8 to turn it down.", detail.ShownTexts());

        // A table that emulates no machine has no firmware, whatever the game's maker and year would suggest.
        detail = Open(window, "First Sample");
        Assert.Equal(2, TipTitles(detail).Count);
        rig.AddTable("first", "First Sample (Gottlieb 1993).vpx", "Sub Table_Init\r\nEnd Sub\r\n");
        Ui.Wait(((ViewModels.MainViewModel)window.DataContext!).RefreshLibraryAsync());
        Assert.True(Ui.PumpUntil(() => TipTitles(detail).Count == 0), string.Join(" | ", detail.ShownTexts()));
        Assert.DoesNotContain("TABLE FIRMWARE TIPS", detail.ShownTexts());
    });

    [Fact]
    public Task ATableWithAHardwareScriptOfItsOwnGetsTheTipsForItsRomsMachine() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Catalog()));
        StandInMenu.WriteMaps(rig.Program, "0x06BF");
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        rig.AddTable("second", "Second Sample (Northwind 2011).vpx", StandInMenu.Script().Replace("gts3.vbs", "quillmaker.vbs", StringComparison.Ordinal));
        var window = rig.OpenMain();
        var detail = Open(window, "Second Sample");
        Assert.True(Ui.PumpUntil(() => TipTitles(detail).Count == 2), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal("Before your first game", detail.Shown<TextBlock>("first").Single().Text);
        var texts = detail.ShownTexts();
        Assert.Contains(texts, text => text?.EndsWith("If you'd like to set up the table manually instead, follow these steps.", StringComparison.Ordinal) == true);
        Assert.Equal(["1.", "2.", "3.", "4.", "5."], texts.Where(text => text is { Length: 2 } && text[1] == '.').ToList());
        Assert.DoesNotContain(texts, text => text?.Contains("highlighted", StringComparison.Ordinal) == true);
    });
}
