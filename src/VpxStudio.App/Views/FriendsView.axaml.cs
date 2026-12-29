using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

/// <summary>The friends tab of the achievements page.</summary>
public partial class FriendsView : UserControl
{
    public FriendsView()
    {
        InitializeComponent();
        CopyButton.Click += async (_, _) =>
        {
            if (DataContext is FriendsViewModel model && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(model.OwnCode);
                CopyButton.Content = "Copied";
            }
        };
        CodeBox.KeyDown += (_, pressed) =>
        {
            if (pressed.Key == Key.Enter && DataContext is FriendsViewModel model && model.AddCommand.CanExecute(null))
            {
                model.AddCommand.Execute(null);
                pressed.Handled = true;
            }
        };
    }
}
