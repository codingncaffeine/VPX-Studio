using System.Diagnostics;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Downloads;
using VpxStudio.Core.Install;
using VpxStudio.Core.Library;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class DownloadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;
    private readonly Dictionary<SiteId, StandInSite> _sites = KnownSites.All.ToDictionary(site => site.Id, site => new StandInSite(site));
    private readonly InMemorySecretStore _secrets = new();
    private readonly SettingsStore _settings;
    private readonly SiteAccounts _accounts;
    private GameCatalog _catalog = new([]);

    public DownloadTests()
    {
        _settings = SettingsStore.Load(Path.Combine(_root, "config", "settings.json"));
        _accounts = new SiteAccounts(_settings, _secrets, site => _sites[site.Id], Path.Combine(_root, "logs"));
        Directory.CreateDirectory(Tables);
        _settings.Update(settings => settings.TablesFolder = Tables);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Tables => Path.Combine(_root, "Tables");

    private string Work => Path.Combine(_root, "work");

    public void Dispose()
    {
        _accounts.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private async Task<DownloadService> ServiceAsync()
    {
        _catalog = await Sample.CatalogAsync();
        var matcher = new TableMatcher(_catalog);
        return new DownloadService(_accounts, _settings, () => matcher, Work);
    }

    private static Task<IReadOnlyList<RemoteFile>> NoChoice(IReadOnlyList<RemoteFile> files) =>
        throw new InvalidOperationException("No choice was expected.");

    private IEnumerable<string> Installed() =>
        Directory.EnumerateFiles(Tables, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(Tables, path).Replace('\\', '/')).Order(StringComparer.Ordinal);

    private Task<SignInResult> LogInAsync(SiteInfo site) =>
        _accounts.SaveAndSignInAsync(site, StandInSite.Member, StandInSite.Password, Cancel);

    [Fact]
    public async Task ATableAndItsRomEndUpTogetherInANewFolderNamedAfterTheGame()
    {
        var service = await ServiceAsync();
        var tables = _sites[SiteId.VpUniverse];
        var roms = _sites[SiteId.VpForums];
        tables.Files[1] = [("Comet Chasers 2.0.zip", StandInSite.Zip(("Comet Chasers (Northwind 1987) 2.0.vpx", StandInSite.Bytes("table"))))];
        roms.Files[2] = [("comet_l4.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        await LogInAsync(KnownSites.VpUniverse);
        await LogInAsync(KnownSites.VpForums);
        var game = _catalog.Find("g-comet")!;
        var stages = new List<DownloadStage>();

        var rom = await service.RunAsync(new DownloadRequest(game, roms.Page(2), InstallKind.Rom, "comet_l4"), new Immediate(stages), NoChoice, Cancel);
        var table = await service.RunAsync(new DownloadRequest(game, tables.Page(1), InstallKind.Table), null, NoChoice, Cancel);

        var folder = Path.Combine(Tables, "Comet Chasers (Northwind 1987)");
        Assert.Equal(folder, rom.Folder);
        Assert.Equal(folder, table.Folder);
        Assert.Equal(
            [
                "Comet Chasers (Northwind 1987)/Comet Chasers (Northwind 1987) 2.0.info",
                "Comet Chasers (Northwind 1987)/Comet Chasers (Northwind 1987) 2.0.vpx",
                "Comet Chasers (Northwind 1987)/pinmame/roms/comet_l4.zip",
            ],
            Installed());
        Assert.Contains(Path.Combine(folder, "Comet Chasers (Northwind 1987) 2.0.info"), table.Installed);
        Assert.Contains("\"VPSId\": \"g-comet\"", File.ReadAllText(Path.Combine(folder, "Comet Chasers (Northwind 1987) 2.0.info")));
        Assert.Equal(
            [typeof(DownloadStage.Finding), typeof(DownloadStage.Downloading), typeof(DownloadStage.Installing)],
            stages.Select(stage => stage.GetType()).Distinct());
        Assert.False(Directory.Exists(Work) && Directory.EnumerateFileSystemEntries(Work).Any(), "The work folder was not cleaned up.");
    }

    [Fact]
    public async Task ARomGoesBesideTheTableTheUserAlreadyHasWhateverItsFolderIsCalled()
    {
        var service = await ServiceAsync();
        Directory.CreateDirectory(Path.Combine(Tables, "comet"));
        File.WriteAllBytes(Path.Combine(Tables, "comet", "Comet Chasers (Northwind 1987) v1.vpx"), []);
        var site = _sites[SiteId.PinballNirvana];
        site.Files[5] = [("comet_l4.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        await LogInAsync(KnownSites.PinballNirvana);

        await service.RunAsync(new DownloadRequest(_catalog.Find("g-comet")!, site.Page(5), InstallKind.Rom, "comet_l4"), null, NoChoice, Cancel);

        Assert.Equal(["comet/Comet Chasers (Northwind 1987) v1.vpx", "comet/pinmame/roms/comet_l4.zip"], Installed());
    }

    [Fact]
    public async Task WhenAPageOffersSeveralFilesOnlyTheChosenOnesAreInstalled()
    {
        var service = await ServiceAsync();
        var site = _sites[SiteId.VpUniverse];
        site.Files[1] =
        [
            ("Comet Chasers 2.0.zip", StandInSite.Zip(("Comet Chasers 2.0.vpx", StandInSite.Bytes("desktop")))),
            ("Comet Chasers 2.0 VR.zip", StandInSite.Zip(("Comet Chasers 2.0 VR.vpx", StandInSite.Bytes("vr")))),
        ];
        await LogInAsync(KnownSites.VpUniverse);
        IReadOnlyList<RemoteFile>? offered = null;

        await service.RunAsync(
            new DownloadRequest(_catalog.Find("g-comet")!, site.Page(1), InstallKind.Table),
            null,
            files =>
            {
                offered = files;
                return Task.FromResult<IReadOnlyList<RemoteFile>>([files[1]]);
            },
            Cancel);

        Assert.Equal(2, offered!.Count);
        Assert.Equal(["Comet Chasers (Northwind 1987)/Comet Chasers 2.0 VR.info", "Comet Chasers (Northwind 1987)/Comet Chasers 2.0 VR.vpx"], Installed());
    }

    [Fact]
    public async Task ChoosingNothingCancelsWithoutInstallingAnything()
    {
        var service = await ServiceAsync();
        var site = _sites[SiteId.VpUniverse];
        site.Files[1] = [("a.zip", StandInSite.Zip(("a.vpx", []))), ("b.zip", StandInSite.Zip(("b.vpx", [])))];
        await LogInAsync(KnownSites.VpUniverse);

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.RunAsync(
            new DownloadRequest(_catalog.Find("g-comet")!, site.Page(1), InstallKind.Table), null, _ => Task.FromResult<IReadOnlyList<RemoteFile>>([]), Cancel));

        Assert.Empty(Installed());
    }

    [Fact]
    public async Task ASavedLoginIsUsedWithoutAskingAndAgainWhenTheSiteEndsTheVisit()
    {
        var service = await ServiceAsync();
        var site = _sites[SiteId.VpUniverse];
        site.Files[1] = [("table.zip", StandInSite.Zip(("table.vpx", StandInSite.Bytes("table"))))];
        await LogInAsync(KnownSites.VpUniverse);
        var request = new DownloadRequest(_catalog.Find("g-comet")!, site.Page(1), InstallKind.Table);

        // A new run of the app: the name comes from the settings, the password from the store.
        using var later = new SiteAccounts(SettingsStore.Load(Path.Combine(_root, "config", "settings.json")), _secrets, info => _sites[info.Id]);
        var matcher = new TableMatcher(_catalog);
        var laterService = new DownloadService(later, _settings, () => matcher, Work);
        await laterService.RunAsync(request, null, NoChoice, Cancel);
        Assert.Equal(2, site.SignIns);

        site.EndSessions();
        await laterService.RunAsync(request, null, NoChoice, Cancel);
        Assert.Equal(3, site.SignIns);
        Assert.Equal(["Comet Chasers (Northwind 1987)/table.info", "Comet Chasers (Northwind 1987)/table.vpx"], Installed());
        _ = service;
    }

    [Fact]
    public async Task WithoutALoginOrATablesFolderTheDownloadSaysWhatIsMissing()
    {
        var service = await ServiceAsync();
        var site = _sites[SiteId.VpUniverse];
        site.Files[1] = [("table.zip", StandInSite.Zip(("table.vpx", [])))];
        var request = new DownloadRequest(_catalog.Find("g-comet")!, site.Page(1), InstallKind.Table);

        var noLogin = await Assert.ThrowsAsync<DownloadException>(() => service.RunAsync(request, null, NoChoice, Cancel));
        Assert.Equal(DownloadProblem.NeedsLogin, noLogin.Problem);
        Assert.Equal(KnownSites.VpUniverse, noLogin.Site);
        Assert.Equal("Add your VPUniverse login to download from it.", noLogin.Message);

        _settings.Update(settings => settings.TablesFolder = Path.Combine(_root, "gone"));
        var noFolder = await Assert.ThrowsAsync<DownloadException>(() => service.RunAsync(request, null, NoChoice, Cancel));
        Assert.Equal(DownloadProblem.NoTablesFolder, noFolder.Problem);

        // Without a login the site is only asked once whether it lets the app in at all; nothing is signed in.
        Assert.Equal(1, site.Requests);
        Assert.Equal(0, site.SignIns);

        var elsewhere = new DownloadRequest(_catalog.Find("g-comet")!, new Uri("https://example.org/file"), InstallKind.Table);
        _settings.Update(settings => settings.TablesFolder = Tables);
        Assert.Equal(DownloadProblem.Failed, (await Assert.ThrowsAsync<DownloadException>(() => service.RunAsync(elsewhere, null, NoChoice, Cancel))).Problem);
        Assert.False(DownloadService.CanDownload(elsewhere.Page));
        Assert.True(DownloadService.CanDownload(site.Page(1)));
    }

    [Fact]
    public async Task ALoginIsOnlyKeptWhenTheSiteAcceptsItAndRemovingItForgetsEverything()
    {
        var refused = await _accounts.SaveAndSignInAsync(KnownSites.VpUniverse, StandInSite.Member, "wrong", Cancel);
        Assert.False(refused.Ok);
        Assert.Null(_accounts.Username(KnownSites.VpUniverse));
        Assert.Null(await _secrets.LoadAsync("vpuniverse", StandInSite.Member, Cancel));

        Assert.True((await LogInAsync(KnownSites.VpUniverse)).Ok);
        Assert.Equal(StandInSite.Member, _accounts.Username(KnownSites.VpUniverse));
        Assert.Equal(StandInSite.Password, await _secrets.LoadAsync("vpuniverse", StandInSite.Member, Cancel));
        Assert.True(_accounts.IsSignedIn(KnownSites.VpUniverse));
        Assert.DoesNotContain(StandInSite.Password, File.ReadAllText(Path.Combine(_root, "config", "settings.json")));

        await _accounts.RemoveAsync(KnownSites.VpUniverse, Cancel);
        Assert.Null(_accounts.Username(KnownSites.VpUniverse));
        Assert.Null(await _secrets.LoadAsync("vpuniverse", StandInSite.Member, Cancel));
        Assert.False(_accounts.IsSignedIn(KnownSites.VpUniverse));

        Assert.Equal("Enter both your member name and your password.", (await _accounts.SaveAndSignInAsync(KnownSites.VpForums, " ", "x", Cancel)).Message);
    }

    [Fact]
    public async Task ASiteBehindABrowserCheckIsHandedToTheBrowserWhetherOrNotThereIsALogin()
    {
        var service = await ServiceAsync();
        var site = _sites[SiteId.VpForums];
        site.Files[2] = [("comet_l4.zip", StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))))];
        var request = new DownloadRequest(_catalog.Find("g-comet")!, site.Page(2), InstallKind.Rom, "comet_l4");

        // No login could ever be saved for such a site, so the user is not sent to look for one.
        site.BrowserCheck = true;
        var withoutLogin = await Assert.ThrowsAsync<DownloadException>(() => service.RunAsync(request, null, NoChoice, Cancel));
        Assert.Equal(DownloadProblem.BrowserCheck, withoutLogin.Problem);
        Assert.Equal("VPForums only lets a real browser in, so VPX Studio cannot fetch this itself.", withoutLogin.Message);

        // A site that starts checking after a login was saved is handed over the same way.
        site.BrowserCheck = false;
        await LogInAsync(KnownSites.VpForums);
        site.BrowserCheck = true;
        site.EndSessions();
        Assert.Equal(DownloadProblem.BrowserCheck, (await Assert.ThrowsAsync<DownloadException>(() => service.RunAsync(request, null, NoChoice, Cancel))).Problem);

        // The file the browser fetched is installed from where it landed, and left there.
        var downloads = Directory.CreateDirectory(Path.Combine(_root, "Downloads")).FullName;
        var fetched = Path.Combine(downloads, "comet_l4.zip");
        File.WriteAllBytes(fetched, StandInSite.Zip(("u6.rom", StandInSite.Bytes("chip"))));
        var report = await service.InstallFileAsync(request, fetched, Cancel);
        Assert.Equal(["Comet Chasers (Northwind 1987)/pinmame/roms/comet_l4.zip"], Installed());
        Assert.Equal(Path.Combine(Tables, "Comet Chasers (Northwind 1987)"), report.Folder);
        Assert.True(File.Exists(fetched));
    }

    [Fact]
    public async Task OnlyAFinishedNewDownloadIsPickedUpFromTheDownloadsFolder()
    {
        var downloads = Directory.CreateDirectory(Path.Combine(_root, "Downloads")).FullName;
        File.WriteAllText(Path.Combine(downloads, "old table.zip"), "already here");
        var before = BrowserHandoff.Snapshot(downloads);
        var quick = TimeSpan.FromMilliseconds(30);

        Assert.Null(await BrowserHandoff.WaitForNewFileAsync(downloads, before, TimeSpan.FromMilliseconds(200), quick, Cancel));

        var waiting = BrowserHandoff.WaitForNewFileAsync(downloads, before, TimeSpan.FromSeconds(20), quick, Cancel);
        File.WriteAllText(Path.Combine(downloads, "holiday.jpg"), "not a table");
        File.WriteAllText(Path.Combine(downloads, "empty.zip"), "");
        var arriving = Path.Combine(downloads, "new table.zip");
        File.WriteAllText(arriving + ".part", "coming in");
        File.WriteAllText(arriving, "half");
        await Task.Delay(200, Cancel);
        Assert.False(waiting.IsCompleted, "A download that is still coming in was picked up.");

        File.WriteAllText(arriving, "all of it");
        File.Delete(arriving + ".part");
        Assert.Equal(arriving, await waiting);
    }

    [Fact]
    public void TheDownloadsFolderIsTheOneTheDesktopHasSet()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The desktop's folder settings are read this way on Linux.");
        var home = Path.Combine(_root, "home");
        var config = Directory.CreateDirectory(Path.Combine(home, ".config")).FullName;

        Assert.Equal(Path.Combine(home, "Downloads"), BrowserHandoff.DownloadsFolder(home, config));

        File.WriteAllText(Path.Combine(config, "user-dirs.dirs"), "XDG_DESKTOP_DIR=\"$HOME/Desktop\"\nXDG_DOWNLOAD_DIR=\"$HOME/Incoming Files\"\n");
        Assert.Equal(Path.Combine(home, "Incoming Files"), BrowserHandoff.DownloadsFolder(home, config));
    }

    /// <summary>Made with the system's own archiver when it is installed; the test is skipped without it.</summary>
    [Fact]
    public async Task ASevenZipArchiveIsUnpackedLikeAZip()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "pack", "Comet Chasers 2.0")).FullName;
        File.WriteAllText(Path.Combine(source, "Comet Chasers 2.0.vpx"), "table");
        Directory.CreateDirectory(Path.Combine(source, "music"));
        File.WriteAllText(Path.Combine(source, "music", "theme.ogg"), "music");
        var archive = Path.Combine(_root, "pack", "Comet Chasers 2.0.7z");
        try
        {
            using var tool = Process.Start(new ProcessStartInfo("bsdtar")
            {
                ArgumentList = { "--format", "7zip", "-cf", archive, "-C", Path.Combine(_root, "pack"), "Comet Chasers 2.0" },
                RedirectStandardError = true,
            })!;
            await tool.WaitForExitAsync(Cancel);
            Assert.SkipUnless(tool.ExitCode == 0, "bsdtar could not make a 7z archive here.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("bsdtar is not installed.");
        }

        var target = new InstallTarget(Path.Combine(Tables, "Comet"), []);
        await Installer.InstallAsync(archive, InstallKind.Table, target, Cancel);

        Assert.Equal(["Comet/Comet Chasers 2.0.vpx", "Comet/music/theme.ogg"], Installed());
        Assert.Equal("table", File.ReadAllText(Path.Combine(target.TableFolder, "Comet Chasers 2.0.vpx")));
    }

    /// <summary>Reports on the calling thread, so a test sees every stage in order.</summary>
    private sealed class Immediate(List<DownloadStage> stages) : IProgress<DownloadStage>
    {
        public void Report(DownloadStage value)
        {
            lock (stages)
            {
                stages.Add(value);
            }
        }
    }
}
