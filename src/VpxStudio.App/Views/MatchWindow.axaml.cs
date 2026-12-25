using Avalonia.Controls;
using Avalonia.Input;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class MatchWindow : Window
{
    public MatchWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MatchViewModel model)
        {
            model.Finished += Close;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        MatchSearch.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }
}
