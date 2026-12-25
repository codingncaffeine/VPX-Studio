using Avalonia.Controls;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Library;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class ReadyWindowTests
{
    private const string Folder = "third";
    private const string FileName = "Sample Table 0003 (Eastwick 1973).vpx";

    private static void Prepare(Rig rig, string asked, string there)
    {
        rig.AddTable(Folder, FileName, TableFile.ScriptFor(asked));
        var roms = Path.Combine(rig.Tables, Folder, "pinmame", "roms");
        Directory.CreateDirectory(roms);
        File.WriteAllBytes(Path.Combine(roms, there + ".zip"), []);
        StandInMachine.WriteMaps(rig.Program, "smpl_200");
        var memory = StandInMachine.Memory();
        (memory[0], memory[1]) = (0, 0xFF);
        var path = Path.Combine(rig.Tables, Folder, "pinmame", "nvram", "smpl_200.nv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, memory);
        Directory.CreateDirectory(Path.GetDirectoryName(RomCatalog.PathFor(rig.Program))!);
        File.WriteAllText(RomCatalog.PathFor(rig.Program), """{ "drivers": [ { "id": "smpl_200", "description": "Sample (2.00)", "manufacturer": "Eastwick", "root_driver": "smpl_200" } ] }""");
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
    }

    private static GameCard? Third(MainViewModel model) => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2);

    private static string Says(ScrollViewer detail) => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text ?? "";

    private static List<string?> Fixes(ScrollViewer detail) => detail.Shown<Button>("fix").Select(button => ((TextBlock)button.Content!).Text).ToList();

    [Fact]
    public Task WhatWouldSpoilAGameIsShownAndFixedOnTheTablesPage() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        Prepare(rig, "smpl", "smpl_200");
        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => Third(model) is { NeedsLook: true }));
        MachineSettingsWindowTests.Picture(main, "ready-card");
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => Fixes(detail) is ["Use smpl_200.zip"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Equal("Look at this before you play", Says(detail));
        MachineSettingsWindowTests.Picture(main, "ready-rom");

        // While Visual Pinball is open nothing is written.
        rig.VisualPinballRunning = true;
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Visual Pinball is running. Close it first.")));
        Assert.False(File.Exists(Path.Combine(rig.Tables, Folder, Path.ChangeExtension(FileName, ".vbs"))));
        rig.VisualPinballRunning = false;

        // With the right ROM the machine's memory is found too, and its volume turns out to be at zero.
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => Fixes(detail) is ["Turn it up"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("The machine's volume is at zero, so it makes no sound.", detail.ShownTexts());

        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => Says(detail) == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.Empty(Fixes(detail));
        Assert.Contains("The volume is turned up.", detail.ShownTexts());
        MachineSettingsWindowTests.Picture(main, "ready");
        Assert.False(Third(model)!.NeedsLook);
    });

    [Fact]
    public Task TheTablesThatNeedALookCanBeListed() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        Prepare(rig, "smpl", "smpl_200");
        rig.AddTable("fourth", "Sample Table 0004 (Northwind 1974).vpx", "Sub Table_Init\r\nEnd Sub\r\n");
        var main = rig.OpenMain();
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => Third(model) is { NeedsLook: true }));

        model.Show = 3;

        Assert.True(Ui.PumpUntil(() => model.ResultText == "1 table"), model.ResultText);
        Assert.Equal("Sample Table 0003", model.Rows.Single().Cards.Single().Name);
        MachineSettingsWindowTests.Picture(main, "ready-list");
    });
}
