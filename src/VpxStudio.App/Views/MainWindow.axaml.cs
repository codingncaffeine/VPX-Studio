using Avalonia;
using Avalonia.Controls;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class MainWindow : Window
{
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
            viewModel.OpenLink = async uri => await Launcher.LaunchUriAsync(uri);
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
