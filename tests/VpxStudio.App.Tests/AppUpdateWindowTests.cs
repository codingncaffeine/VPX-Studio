using System.Diagnostics;
using Avalonia.Controls;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Updates;

namespace VpxStudio.App.Tests;

public sealed class AppUpdateWindowTests
{
    private static AppRelease Release(string version, bool hasFile = true) => new(AppReleases.Whole(Version.Parse(version)), new Uri("https://github.com/codingncaffeine/VPX-Studio/releases/tag/v" + version),
        hasFile ? new ReleaseFile("x", new Uri("https://github.com/x"), 1, "") : null);

    private static (Rig Rig, MainWindow Window) Open(InstallKind kind, string newest, bool hasFile = true)
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        rig.Services.AppVersion = new Version(1, 0, 0, 0);
        rig.Services.FindInstall = () => new AppInstall(kind, "/nowhere");
        rig.Services.LatestApp = _ => Task.FromResult<AppRelease?>(Release(newest, hasFile));
        return (rig, rig.OpenMain());
    }

    private static T Named<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    [Fact]
    public Task ANewVersionIsOfferedAndInstalled() => Ui.Run(() =>
    {
        var (rig, window) = Open(InstallKind.AppImage, "1.1.0");
        using var _ = rig;
        var gate = new TaskCompletionSource();
        var (tries, restarted) = (0, new List<string>());
        rig.Services.InstallApp = async (_, _, progress) =>
        {
            if (++tries == 1)
            {
                throw new AppUpdateException("It did not work.");
            }

            progress.Report(0.42);
            await gate.Task;
            return new ProcessStartInfo("next");
        };
        rig.Services.Restart = next => restarted.Add(next.FileName);
        Ui.Wait(rig.Services.Update.StartAsync());
        Assert.True(Named<Border>(window, "NoticeBar").IsVisible);
        Assert.Equal("VPX Studio 1.1.0 is out.", Named<TextBlock>(window, "NoticeText").Text);
        Assert.Equal("Update and restart", Named<Button>(window, "NoticeAction").Content);
        Ui.Pump(0.1);
        MachineSettingsWindowTests.Picture(window, "app-update");

        // While a game is on, the app has to stay.
        Assert.True(rig.Services.TryBeginPlaying());
        Ui.Click(window, Named<Button>(window, "NoticeAction"));
        Assert.StartsWith("Visual Pinball is running.", Named<TextBlock>(window, "NoticeText").Text);
        rig.Services.EndPlaying();

        // It can be tried again after it failed.
        Ui.Click(window, Named<Button>(window, "NoticeAction"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>(window, "NoticeText").Text == "It did not work."));
        Ui.Click(window, Named<Button>(window, "NoticeAction"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>(window, "NoticeText").Text!.Contains("42", StringComparison.Ordinal)));
        Assert.False(Named<Button>(window, "NoticeAction").IsVisible);
        Assert.True(rig.Services.IsPlaying);
        gate.SetResult();
        Assert.True(Ui.PumpUntil(() => restarted.Count == 1));
        Assert.Equal("next", restarted.Single());
    });

    [Fact]
    public Task NotNowPutsItAwayAndTheSettingsStillHaveIt() => Ui.Run(() =>
    {
        var (rig, window) = Open(InstallKind.Packaged, "1.0.1", hasFile: false);
        using var _ = rig;
        var opened = new List<Uri>();
        rig.Services.OpenLink = uri =>
        {
            opened.Add(uri);
            return Task.CompletedTask;
        };
        Ui.Wait(rig.Services.Update.StartAsync());
        Assert.Equal("VPX Studio 1.0.1 is out. Update it with your package manager.", Named<TextBlock>(window, "NoticeText").Text);
        Ui.Click(window, Named<Button>(window, "NoticeAction"));
        Assert.EndsWith("/v1.0.1", opened.Single().AbsolutePath, StringComparison.Ordinal);
        Ui.Click(window, Named<Button>(window, "NoticeDismiss"));
        Assert.DoesNotContain("1.0.1", Named<TextBlock>(window, "NoticeText").Text ?? "");

        var model = new SettingsViewModel(rig.Services, VpxStudio.App.Services.SettingsTab.App);
        var settings = Ui.Show(new SettingsWindow { DataContext = model });
        Assert.Equal("You have VPX Studio 1.0.0.", Named<TextBlock>(settings, "AppInstalled").Text);
        Assert.True(Named<Button>(settings, "AppAct").IsVisible);
        Ui.Pump(0.1);
        MachineSettingsWindowTests.Picture(settings, "app-update-settings");
        rig.Services.LatestApp = _ => Task.FromResult<AppRelease?>(Release("1.0.0"));
        Ui.Click(settings, Named<Button>(settings, "AppCheck"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>(settings, "AppStatus").Text == "VPX Studio is up to date."));
        rig.Services.LatestApp = _ => Task.FromException<AppRelease?>(new HttpRequestException("offline"));
        Ui.Click(settings, Named<Button>(settings, "AppCheck"));
        Assert.True(Ui.PumpUntil(() => Named<TextBlock>(settings, "AppStatus").Text!.StartsWith("The newest version could not", StringComparison.Ordinal)));
        Ui.Click(settings, Named<CheckBox>(settings, "AppCheckBox"));
        Assert.True(Ui.PumpUntil(() => rig.Settings.Read(all => all.SkipUpdateCheck)));
    });

    [Fact]
    public Task ADevelopmentBuildSaysByItselfThatThereIsANewVersion() => Ui.Run(() =>
    {
        var (rig, window) = Open(InstallKind.Development, "1.1.0", hasFile: false);
        using var _ = rig;
        Ui.Wait(rig.Services.Update.StartAsync());
        Assert.True(Named<Border>(window, "NoticeBar").IsVisible);
        Assert.Equal("VPX Studio 1.1.0 is out. This is a development build, so it doesn't update itself.", Named<TextBlock>(window, "NoticeText").Text);
        Assert.Equal("See what's new", Named<Button>(window, "NoticeAction").Content);
    });

    [Theory]
    [InlineData(InstallKind.Folder, "1.0.0", false)]
    [InlineData(InstallKind.Folder, "0.9.0", false)]
    [InlineData(InstallKind.Development, "1.0.0", false)]
    [InlineData(InstallKind.Folder, "2.0.0", true)]
    public Task NothingIsSaidWithoutANewerVersionOrWhenThePlayerDoesNotWantTo(InstallKind kind, string newest, bool skips) => Ui.Run(() =>
    {
        var rig = new Rig(_ => Task.FromResult(Rig.Catalog(1)));
        using var _ = rig;
        rig.Settings.Update(settings => settings.SkipUpdateCheck = skips);
        rig.Services.AppVersion = new Version(1, 0, 0, 0);
        rig.Services.FindInstall = () => new AppInstall(kind, "/nowhere");
        rig.Services.LatestApp = _ => Task.FromResult<AppRelease?>(Release(newest));
        Ui.Wait(rig.Services.Update.StartAsync());
        Assert.Equal((false, null), (rig.Services.Update.HasUpdate, rig.Services.Update.Status));
    });
}
