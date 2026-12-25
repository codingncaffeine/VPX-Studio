using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class ControlsWindow : Window
{
    public ControlsWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is ControlsViewModel viewModel)
        {
            viewModel.CloseRequested += Close;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Closing the whole app is not held up by a question in a window behind it.
        if (e.CloseReason == WindowCloseReason.WindowClosing && DataContext is ControlsViewModel viewModel && !viewModel.TryClose())
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as ControlsViewModel)?.Dispose();
        base.OnClosed(e);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is ControlsViewModel { IsListening: true } viewModel)
        {
            viewModel.StopListeningCommand.Execute(null);
            e.Handled = true;
        }
    }
}
