using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

public partial class WheelWindow : Window
{
    private const double DesignedHeight = 1080, LeastWidth = 1400;

    private Point? _pointer;

    public WheelWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Strip.PointerPressed += OnStripPressed;
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ClientSizeProperty && ClientSize is { Width: > 0, Height: > 0 })
            {
                var scale = Math.Min(ClientSize.Height / DesignedHeight, ClientSize.Width / LeastWidth);
                Scaler.LayoutTransform = new ScaleTransform(scale, scale);
                Stand(upright: ClientSize.Height > ClientSize.Width);
                FitVideo();
            }
        };
    }

    private void Stand(bool upright)
    {
        // The space below lets the table reach down behind the wheel.
        Upper.Margin = upright ? new Thickness(48, 32, 48, -70) : new Thickness(48, 20, 48, -90);
        Upper.ColumnDefinitions = new ColumnDefinitions(upright ? "*" : "*,40,Auto,40,*");
        Upper.RowDefinitions = new RowDefinitions(upright ? "Auto,14,Auto,20,*" : "*");
        void Put(Control part, int place)
        {
            Grid.SetColumn(part, upright ? 0 : place);
            Grid.SetRow(part, upright ? place : 0);
        }

        Put(BackglassSide, 0);
        Put(PlayfieldSide, upright ? 4 : 2);
        Put(WheelNames, upright ? 2 : 4);
        BackglassImage.MaxHeight = upright ? 620 : double.PositiveInfinity;
    }

    /// <summary>The table takes up less than three quarters of the screen's height, and its video lies on its side.</summary>
    private void FitVideo()
    {
        if (Model is { } model && ClientSize.Height > 0)
        {
            model.VideoWidth = (int)Math.Clamp(ClientSize.Height * RenderScaling * 0.75, 640, 1920);
        }
    }

    private WheelViewModel? Model => DataContext as WheelViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model)
        {
            return;
        }

        FitVideo();
        model.CloseRequested += Close;
        model.FrameShown += PlayfieldImage.InvalidateVisual;
        model.CameBack += () =>
        {
            if (IsVisible)
            {
                Activate();
            }
        };
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WheelViewModel.PlayfieldAngle))
            {
                PlayfieldTurner.LayoutTransform = model.PlayfieldAngle == 0 ? null : new RotateTransform(model.PlayfieldAngle);
            }
        };
        PlayfieldTurner.LayoutTransform = model.PlayfieldAngle == 0 ? null : new RotateTransform(model.PlayfieldAngle);
        _ = model.ListenAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        Model?.Dispose();
        base.OnClosed(e);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        e.Handled = true;
        HidePointer();
        switch (e.Key)
        {
            // The Shift keys are the flippers in a game, so they turn the wheel too.
            case Key.Left or Key.Up or Key.LeftShift:
                model.Move(-1);
                break;
            case Key.Right or Key.Down or Key.RightShift:
                model.Move(1);
                break;
            case Key.PageUp:
                model.Move(-model.Page);
                break;
            case Key.PageDown:
                model.Move(model.Page);
                break;
            case Key.Home:
                model.Move(-model.SelectedIndex);
                break;
            case Key.End:
                model.Move(model.Items.Count - 1 - model.SelectedIndex);
                break;
            case Key.Enter or Key.Space:
                model.PlayCommand.Execute(null);
                break;
            case Key.F5:
                model.GetPicturesCommand.Execute(null);
                break;
            case Key.Escape or Key.F11:
                model.CloseCommand.Execute(null);
                break;
            case >= Key.A and <= Key.Z:
                model.JumpTo((char)('A' + (e.Key - Key.A)));
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    /// <summary>A click on the wheel in the middle plays it, a click on another turns to it.</summary>
    private void OnStripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is not { } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ContentControl>().Select(Strip.DistanceOf).FirstOrDefault(found => found is not null) is not { } distance)
        {
            return;
        }

        e.Handled = true;
        if (distance == 0)
        {
            model.PlayCommand.Execute(null);
        }
        else
        {
            model.Move(distance);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var turn = e.Delta.Y != 0 ? -e.Delta.Y : e.Delta.X;
        if (turn != 0)
        {
            Model?.Move(Math.Sign(turn));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var now = e.GetPosition(this);
        if (_pointer is { } before && Point.Distance(before, now) > 3)
        {
            Cursor = Cursor.Default;
        }

        _pointer = now;
    }

    /// <summary>The pointer is out of the way while keys are used, and back when the mouse moves.</summary>
    private void HidePointer() => Cursor = new Cursor(StandardCursorType.None);
}
