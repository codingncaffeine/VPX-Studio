using Avalonia.Controls;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Firmware;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

/// <summary>The window that puts right on all tables at once what takes one press on each table's page.</summary>
public sealed class FixAllWindowTests
{
    /// <summary>Two tables with something to put right: a machine that was never set up, and one the emulator plays softly.</summary>
    private static (string Memory, string Levels) Prepare(Rig rig)
    {
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", StandInMenu.Script());
        StandInMenu.WriteMaps(rig.Program);
        StandInMenu.WriteArchive(Path.Combine(rig.Tables, "third", "pinmame", "roms", StandInMenu.Rom + ".zip"));
        rig.AddTable("fifth", "Sample Table 0005 (Eastwick 1975).vpx", StandInMachine.Script());
        var levels = Path.Combine(rig.Tables, "fifth", "pinmame", "cfg", StandInMachine.Rom + ".cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(levels)!);
        var file = new byte[120];
        "MAMECFG"u8.CopyTo(file);
        file.AsSpan(file.Length - 50).Fill(0xFF);
        (file[^50], file[^25]) = (20, 20);
        File.WriteAllBytes(levels, file);
        rig.Settings.Update(settings => settings.VisualPinballPath = Rig.WriteProgram(rig.Program, 7328));
        rig.Services.RunMachine = (_, rom, folder, steps, _) =>
        {
            // The machine gets through its setup, and coins buy credits afterwards.
            if (steps.Any(step => step.What == "read"))
            {
                return Task.FromResult<IReadOnlyList<int>?>([0, 2]);
            }

            File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInMenu.Memory());
            return Task.FromResult<IReadOnlyList<int>?>([]);
        };
        return (Path.Combine(rig.Tables, "third", "pinmame", "nvram", StandInMenu.Rom + ".nv"), levels);
    }

    private static MaintenanceWindow Open(Rig rig, MainWindow main, string expected)
    {
        MaintenanceWindow? opened = null;
        rig.Services.OpenFixAll = () =>
        {
            opened = Ui.Show(new MaintenanceWindow { DataContext = new MaintenanceViewModel(rig.Services) });
            return Task.CompletedTask;
        };
        var button = main.FindControl<Button>("FixAllButton")!;
        Assert.True(Ui.PumpUntil(() => button.IsEffectivelyVisible && button.Content as string == expected), button.Content as string);
        Ui.Click(main, button);
        Assert.True(Ui.PumpUntil(() => opened is not null));
        Ui.Pump(0.2);
        return opened!;
    }

    [Fact]
    public Task EverythingThatTakesOnePressIsPutRightOnAllTablesAtOnce() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (memory, levels) = Prepare(rig);
        var main = rig.OpenMain();
        var window = Open(rig, main, "Fix 2 things");

        // What is about to happen is there to read first, and nothing has happened yet.
        Assert.Equal("2 things to put right on 2 tables. Each one is what a press on the table's own page would do, and the files as they were are kept.", window.FindControl<TextBlock>("FixSummary")!.Text);
        Assert.Equal(["Sample Table 0003 (Eastwick 1973)", "Sample Table 0005 (Eastwick 1975)"], window.Shown<TextBlock>("name").Select(text => text.Text));
        Assert.Equal(["Set the machine up", "Turn the machine's sound up"], window.Shown<TextBlock>("what").Select(text => text.Text));
        Assert.Empty(window.Shown<TextBlock>("fixstate"));
        Assert.False(File.Exists(memory));
        MachineSettingsWindowTests.Picture(window, "fix-all");

        Ui.Click(window, window.FindControl<Button>("FixStart")!);
        Assert.True(Ui.PumpUntil(() => window.FindControl<TextBlock>("FixSummary")!.Text == "2 things were put right."), window.FindControl<TextBlock>("FixSummary")!.Text);
        Assert.Equal(["Done", "Done"], window.Shown<TextBlock>("fixstate").Select(text => text.Text));
        Assert.Equal(StandInMenu.Memory(), File.ReadAllBytes(memory));
        Assert.Equal(100, File.ReadAllBytes(levels)[^25]);
        Assert.False(window.FindControl<Button>("FixStart")!.IsEffectivelyEnabled);

        // With nothing left, the main window stops offering it.
        Assert.True(Ui.PumpUntil(() => main.FindControl<Button>("FixAllButton")!.Content as string == "Maintenance"));
        Assert.True(Ui.PumpUntil(rig.Services.TryBeginPlaying));
    });

    [Fact]
    public Task WhatCouldNotBePutRightSaysWhyAndNothingRunsWhileVisualPinballDoes() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)));
        var (memory, levels) = Prepare(rig);

        // This machine takes no coins after its setup either.
        rig.Services.RunMachine = (_, rom, folder, steps, _) =>
        {
            if (steps.All(step => step.What != "read"))
            {
                File.WriteAllBytes(Path.Combine(folder, "nvram", rom + ".nv"), StandInMenu.Memory());
            }

            return Task.FromResult<IReadOnlyList<int>?>(steps.Any(step => step.What == "read") ? [0, 0] : []);
        };
        var main = rig.OpenMain();
        var window = Open(rig, main, "Fix 2 things");
        var summary = window.FindControl<TextBlock>("FixSummary")!;

        rig.VisualPinballRunning = true;
        Ui.Click(window, window.FindControl<Button>("FixStart")!);
        Assert.True(Ui.PumpUntil(() => summary.Text == "Visual Pinball is running. Close it first."), summary.Text);
        Assert.Equal(20, File.ReadAllBytes(levels)[^25]);

        rig.VisualPinballRunning = false;
        Assert.True(Ui.PumpUntil(() => !((MaintenanceViewModel)window.DataContext!).FixAll.StartCommand.IsRunning && window.FindControl<Button>("FixStart")!.IsEffectivelyEnabled));
        Ui.Pump(0.1);
        Ui.Click(window, window.FindControl<Button>("FixStart")!);
        Assert.True(Ui.PumpUntil(() => summary.Text == "1 thing was put right, and 1 could not be. Its line says why."), summary.Text);
        var states = window.Shown<TextBlock>("fixstate").Select(text => text.Text).ToList();
        Assert.StartsWith("The machine still took no coins after this, so nothing was changed.", states[0]);
        Assert.Equal("Done", states[1]);
        Assert.False(File.Exists(memory));
        Assert.Equal(100, File.ReadAllBytes(levels)[^25]);

        // The one that failed is still there to try again, once the folder has been read again, and still counted in the main window.
        Assert.True(Ui.PumpUntil(() => window.FindControl<Button>("FixStart")!.IsEffectivelyEnabled));
        Assert.True(Ui.PumpUntil(() => main.FindControl<Button>("FixAllButton")!.Content as string == "Fix 1 thing"));
    });
}
