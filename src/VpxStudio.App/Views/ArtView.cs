using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace VpxStudio.App.Views;

/// <summary>Shows a picture from a file or from the app itself, which is read on a worker.</summary>
public sealed class ArtView : Image
{
    /// <summary>Wide enough for the largest place on a dense screen.</summary>
    private const int Dots = 320;
    private const int MostKept = 500;

    public static readonly StyledProperty<string?> FileProperty = AvaloniaProperty.Register<ArtView, string?>(nameof(File));
    public static readonly DirectProperty<ArtView, bool> IsMissingProperty = AvaloniaProperty.RegisterDirect<ArtView, bool>(nameof(IsMissing), view => view.IsMissing);

    private static readonly ConcurrentDictionary<string, Bitmap> Kept = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim Gate = new(4);

    public ArtView()
    {
        Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override Type StyleKeyOverride => typeof(Image);

    public string? File
    {
        get => GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    /// <summary>True when there is no picture, or none that can be read. It is not true while one is being read.</summary>
    public bool IsMissing
    {
        get;
        private set => SetAndRaise(IsMissingProperty, ref field, value);
    } = true;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FileProperty)
        {
            return;
        }

        var file = File;
        IsMissing = file is null;
        Source = file is not null && Kept.TryGetValue(file, out var known) ? known : null;
        if (file is not null && Source is null)
        {
            _ = Task.Run(async () =>
            {
                var picture = await ReadAsync(file).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (File == file)
                    {
                        (Source, IsMissing) = (picture, picture is null);
                    }
                });
            });
        }
    }

    private static async Task<Bitmap?> ReadAsync(string file)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Kept.TryGetValue(file, out var known))
            {
                return known;
            }

            using var stream = file.StartsWith("avares:", StringComparison.Ordinal) ? AssetLoader.Open(new Uri(file)) : System.IO.File.OpenRead(file);
            var picture = Bitmap.DecodeToWidth(stream, Dots);
            if (Kept.Count >= MostKept)
            {
                Kept.Clear();
            }

            return Kept[file] = picture;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // A damaged picture is shown as a missing one.
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}
