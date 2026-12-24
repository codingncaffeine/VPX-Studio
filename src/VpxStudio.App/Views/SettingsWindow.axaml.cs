using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as SettingsViewModel)?.Detach();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SettingsViewModel viewModel)
        {
            viewModel.PickProgram = async () =>
            {
                var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose the Visual Pinball program",
                    AllowMultiple = false,
                });
                return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            };
            viewModel.Vpx.PickFolder = async () =>
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Choose where to install Visual Pinball",
                    AllowMultiple = false,
                });
                return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            };
            viewModel.PickFolder = async () =>
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Choose your Tables folder",
                    AllowMultiple = false,
                });
                return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            };
        }
    }
}
