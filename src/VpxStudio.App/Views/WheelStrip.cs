using System.Collections;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

namespace VpxStudio.App.Views;

/// <summary>
/// A row of items with the chosen one large in the middle and the rest smaller to its sides, which slides when the choice
/// changes. Only the items in sight exist, however many there are.
/// </summary>
public sealed class WheelStrip : Panel
{
    private const int Side = 5;
    private const int Slots = (Side * 2) + 1;

    public static readonly StyledProperty<IList?> ItemsProperty = AvaloniaProperty.Register<WheelStrip, IList?>(nameof(Items));
    public static readonly StyledProperty<int> SelectedIndexProperty = AvaloniaProperty.Register<WheelStrip, int>(nameof(SelectedIndex), -1);
    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty = AvaloniaProperty.Register<WheelStrip, IDataTemplate?>(nameof(ItemTemplate));

    /// <summary>The place in the middle, which moves smoothly to the chosen item. It counts on past the ends where the row goes round.</summary>
    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<WheelStrip, double>(nameof(Position));

    private readonly ContentControl[] _slots = new ContentControl[Slots];
    private int _target;

    public WheelStrip()
    {
        ClipToBounds = false;
        for (var i = 0; i < Slots; i++)
        {
            _slots[i] = new ContentControl { RenderTransformOrigin = RelativePoint.Center, RenderTransform = new ScaleTransform(), Focusable = false };
            Children.Add(_slots[i]);
        }

        Transitions = [new DoubleTransition { Property = PositionProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
    }

    public IList? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>With fewer items than there are places, going round would show one twice.</summary>
    private bool GoesRound => (Items?.Count ?? 0) >= Slots;

    /// <summary>How far a control in the row is from the chosen item, or null for one that is not in it.</summary>
    public int? DistanceOf(Control control) => Array.IndexOf(_slots, control) is >= 0 and var slot ? PlaceOf(slot) - _target : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemTemplateProperty)
        {
            foreach (var slot in _slots)
            {
                slot.ContentTemplate = ItemTemplate;
            }
        }
        else if (change.Property == ItemsProperty || change.Property == SelectedIndexProperty)
        {
            Aim(jump: change.Property == ItemsProperty || change.OldValue is -1);
        }
        else if (change.Property == PositionProperty)
        {
            Fill();
        }
    }

    private void Aim(bool jump)
    {
        if (Items is not { Count: > 0 } items || SelectedIndex < 0)
        {
            return;
        }

        _target = SelectedIndex;
        if (GoesRound)
        {
            // The shorter way round from where the row was going.
            var now = (int)Math.Round(Position);
            var step = Modulo(SelectedIndex - now, items.Count);
            _target = now + (step > items.Count / 2 ? step - items.Count : step);
        }

        if (jump)
        {
            var transitions = Transitions;
            Transitions = null;
            Position = _target;
            Transitions = transitions;
        }
        else
        {
            Position = _target;
        }

        Fill();
    }

    private static int Modulo(int value, int by) => ((value % by) + by) % by;

    /// <summary>The place in the row a slot holds: the one nearest the middle that is its own. A slot keeps its item while the row slides.</summary>
    private int PlaceOf(int slot)
    {
        var first = (int)Math.Round(Position) - Side;
        return first + Modulo(slot - first, Slots);
    }

    private void Fill()
    {
        var count = Items?.Count ?? 0;
        for (var i = 0; i < Slots; i++)
        {
            var place = PlaceOf(i);
            var here = count > 0 && (GoesRound || (place >= 0 && place < count));
            _slots[i].IsVisible = here;
            _slots[i].Content = here ? Items![Modulo(place, count)] : null;
        }

        InvalidateArrange();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = double.IsFinite(availableSize.Height) ? availableSize.Height : 300;
        foreach (var slot in _slots)
        {
            slot.Measure(new Size(size, size));
        }

        return new Size(0, size);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = finalSize.Height;
        for (var i = 0; i < Slots; i++)
        {
            var away = PlaceOf(i) - Position;
            var distance = Math.Abs(away);
            var near = Math.Min(distance, 1);
            var x = Math.Sign(away) * ((near * 0.86) + (Math.Max(distance - 1, 0) * 0.64)) * size;
            _slots[i].Arrange(new Rect(((finalSize.Width - size) / 2) + x, 0, size, size));
            _slots[i].ZIndex = 100 - (int)Math.Round(distance * 2);
            _slots[i].Opacity = 1 - (near * 0.35) - (Math.Max(distance - 1, 0) * 0.07);
            var scale = (ScaleTransform)_slots[i].RenderTransform!;
            scale.ScaleX = scale.ScaleY = 1 - (near * 0.4) - (Math.Max(distance - 1, 0) * 0.02);
        }

        return finalSize;
    }
}
