using Avalonia.Controls;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class MachineSettingsWindow : Window
{
    public MachineSettingsWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MachineSettingsViewModel viewModel)
        {
            viewModel.Close = Close;
            viewModel.PropertyChanged += (_, change) =>
            {
                // Another heading or another search begins at its top.
                if (change.PropertyName == nameof(MachineSettingsViewModel.Shown))
                {
                    RowsScroll.Offset = default;
                }
            };
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Closing the whole app is not held up by a question in a window behind it.
        if (e.CloseReason == WindowCloseReason.WindowClosing && DataContext is MachineSettingsViewModel viewModel && !viewModel.MayClose())
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }
}
