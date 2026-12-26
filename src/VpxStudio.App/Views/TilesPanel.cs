using Avalonia;
using Avalonia.Controls;

namespace VpxStudio.App.Views;

/// <summary>Puts tiles of the same width in rows, as many to a row as fit, and stretches them so that the rows are full.</summary>
public sealed class TilesPanel : Panel
{
    public static readonly StyledProperty<double> MinTileWidthProperty = AvaloniaProperty.Register<TilesPanel, double>(nameof(MinTileWidth), 270);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<TilesPanel, double>(nameof(Spacing), 10);

    static TilesPanel() => AffectsMeasure<TilesPanel>(MinTileWidthProperty, SpacingProperty);

    public double MinTileWidth
    {
        get => GetValue(MinTileWidthProperty);
        set => SetValue(MinTileWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (count, width) = Tiles(availableSize.Width);
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
        }

        var rows = Children.Chunk(count).Select(row => row.Max(child => child.DesiredSize.Height)).ToList();
        return new Size((count * width) + ((count - 1) * Spacing), rows.Sum() + (Math.Max(0, rows.Count - 1) * Spacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (count, width) = Tiles(finalSize.Width);
        var top = 0.0;
        foreach (var row in Children.Chunk(count))
        {
            var height = row.Max(child => child.DesiredSize.Height);
            foreach (var (index, child) in row.Index())
            {
                child.Arrange(new Rect(index * (width + Spacing), top, width, height));
            }

            top += height + Spacing;
        }

        return finalSize;
    }

    private (int Count, double Width) Tiles(double available)
    {
        if (double.IsInfinity(available))
        {
            return (Math.Max(1, Children.Count), MinTileWidth);
        }

        var count = Math.Max(1, (int)((available + Spacing) / (MinTileWidth + Spacing)));
        return (count, Math.Max(0, (available - ((count - 1) * Spacing)) / count));
    }
}
