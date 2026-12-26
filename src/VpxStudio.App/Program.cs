using Avalonia;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Controls;
using VpxStudio.Core.Firmware;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;
using VpxStudio.Core.Net;
using VpxStudio.Core.Play;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Started by this program itself, to run a machine in a process of its own.
        if (MachineProcess.Main(args) is { } ran)
        {
            return ran;
        }

        // Started by this program itself, to read the controllers.
        if (ControllerProcess.Main(args) is { } watched)
        {
            return watched;
        }

        // Started by this program itself, to play a video.
        if (VideoProcess.Main(args) is { } played)
        {
            return played;
        }

        // Started by this program itself, to play the sound of an unlocked achievement.
        if (UnlockSound.Main(args) is { } sounded)
        {
            return sounded;
        }

        if (args.Any(arg => arg is "--version" or "-V"))
        {
            Console.WriteLine($"VPX Studio {typeof(Program).Assembly.GetName().Version?.ToString(3)}");
            return 0;
        }

        // Everything that touches the disk at startup happens here, before the window's thread exists.
        App.Services = BuildServices(AppPaths.ForCurrentUser());
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    internal static AppServices BuildServices(AppPaths paths)
    {
        var settings = SettingsStore.Load(paths.SettingsFile);
        if (settings.Current.TablesFolder is null && !paths.Isolated && VpxInstall.DetectTablesFolder() is { } found)
        {
            settings.Update(current => current.TablesFolder = found);
        }

        if (settings.Current.VisualPinballPath is null && VpxInstall.DetectProgram(settings.Current.TablesFolder) is { } program)
        {
            settings.Update(current => current.VisualPinballPath = program);
        }

        // VPXSTUDIO_OFFLINE=1 keeps a run off the network: the table list and the update check are not fetched.
        var offline = Environment.GetEnvironmentVariable("VPXSTUDIO_OFFLINE") == "1";
        HttpClient Client() => offline ? new HttpClient(new NoNetwork()) : new HttpClient();

        var http = Client();
        http.Timeout = TimeSpan.FromSeconds(60);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(SiteHttp.UserAgent);

        var updates = Client();
        updates.DefaultRequestHeaders.UserAgent.ParseAdd(SiteHttp.UserAgent);

        // A profile set aside for a test run never reaches into the desktop's password store.
        ISecretStore secrets = paths.Isolated ? new InMemorySecretStore() : SecretStores.ForThisSystem();
        return new AppServices(
            cancel => CatalogLoader.LoadGamesAsync(http, paths.Cache, cancel),
            new Thumbnails(new ImageCache(http, paths.Previews)),
            settings,
            new SiteAccounts(settings, secrets, logFolder: paths.Logs),
            paths.Work,
            updates,
            pendingFile: paths.PendingFile)
        {
            LoadMedia = cancel => CatalogLoader.LoadMediaAsync(http, paths.Cache, cancel),
            LoadMachines = cancel => CatalogLoader.LoadMachinesAsync(http, paths.Cache, cancel),
            LoadScriptFixes = cancel => OperatingSystem.IsWindows() ? Task.FromResult(ScriptFixes.Empty) : CatalogLoader.LoadScriptFixesAsync(http, paths.Cache, cancel),
        };
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("VPX Studio was started offline."));
    }
}
