using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.App.Views;

namespace VpxStudio.App;

public class App : Application
{
    /// <summary>Built by the program before the app starts.</summary>
    public static AppServices? Services { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Services is { } services)
        {
            var viewModel = new MainViewModel(services);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // One line for whoever started the app from a terminal, and for the packaging checks.
            desktop.MainWindow.Opened += (_, _) => Console.WriteLine("Window open.");
            desktop.Exit += (_, _) =>
            {
                services.Arrivals.Stop();
                services.Pictures.Stop();
                services.Accounts.Dispose();
            };
            _ = viewModel.LoadAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
