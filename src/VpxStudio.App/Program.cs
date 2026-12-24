using Avalonia;
using VpxStudio.App.Services;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Net;
using VpxStudio.Core.Settings;
using VpxStudio.Core.Sites;

namespace VpxStudio.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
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

        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(SiteHttp.UserAgent);

        // A profile set aside for a test run never reaches into the desktop's password store.
        ISecretStore secrets = paths.Isolated ? new InMemorySecretStore() : SecretStores.ForThisSystem();
        return new AppServices(
            cancel => CatalogLoader.LoadGamesAsync(http, paths.Cache, cancel),
            new Thumbnails(new ImageCache(http, paths.Previews)),
            settings,
            new SiteAccounts(settings, secrets, logFolder: paths.Logs),
            paths.Work,
            new HttpClient { DefaultRequestHeaders = { { "User-Agent", SiteHttp.UserAgent } } },
            pendingFile: paths.PendingFile);
    }
}
