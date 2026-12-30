using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    /// <summary>While a key is being chosen, the next one is it, and does nothing else.</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is SettingsViewModel { Recording: { IsListening: true } recording })
        {
            recording.Choose(e.PhysicalKey);
            e.Handled = true;
        }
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
            viewModel.Recording.PickFolder = async () =>
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Choose where recordings go",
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
