using Avalonia.Controls;
using Avalonia.Platform.Storage;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SetupViewModel viewModel)
        {
            viewModel.Close = Close;
            viewModel.PickExisting = () => PickFolderAsync("Choose the folder of your Visual Pinball");
            viewModel.Vpx.PickFolder = () => PickFolderAsync("Choose where to install Visual Pinball");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as SetupViewModel)?.Detach();
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }
}
