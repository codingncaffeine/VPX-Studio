using Avalonia.Controls;
using VpxStudio.App.Services;
using VpxStudio.App.Views;

namespace VpxStudio.App.Tests;

public sealed class VpxWindowTests
{
    private const string Candidate = "Visual Pinball X 10.9.0 Release Candidate 4";

    private static string? Text(Window window, string name) => window.FindControl<TextBlock>(name)!.Text;

    private static bool Shows(Window window, string name) => window.FindControl<Control>(name)!.IsEffectivelyVisible;

    [Fact]
    public Task ANewerVisualPinballIsAnnouncedAtTheBottomAndInstalledFromTheSettings() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), programRevision: 7328) { Latest = Rig.Release(7482, Candidate) };
        var main = rig.OpenMain();

        Assert.True(Ui.PumpUntil(() => Shows(main, "NoticeBar")), "No notice appeared.");
        Assert.Equal($"{Candidate} is out. You have 10.9.0 build 7328.", Text(main, "NoticeText"));
        Assert.Equal("Update in Settings", main.FindControl<Button>("NoticeAction")!.Content as string);
        Ui.Click(main, main.FindControl<Button>("NoticeAction")!);
        Assert.Equal([SettingsTab.VisualPinball], rig.OpenedSettings);
        Assert.Equal(0, rig.OpenedSetup);

        var settings = rig.OpenSettings(SettingsTab.VisualPinball);
        Assert.True(Ui.PumpUntil(() => Text(settings, "VpxLatest") == $"Newest: {Candidate} (build 7482)."), Text(settings, "VpxLatest"));
        Assert.Equal("Installed: 10.9.0 build 7328.", Text(settings, "VpxInstalled"));
        var update = settings.FindControl<Button>("VpxInstall")!;
        Assert.Equal("Update now", update.Content as string);
        Assert.False(Shows(settings, "VpxFolder"));

        Ui.Click(settings, update);

        Assert.True(
            Ui.PumpUntil(() => Text(settings, "VpxStatus") == "Updated to 10.9.0 build 7482. The version before is kept in the .vpx-studio-previous folder beside it."),
            Text(settings, "VpxStatus"));
        Assert.Equal([Path.GetDirectoryName(rig.Program)!], rig.InstalledInto);
        Assert.Equal("Installed: 10.9.0 build 7482.", Text(settings, "VpxInstalled"));
        Assert.False(update.IsEffectivelyVisible);

        // The main window stops announcing it.
        Assert.True(Ui.PumpUntil(() => !Shows(main, "NoticeBar")));
    });

    [Fact]
    public Task NotNowPutsTheNoticeAway() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), programRevision: 7328) { Latest = Rig.Release(7482, Candidate) };
        var main = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Shows(main, "NoticeBar")));

        Ui.Click(main, main.FindControl<Button>("NoticeDismiss")!);

        Assert.False(Shows(main, "NoticeBar"));
    });

    [Fact]
    public Task AnUpToDateVisualPinballIsNotAnnouncedAndTheSettingsSaySo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), programRevision: 7482) { Latest = Rig.Release(7482, Candidate) };
        var main = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => BrowseWindowTests.Cards(main).Count > 0));
        Ui.Pump(0.3);
        Assert.False(Shows(main, "NoticeBar"));

        var settings = rig.OpenSettings(SettingsTab.VisualPinball);
        Assert.True(Ui.PumpUntil(() => Text(settings, "VpxStatus") == "Visual Pinball is up to date."), Text(settings, "VpxStatus"));
        Assert.False(Shows(settings, "VpxInstall"));

        rig.LatestFails = true;
        Ui.Click(settings, settings.FindControl<Button>("VpxCheck")!);
        Assert.True(Ui.PumpUntil(() => Text(settings, "VpxLatest") == "The newest version could not be looked up. Check your internet connection."), Text(settings, "VpxLatest"));
    });

    [Fact]
    public Task OnAFirstRunWithoutVisualPinballTheSetupIsOfferedOnceAndTheBarKeepsSayingSo() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), withProgram: false) { Latest = Rig.Release(7482, Candidate) };
        var main = rig.OpenMain();

        Assert.True(Ui.PumpUntil(() => rig.OpenedSetup == 1), "The setup was not offered.");
        Assert.True(Ui.PumpUntil(() => Shows(main, "NoticeBar")));
        Assert.Equal("Visual Pinball is not set up yet, so tables cannot be played from here.", Text(main, "NoticeText"));

        Ui.Click(main, main.FindControl<Button>("NoticeAction")!);
        Assert.Equal(2, rig.OpenedSetup);
        Assert.Empty(rig.OpenedSettings);
    });

    [Fact]
    public Task TheSetupWindowDownloadsVisualPinballIntoTheChosenFolder() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), withTablesFolder: false, withProgram: false) { Latest = Rig.Release(7482, Candidate) };
        Ui.Wait(rig.Services.Vpx.CheckAsync());
        var setup = rig.OpenSetupWindow();
        var folder = rig.Services.Vpx.InstallFolder;

        Assert.Equal($"Newest: {Candidate} (build 7482).", Text(setup, "SetupLatest"));
        Assert.Equal(folder, setup.FindControl<TextBox>("SetupFolder")!.Text);
        var download = setup.FindControl<Button>("SetupDownload")!;
        Assert.Equal("Download Visual Pinball", download.Content as string);

        Ui.Click(setup, download);

        Assert.True(Ui.PumpUntil(() => !setup.IsVisible), Text(setup, "SetupStatus"));
        Assert.Equal([folder], rig.InstalledInto);
        Assert.Equal(Path.Combine(folder, Path.GetFileName(rig.Program)), rig.Settings.Read(settings => settings.VisualPinballPath));
        Assert.Equal(Path.Combine(folder, "Tables"), rig.Settings.Read(settings => settings.TablesFolder));
        Assert.True(rig.Services.Vpx.HasProgram);
    });

    [Fact]
    public Task TheSetupWindowTakesAnExistingInstallAndSaysWhenAFolderHasNone() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), withTablesFolder: false, withProgram: false);
        var setup = rig.OpenSetupWindow();
        var viewModel = (ViewModels.SetupViewModel)setup.DataContext!;
        var choose = setup.FindControl<Button>("ChooseExisting")!;

        viewModel.PickExisting = () => Task.FromResult<string?>(rig.Tables);
        Ui.Click(setup, choose);
        Assert.True(Ui.PumpUntil(() => Shows(setup, "ExistingNote")));
        Assert.StartsWith("No Visual Pinball program was found in that folder.", Text(setup, "ExistingNote"));
        Assert.Null(rig.Settings.Read(settings => settings.VisualPinballPath));

        var install = Path.GetDirectoryName(rig.Program)!;
        Directory.CreateDirectory(Path.Combine(install, "Tables"));
        viewModel.PickExisting = () => Task.FromResult<string?>(install);
        Ui.Click(setup, choose);

        Assert.True(Ui.PumpUntil(() => !setup.IsVisible));
        Assert.Equal(rig.Program, rig.Settings.Read(settings => settings.VisualPinballPath));
        Assert.Equal(Path.Combine(install, "Tables"), rig.Settings.Read(settings => settings.TablesFolder));
    });

    [Fact]
    public Task NotNowInTheSetupWindowMeansItIsNotOfferedAgain() => Ui.Run(() =>
    {
        using var rig = new Rig(_ => Task.FromResult(Rig.Catalog(5)), withProgram: false);
        var setup = rig.OpenSetupWindow();

        Ui.Click(setup, setup.FindControl<Button>("NotNow")!);
        Assert.True(Ui.PumpUntil(() => !setup.IsVisible));
        Assert.True(rig.Settings.Read(settings => settings.SetupDismissed));

        var main = rig.OpenMain();
        Assert.True(Ui.PumpUntil(() => Shows(main, "NoticeBar")));
        Ui.Pump(0.3);
        Assert.Equal(0, rig.OpenedSetup);
    });
}
