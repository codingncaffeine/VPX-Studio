using Avalonia.Controls;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.Core.Vpx;
using VpxStudio.Tests.Shared;

namespace VpxStudio.App.Tests;

public sealed class ReadyVpmuWindowTests
{
    private static readonly VpmuRelease Newest = new(new Version(1, 4, 3), new Uri("https://files.example/vpmu"), "vpmu.tar.gz", 1, "00");

    /// <summary>What the installer leaves behind, for a version.</summary>
    private static void Put(string settingsFile, Version version)
    {
        var folder = Path.Combine(Path.GetDirectoryName(settingsFile)!, "plugins", "vpmu");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.cfg"), $"version = \"{version}\"\n");
        File.WriteAllText(settingsFile, "[Plugin.VPMU]\nEnable = 1\n");
    }

    private static Rig Start()
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(30)), programRevision: 7482) { Latest = Rig.Release(7482, "Visual Pinball X 10.9.0") };
        rig.ControlsFile = Path.Combine(Path.GetDirectoryName(rig.Program)!, "user", "VPinballX.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(rig.ControlsFile)!);
        File.WriteAllText(rig.ControlsFile, "");
        rig.Services.LatestVpmu = _ => Task.FromResult<VpmuRelease?>(Newest);
        rig.Services.InstallVpmu = (release, _, file, _) =>
        {
            Put(file, release.Version);
            return Task.CompletedTask;
        };
        return rig;
    }

    [Fact]
    public Task ATableGetsItsEmulatorAndItsGameFileFromItsPage() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.AddTable("third", "Sample Table 0003 (Eastwick 1973).vpx", "Const cGameName = \"smpl_116\"\r\nSet Controller = CreateObject(\"VPMU.Controller\")\r\n");
        string? picked = null;
        rig.Services.MakeVpmuGame = (_, software, rom, folder) =>
        {
            if (software == "wrong")
            {
                throw new VpxInstallException("That file is the update for a USB stick.");
            }

            Directory.CreateDirectory(Path.Combine(folder, "pinmame", "roms"));
            File.WriteAllText(Path.Combine(folder, "pinmame", "roms", rom + ".zip"), software);
            return Task.CompletedTask;
        };
        var main = rig.OpenMain();
        rig.Services.PickGameSoftware = () => Task.FromResult(picked);
        var model = (MainViewModel)main.DataContext!;
        Assert.True(Ui.PumpUntil(() => model.Rows.SelectMany(row => row.Cards).ElementAtOrDefault(2) is { NeedsLook: true }));
        var detail = main.FindControl<ScrollViewer>("DetailScroll")!;
        List<string?> Fixes() => detail.Shown<Button>("fix").Select(button => ((TextBlock)button.Content!).Text).ToList();
        Ui.Click(main, BrowseWindowTests.Card(main, 2));
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Install VPMU", "Choose the card image…"]), string.Join(" | ", detail.ShownTexts()));
        MachineSettingsWindowTests.Picture(main, "vpmu-missing");
        Assert.DoesNotContain(detail.ShownTexts(), text => text?.Contains("ROM file", StringComparison.Ordinal) == true);
        Assert.Empty(detail.Shown<Button>("findrom"));
        Assert.Empty(detail.Shown<Button>("fixpage"));

        rig.VisualPinballRunning = true;
        Ui.Click(main, detail.Shown<Button>("fix").First());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("Visual Pinball is running. Close it first.")));
        rig.VisualPinballRunning = false;

        Ui.Click(main, detail.Shown<Button>("fix").First());
        Assert.True(Ui.PumpUntil(() => Fixes() is ["Choose the card image…"]), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("VPMU 1.4.3 is installed.", detail.ShownTexts());

        // Closing the file window without a choice changes nothing.
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Ui.Pump(0.2);
        Assert.Single(Fixes());

        picked = "wrong";
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.ShownTexts().Contains("That file is the update for a USB stick.")), string.Join(" | ", detail.ShownTexts()));

        picked = "right";
        Ui.Click(main, detail.Shown<Button>("fix").Single());
        Assert.True(Ui.PumpUntil(() => detail.Shown<TextBlock>("ready").SingleOrDefault()?.Text == "Ready to play"), string.Join(" | ", detail.ShownTexts()));
        Assert.Contains("smpl_116.zip is made and is in the table's folder.", detail.ShownTexts());
        Assert.Empty(Fixes());
    });

    [Fact]
    public Task TheSettingsInstallAndUpdateIt() => Ui.Run(() =>
    {
        using var rig = Start();
        rig.OpenMain();
        var settings = rig.OpenSettings(SettingsTab.VisualPinball);
        string? Text(string name) => settings.FindControl<TextBlock>(name)!.Text;
        var install = settings.FindControl<Button>("VpmuInstall")!;
        var remove = settings.FindControl<Button>("VpmuRemove")!;
        Assert.True(Ui.PumpUntil(() => install.IsEffectivelyVisible));
        Assert.Equal("VPMU is not installed.", Text("VpmuInstalled"));
        Assert.Equal("Install VPMU", install.Content as string);
        Assert.False(remove.IsEffectivelyVisible);
        MachineSettingsWindowTests.Picture(settings, "vpmu-settings");

        Ui.Click(settings, install);
        Assert.True(Ui.PumpUntil(() => Text("VpmuStatus") == "VPMU 1.4.3 is installed."), Text("VpmuStatus"));
        Assert.Equal("Installed: VPMU 1.4.3.", Text("VpmuInstalled"));
        Assert.False(install.IsEffectivelyVisible);
        Assert.True(remove.IsEffectivelyVisible);

        Put(rig.ControlsFile!, new Version(1, 2, 0));
        Ui.Click(settings, settings.FindControl<Button>("VpmuCheck")!);
        Assert.True(Ui.PumpUntil(() => install.IsEffectivelyVisible));
        Assert.Equal("Update to 1.4.3", install.Content as string);
    });
}
