using Avalonia;
using Avalonia.Controls;

namespace VpxStudio.App.Views;

/// <summary>
/// Puts what it holds side by side when there is room for that, and one below the other when there isn't.
/// Anything with nothing to show takes no column.
/// </summary>
public sealed class ColumnsPanel : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(MinColumnWidth), 360);
    public static readonly StyledProperty<double> MaxColumnWidthProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(MaxColumnWidth), 760);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(Spacing), 24);

    /// <summary>The space between those that are one below the other.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(RowSpacing));

    /// <summary>When set, what is last comes first.</summary>
    public static readonly StyledProperty<bool> LastFirstProperty = AvaloniaProperty.Register<ColumnsPanel, bool>(nameof(LastFirst));

    static ColumnsPanel() => AffectsMeasure<ColumnsPanel>(MinColumnWidthProperty, MaxColumnWidthProperty, SpacingProperty, RowSpacingProperty, LastFirstProperty);

    public bool LastFirst
    {
        get => GetValue(LastFirstProperty);
        set => SetValue(LastFirstProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double MaxColumnWidth
    {
        get => GetValue(MaxColumnWidthProperty);
        set => SetValue(MaxColumnWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Measured at the narrowest first, to learn which of them have anything to show.
        foreach (var child in Children)
        {
            child.Measure(new Size(MinColumnWidth, double.PositiveInfinity));
        }

        var (count, width) = Columns(availableSize.Width);
        double tallest = 0, total = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            tallest = Math.Max(tallest, child.DesiredSize.Height);
            total += child.DesiredSize.Height > 0 ? child.DesiredSize.Height + (total > 0 ? RowSpacing : 0) : 0;
        }

        return new Size((count * width) + ((count - 1) * Spacing), count > 1 ? tallest : total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (count, width) = Columns(finalSize.Width);
        double left = 0, top = 0;
        foreach (var child in LastFirst ? Children.Reverse() : Children)
        {
            if (child.DesiredSize.Height <= 0)
            {
                child.Arrange(default);
                continue;
            }

            child.Arrange(new Rect(left, top, width, child.DesiredSize.Height));
            if (count > 1)
            {
                left += width + Spacing;
            }
            else
            {
                top += child.DesiredSize.Height + RowSpacing;
            }
        }

        return finalSize;
    }

    private (int Count, double Width) Columns(double available)
    {
        var filled = Math.Max(1, Children.Count(child => child.DesiredSize.Height > 0));
        if (double.IsInfinity(available))
        {
            return (filled, MaxColumnWidth);
        }

        var side = (available - ((filled - 1) * Spacing)) / filled;
        return side >= MinColumnWidth ? (filled, Math.Min(side, MaxColumnWidth)) : (1, Math.Min(available, MaxColumnWidth));
    }
}
