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

            services.Unlocks.PropertyChanged += (_, _) => ShowUnlocks(services);
            services.Chase.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(ChaseBanner.IsShowing))
                {
                    ShowUnlocks(services);
                }
            };

            // The recording key works in the app's own windows as well, should one of them have the keyboard while a table is played.
            Avalonia.Input.InputElement.KeyDownEvent.AddClassHandler<Avalonia.Controls.TopLevel>(
                (window, press) =>
                {
                    if (services.Recorder is { } recorder && RecordingSettingsViewModel.NumberOf(press.PhysicalKey) is { } key && key == services.Settings.Read(settings => settings.RecordingKey))
                    {
                        _ = Task.Run(recorder.Press);
                    }
                },
                Avalonia.Interactivity.RoutingStrategies.Tunnel,
                handledEventsToo: true);

            services.Recording.PropertyChanged += (_, _) => ShowUnlocks(services);

            // One line for whoever started the app from a terminal, and for the packaging checks.
            desktop.MainWindow.Opened += (_, _) => Console.WriteLine("Window open.");
            desktop.Exit += (_, _) =>
            {
                services.Arrivals.Stop();
                services.Pictures.Stop();
                services.Accounts.Dispose();
            };
            services.Restart = next =>
            {
                System.Diagnostics.Process.Start(next)?.Dispose();
                desktop.Shutdown();
            };
            _ = viewModel.LoadAsync();
            _ = services.Update.StartAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private UnlockWindow? _unlocks;
    private bool _isOpening;

    /// <summary>The window over the game is there only while it has something to show.</summary>
    private async void ShowUnlocks(AppServices services)
    {
        bool IsNeeded() => services.Unlocks.IsShowing || services.Chase.IsShowing || services.Recording.IsShowing;
        if (IsNeeded() && _unlocks is null && !_isOpening)
        {
            _isOpening = true;
            var display = await Task.Run(() => Core.Settings.VpxInstall.ReadSetting("Player", "PlayfieldDisplay"));
            _isOpening = false;
            if (IsNeeded())
            {
                _unlocks = new UnlockWindow(services.Unlocks, services.Chase, UnlockWindow.PlaceOf(display), services.Settings.Read(settings => settings.UnlockCorner), services.Recording);
                _unlocks.Show();
            }
        }
        else if (!IsNeeded())
        {
            _unlocks?.Close();
            _unlocks = null;
        }
    }
}
