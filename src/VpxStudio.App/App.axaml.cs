using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;
using VpxStudio.Core.Catalog;
using VpxStudio.Core.Net;

namespace VpxStudio.App;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppPaths.ForCurrentUser();
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("vpx-studio/" + (typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0"));

            var thumbnails = new Thumbnails(new ImageCache(http, paths.Previews));
            var viewModel = new MainViewModel(cancel => CatalogLoader.LoadGamesAsync(http, paths.Cache, cancel), thumbnails);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            _ = viewModel.LoadAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
