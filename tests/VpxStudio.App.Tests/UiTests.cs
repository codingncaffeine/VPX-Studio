using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace VpxStudio.App.Tests;

public sealed class UiTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AClickLandsOnAButtonThatMovesAwayMeanwhile(bool whenPressed) => Ui.Run(() =>
    {
        var clicks = 0;
        var above = new Border { Height = 10 };
        var button = new Button { Content = "Go", Height = 30 };
        button.Click += (_, _) => clicks++;
        var window = Ui.Show(new Window { Width = 300, Height = 400, Content = new StackPanel { Children = { above, button } } });

        // Something above it gets taller in the middle of the first click.
        void Grow(object? sender, PointerEventArgs e) => above.Height = 200;
        if (whenPressed)
        {
            window.AddHandler(InputElement.PointerPressedEvent, Grow, RoutingStrategies.Tunnel);
        }
        else
        {
            window.AddHandler(InputElement.PointerMovedEvent, Grow, RoutingStrategies.Tunnel);
        }

        Ui.Click(window, button);
        Assert.Equal(1, clicks);
        Ui.Click(window, button);
        Assert.Equal(2, clicks);
    });

    [Fact]
    public Task AButtonThatIsCoveredOrOffIsNotClicked() => Ui.Run(() =>
    {
        var clicks = 0;
        var button = new Button { Content = "Go", Height = 30 };
        button.Click += (_, _) => clicks++;
        var cover = new Border { Background = Avalonia.Media.Brushes.Black };
        var window = Ui.Show(new Window { Width = 300, Height = 400, Content = new Panel { Children = { button, cover } } });
        Ui.Click(window, button);
        cover.IsVisible = false;
        button.IsEnabled = false;
        Ui.Click(window, button);
        Assert.Equal(0, clicks);
        button.IsEnabled = true;
        Ui.Click(window, button);
        Assert.Equal(1, clicks);
    });
}
