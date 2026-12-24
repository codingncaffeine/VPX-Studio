using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class MainWindow : Window
{
    static MainWindow()
    {
        // A question that appears under the button just pressed is scrolled into view, so it is never asked off screen.
        IsVisibleProperty.Changed.AddClassHandler<StackPanel>((panel, change) =>
        {
            if (change.NewValue is true && panel.Classes.Contains("reveal"))
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(panel.BringIntoView, Avalonia.Threading.DispatcherPriority.Loaded);
            }
        });
    }

    public MainWindow()
    {
        InitializeComponent();

        // The grid fits as many cards to a row as its width allows.
        GridScroll.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty && DataContext is MainViewModel viewModel)
            {
                viewModel.SetGridWidth(GridScroll.Bounds.Width);
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel viewModel)
        {
            var services = viewModel.Services;
            services.OpenLink = async uri => await Launcher.LaunchUriAsync(uri);
            services.ShowFolder = async folder => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
            services.OpenSetup = () => new SetupWindow { DataContext = new SetupViewModel(services) }.ShowDialog(this);
            services.OpenSettings = async tab =>
            {
                var settings = new SettingsViewModel(services, tab);
                await new SettingsWindow { DataContext = settings }.ShowDialog(this);
                settings.Detach();

                // The Tables folder may have changed while the settings were open.
                await services.RefreshLibrary();
            };
            if (GridScroll.Bounds.Width > 0)
            {
                viewModel.SetGridWidth(GridScroll.Bounds.Width);
            }
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SearchBox.Focus();
    }
}
