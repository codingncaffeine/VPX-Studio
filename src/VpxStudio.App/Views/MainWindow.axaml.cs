using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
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

        AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Bubble);

        // The grid fits as many cards to a row as its width allows.
        GridScroll.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty && DataContext is MainViewModel viewModel)
            {
                viewModel.SetGridWidth(GridScroll.Bounds.Width);
            }
        };
    }

    /// <summary>
    /// A right-click on a table, in the grid or beside its picture, offers what can be done with it. A game the
    /// player has no table of has nothing to offer and shows no menu.
    /// </summary>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var over = (e.Source as Control)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(control => control.DataContext is GameCard or LocalTableRow);
        IReadOnlyList<LocalTableRow> rows;
        switch (over?.DataContext)
        {
            case LocalTableRow row:
                rows = [row];
                break;
            case GameCard card:
                // The game is picked as a click would, so that what the menu does shows up beside its picture.
                card.SelectCommand.Execute(null);
                rows = (DataContext as MainViewModel)?.Selected?.Installed ?? [];
                break;
            default:
                return;
        }

        if (rows.Count == 0)
        {
            return;
        }

        var menu = new ContextMenu();
        if (rows.Count == 1)
        {
            Fill(menu, rows[0]);
        }
        else
        {
            // A game can have several tables: each gets a menu of its own under its name.
            foreach (var row in rows)
            {
                var item = new MenuItem { Header = new TextBlock { Text = row.Name } };
                Fill(item, row);
                menu.Items.Add(item);
            }
        }

        menu.Open(over);
        e.Handled = true;
    }

    private static void Fill(ItemsControl menu, LocalTableRow row)
    {
        menu.Items.Add(new MenuItem { Header = "Play", Command = row.PlayCommand });
        menu.Items.Add(new MenuItem { Header = "Preferences…", Command = row.PreferencesCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Show folder", Command = row.ShowFolderCommand });
        menu.Items.Add(new MenuItem { Header = "Remove…", Command = row.AskRemoveCommand });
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
            services.OpenPreferences = async table =>
            {
                var machine = new MachineSettingsViewModel(services, table);
                _ = machine.LoadAsync();
                await new MachineSettingsWindow { DataContext = machine }.ShowDialog(this);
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
