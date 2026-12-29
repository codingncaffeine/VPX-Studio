using Avalonia.Controls;
using Avalonia.Input;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class OnlineWindow : Window
{
    public OnlineWindow()
    {
        InitializeComponent();

        // Whatever is typed or pasted, only what can be initials stays in the box.
        InitialsBox.TextChanged += (_, _) =>
        {
            var clean = OnlineViewModel.Clean(InitialsBox.Text);
            if (InitialsBox.Text != clean)
            {
                InitialsBox.Text = clean;
                InitialsBox.CaretIndex = clean.Length;
            }
        };
    }

    /// <summary>Another group of pictures starts at its top.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is OnlineViewModel model)
        {
            model.PropertyChanged += (_, changed) =>
            {
                if (changed.PropertyName == nameof(OnlineViewModel.Pictures))
                {
                    PictureScroller.Offset = default;
                }
            };
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as OnlineViewModel)?.CancelSignIn();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
        {
            Close();
        }
    }
}
