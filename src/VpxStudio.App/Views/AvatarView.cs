using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace VpxStudio.App.Views;

/// <summary>
/// The picture of a player, which is only a number: one of the pictures in <see cref="AvatarPictures"/>, or from earlier
/// versions one of a fixed set of drawings in one of a fixed set of colors, which are drawn here. The numbers are stored
/// with the players: the lists may grow at their ends and never change.
/// </summary>
public sealed class AvatarView : Control
{
    private const int ColorsPerDrawing = 16;

    public static readonly StyledProperty<int?> AvatarProperty = AvaloniaProperty.Register<AvatarView, int?>(nameof(Avatar));

    private enum Tone
    {
        Main,
        Light,
        Dark,
        White,
    }

    /// <summary>Each drawing is on a field of 100 by 100, inside a circle.</summary>
    private static readonly (string Name, (Tone Tone, string Path)[] Layers)[] Drawings =
    [
        ("Ball", [(Tone.Main, Circle(50, 50, 27)), (Tone.Light, Circle(43, 42, 15)), (Tone.White, Circle(40, 38, 6))]),
        ("Flippers", [(Tone.Main, "M 21,38 A 8,8 0 0 1 32,36 L 47,60 A 4.5,4.5 0 0 1 40,66 L 20,50 A 8,8 0 0 1 21,38 Z M 79,38 A 8,8 0 0 0 68,36 L 53,60 A 4.5,4.5 0 0 0 60,66 L 80,50 A 8,8 0 0 0 79,38 Z"), (Tone.Dark, Circle(26, 43, 3.5) + Circle(74, 43, 3.5)), (Tone.White, Circle(50, 32, 7))]),
        ("Bumper", [(Tone.Main, Circle(50, 50, 29)), (Tone.Dark, Circle(50, 50, 23)), (Tone.Light, Circle(50, 50, 17)), (Tone.Main, Star(50, 50, 13, 5.5, 5))]),
        ("Plunger", [(Tone.White, "M 46,40 L 54,40 L 54,76 L 46,76 Z"), (Tone.Main, "M 35,22 L 65,22 A 7,7 0 0 1 65,36 L 35,36 A 7,7 0 0 1 35,22 Z M 36,72 L 64,72 L 64,79 L 36,79 Z"), (Tone.Light, "M 38,42 L 62,45 L 62,49 L 38,46 Z M 38,51 L 62,54 L 62,58 L 38,55 Z M 38,60 L 62,63 L 62,67 L 38,64 Z")]),
        ("Target", [(Tone.Main, Circle(50, 50, 29)), (Tone.White, Circle(50, 50, 21)), (Tone.Main, Circle(50, 50, 13)), (Tone.White, Circle(50, 50, 5))]),
        ("Drop targets", [(Tone.Main, "M 21,30 L 37,30 L 37,66 L 21,66 Z M 63,30 L 79,30 L 79,66 L 63,66 Z"), (Tone.Dark, "M 42,54 L 58,54 L 58,66 L 42,66 Z"), (Tone.Light, "M 18,69 L 82,69 L 82,75 L 18,75 Z"), (Tone.White, Circle(29, 42, 4.5) + Circle(71, 42, 4.5))]),
        ("Multiball", [(Tone.Main, Circle(50, 35, 15)), (Tone.Light, Circle(34, 62, 15)), (Tone.Dark, Circle(66, 62, 15)), (Tone.White, Circle(45, 30, 4) + Circle(29, 57, 4) + Circle(61, 57, 4))]),
        ("Spinner", [(Tone.White, "M 17,47 L 83,47 L 83,53 L 17,53 Z"), (Tone.Main, "M 30,28 L 70,28 L 70,48 L 30,48 Z"), (Tone.Dark, "M 30,52 L 70,52 L 70,72 L 30,72 Z"), (Tone.Light, Star(50, 38, 8, 3.5, 5))]),
        ("Star", [(Tone.Main, Star(50, 52, 31, 13, 5)), (Tone.Light, Star(50, 52, 17, 7.5, 5))]),
        ("Lightning", [(Tone.Main, "M 58,17 L 27,55 L 46,55 L 40,83 L 73,43 L 53,43 Z"), (Tone.Light, "M 54,27 L 37,50 L 51,50 L 48,64 L 62,47 L 47,47 Z")]),
        ("Crown", [(Tone.Main, "M 23,66 L 18,33 L 35,48 L 50,25 L 65,48 L 82,33 L 77,66 Z"), (Tone.Dark, "M 24,69 L 76,69 L 76,76 L 24,76 Z"), (Tone.Light, Circle(50, 56, 5) + Circle(34, 58, 3.5) + Circle(66, 58, 3.5))]),
        ("Trophy", [(Tone.Dark, "M 22,28 L 78,28 L 76,42 A 14,14 0 0 1 62,52 L 38,52 A 14,14 0 0 1 24,42 Z"), (Tone.Main, "M 32,22 L 68,22 L 66,44 A 16,16 0 0 1 34,44 Z M 46,58 L 54,58 L 55,69 L 45,69 Z"), (Tone.Light, "M 35,70 L 65,70 L 65,78 L 35,78 Z"), (Tone.White, Star(50, 37, 8, 3.5, 5))]),
        ("Pinball machine", [(Tone.Dark, "M 31,18 L 69,18 L 69,38 L 31,38 Z"), (Tone.Light, "M 35,22 L 65,22 L 65,34 L 35,34 Z"), (Tone.Main, "M 33,40 L 67,40 L 74,66 L 26,66 Z"), (Tone.White, "M 27,68 L 33,68 L 33,84 L 29,84 Z M 67,68 L 73,68 L 71,84 L 67,84 Z M 40,59 L 48,63 L 47,65 L 39,62 Z M 60,59 L 52,63 L 53,65 L 61,62 Z"), (Tone.Dark, Circle(50, 49, 4))]),
        ("Rocket", [(Tone.Dark, "M 36,50 L 24,68 L 38,65 Z M 64,50 L 76,68 L 62,65 Z"), (Tone.Main, "M 50,15 C 64,28 67,48 62,67 L 38,67 C 33,48 36,28 50,15 Z"), (Tone.White, Circle(50, 41, 7.5)), (Tone.Light, "M 42,70 L 58,70 L 50,86 Z")]),
        ("Ghost", [(Tone.Main, "M 26,76 L 26,46 A 24,24 0 0 1 74,46 L 74,76 L 66,69 L 58,76 L 50,69 L 42,76 L 34,69 Z"), (Tone.White, Circle(41, 46, 7) + Circle(59, 46, 7)), (Tone.Dark, Circle(43, 47, 3.5) + Circle(61, 47, 3.5))]),
        ("Robot", [(Tone.Light, "M 48,18 L 52,18 L 52,32 L 48,32 Z " + Circle(50, 18, 5)), (Tone.Dark, "M 19,44 L 27,44 L 27,60 L 19,60 Z M 73,44 L 81,44 L 81,60 L 73,60 Z"), (Tone.Main, "M 33,30 L 67,30 A 6,6 0 0 1 73,36 L 73,68 A 6,6 0 0 1 67,74 L 33,74 A 6,6 0 0 1 27,68 L 27,36 A 6,6 0 0 1 33,30 Z"), (Tone.White, Circle(40, 46, 6) + Circle(60, 46, 6)), (Tone.Dark, "M 37,59 L 63,59 L 63,65 L 37,65 Z")]),
    ];

    private static readonly (string Name, Color Color)[] Palette =
    [
        ("Gold", Color.Parse("#FFC24D")), ("Red", Color.Parse("#F2524D")), ("Orange", Color.Parse("#FF8A3D")), ("Green", Color.Parse("#4CC96B")),
        ("Teal", Color.Parse("#2FC4C4")), ("Blue", Color.Parse("#4C8DFF")), ("Purple", Color.Parse("#A06BFF")), ("Pink", Color.Parse("#FF6FB5")),
    ];

    private static readonly Dictionary<int, IReadOnlyList<(Geometry Shape, Tone Tone)>> Shapes = [];

    private int? _awaited;

    static AvatarView() => AffectsRender<AvatarView>(AvatarProperty);

    public AvatarView() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    /// <summary>The number the player picked, or null for the plain ball of somebody who has not.</summary>
    public int? Avatar
    {
        get => GetValue(AvatarProperty);
        set => SetValue(AvatarProperty, value);
    }

    public static IReadOnlyList<string> DrawingNames { get; } = Drawings.Select(drawing => drawing.Name).ToList();
    public static IReadOnlyList<(string Name, Color Color)> Colors => Palette;

    public static int Number(int drawing, int color) => (drawing * ColorsPerDrawing) + color;

    /// <summary>The drawing and the color of a number, or null for one this version does not know.</summary>
    public static (int Drawing, int Color)? Parts(int? avatar) =>
        avatar is { } number && number >= 0 && number / ColorsPerDrawing < Drawings.Length && number % ColorsPerDrawing < Palette.Length
            ? (number / ColorsPerDrawing, number % ColorsPerDrawing)
            : null;

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        if (Avatar is { } number && AvatarPictures.Has(number))
        {
            var frame = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
            if (AvatarPictures.Ready(number) is { } picture)
            {
                context.DrawImage(picture, new Rect(picture.Size), frame);
            }
            else
            {
                // Until it has been read there is an empty ring, so that nothing jumps when the picture comes.
                context.DrawEllipse(new SolidColorBrush(Color.Parse("#1C1C22")), null, frame.Center, (size / 2) - 1, (size / 2) - 1);
                Await(number);
            }

            return;
        }

        var parts = Parts(Avatar);
        var main = parts is { } known ? Palette[known.Color].Color : Color.Parse("#9A9AA2");
        using (context.PushTransform(Matrix.CreateScale(size / 100, size / 100) * Matrix.CreateTranslation((Bounds.Width - size) / 2, (Bounds.Height - size) / 2)))
        {
            context.DrawEllipse(new SolidColorBrush(Mix(main, Avalonia.Media.Colors.Black, 0.82)), new Pen(new SolidColorBrush(main), 4), new Point(50, 50), 47, 47);
            foreach (var (shape, tone) in ShapesOf(parts?.Drawing ?? 0))
            {
                context.DrawGeometry(new SolidColorBrush(tone switch
                {
                    Tone.Light => Mix(main, Avalonia.Media.Colors.White, 0.45),
                    Tone.Dark => Mix(main, Avalonia.Media.Colors.Black, 0.45),
                    Tone.White => Color.Parse("#F6F6F8"),
                    _ => main,
                }), null, shape);
            }
        }
    }

    /// <summary>Draws again once the picture has been read. The reading is done on a worker.</summary>
    private void Await(int number)
    {
        if (_awaited == number)
        {
            return;
        }

        _awaited = number;
        _ = AvatarPictures.LoadAsync(number).ContinueWith(_ => Dispatcher.UIThread.Post(InvalidateVisual), TaskScheduler.Default);
    }

    private static IReadOnlyList<(Geometry Shape, Tone Tone)> ShapesOf(int drawing)
    {
        if (!Shapes.TryGetValue(drawing, out var shapes))
        {
            Shapes[drawing] = shapes = Drawings[drawing].Layers.Select(layer => ((Geometry)StreamGeometry.Parse(layer.Path), layer.Tone)).ToList();
        }

        return shapes;
    }

    private static Color Mix(Color color, Color other, double part) => Color.FromRgb(
        (byte)(color.R + ((other.R - color.R) * part)), (byte)(color.G + ((other.G - color.G) * part)), (byte)(color.B + ((other.B - color.B) * part)));

    private static string Circle(double x, double y, double radius) =>
        string.Create(CultureInfo.InvariantCulture, $"M {x - radius},{y} A {radius},{radius} 0 1 0 {x + radius},{y} A {radius},{radius} 0 1 0 {x - radius},{y} Z ");

    private static string Star(double x, double y, double outer, double inner, int points)
    {
        var corners = Enumerable.Range(0, points * 2).Select(i =>
        {
            var angle = (Math.PI * i / points) - (Math.PI / 2);
            var reach = i % 2 == 0 ? outer : inner;
            return string.Create(CultureInfo.InvariantCulture, $"{x + (reach * Math.Cos(angle)):0.##},{y + (reach * Math.Sin(angle)):0.##}");
        });
        return "M " + string.Join(" L ", corners) + " Z ";
    }
}
