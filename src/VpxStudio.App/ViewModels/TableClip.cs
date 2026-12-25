using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using VpxStudio.App.Services;
using VpxStudio.Core.Library;
using VpxStudio.Core.Media;

namespace VpxStudio.App.ViewModels;

/// <summary>A table's own video, played into one picture that a window shows. Disposing it ends the video; its last picture stays.</summary>
public sealed class TableClip(IVideoSource source) : IDisposable
{
    private volatile bool _ended;

    /// <summary>Finds what plays the table's video. Null when it has none, or nothing here plays videos. Looks at the disk: call it from a worker.</summary>
    /// <param name="services">The app's services.</param>
    /// <param name="table">The table.</param>
    /// <param name="width">The most dots the pictures are to be wide.</param>
    public static TableClip? Find(AppServices services, LocalTable table, int width)
    {
        var program = services.Settings.Read(settings => settings.VisualPinballPath);
        return TableArt.FindVideo(table, TableArt.Playfield) is { } file && services.FindVideoPlayer(program)?.Invoke(file, width) is { } source ? new TableClip(source) : null;
    }

    /// <summary>Starts the video. Both callbacks come on the window's thread, and none comes once it has been disposed.</summary>
    /// <param name="began">The first picture is there, with the angle to turn it by so that the table stands upright.</param>
    /// <param name="next">The picture has changed.</param>
    public async Task StartAsync(Action<Bitmap, double> began, Action next)
    {
        WriteableBitmap? bitmap = null;
        source.Frame += frame =>
        {
            var begins = bitmap is null;
            bitmap ??= new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Copy(frame, bitmap);
            Dispatcher.UIThread.Post(() =>
            {
                if (_ended)
                {
                    return;
                }

                if (begins)
                {
                    // Front ends keep the playfield as a cabinet's screen shows it, lying on its side with the flippers on the right.
                    began(bitmap, frame.Width > frame.Height ? 90 : 0);
                }

                next();
            });
        };
        try
        {
            await Task.Run(source.Start);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The still picture stays.
        }
    }

    public void Dispose()
    {
        _ended = true;
        source.Dispose();
    }

    private static void Copy(VideoFrame frame, WriteableBitmap bitmap)
    {
        if (bitmap.PixelSize != new PixelSize(frame.Width, frame.Height) || !MemoryMarshal.TryGetArray(frame.Pixels, out var pixels))
        {
            return;
        }

        using var to = bitmap.Lock();
        for (var row = 0; row < frame.Height; row++)
        {
            Marshal.Copy(pixels.Array!, pixels.Offset + (row * frame.Width * 4), to.Address + (row * to.RowBytes), frame.Width * 4);
        }
    }
}
