using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VpxStudio.Core.Net;

namespace VpxStudio.App.Services;

/// <summary>Something that shows a picture and can give it back when memory is wanted for newer ones.</summary>
public interface IThumbnailHolder
{
    /// <summary>Called on the UI thread with the decoded picture, or null when it could not be had.</summary>
    void SetThumbnail(Bitmap? bitmap, bool skipped);

    /// <summary>Called on the UI thread when the picture is taken back.</summary>
    void ReleaseThumbnail();
}

/// <summary>
/// Loads preview pictures for the cards: downloaded and decoded on worker threads, a few at a time, and handed to
/// the card on the UI thread. Only the most recently shown pictures are kept in memory.
/// </summary>
public sealed class Thumbnails(ImageCache cache)
{
    /// <summary>Cards wait in line; a card asked for this many requests ago has scrolled out of sight.</summary>
    private const int StaleAfter = 120;
    private const int Kept = 300;

    private readonly SemaphoreSlim _gate = new(6);
    private readonly LinkedList<IThumbnailHolder> _recent = new();
    private long _sequence;

    /// <summary>Asks for a card's picture. Call on the UI thread.</summary>
    public void Request(IThumbnailHolder holder, string url, int width)
    {
        var sequence = Interlocked.Increment(ref _sequence);
        _ = Task.Run(async () =>
        {
            Bitmap? bitmap = null;
            var skipped = false;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Interlocked.Read(ref _sequence) - sequence > StaleAfter)
                {
                    skipped = true;
                }
                else
                {
                    bitmap = await DecodeAsync(url, width).ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }

            Dispatcher.UIThread.Post(() =>
            {
                holder.SetThumbnail(bitmap, skipped);
                if (bitmap is not null)
                {
                    Keep(holder);
                }
            });
        });
    }

    /// <summary>
    /// Downloads (once) and decodes a picture at the given width, or as it is without one. Runs on the caller's
    /// thread: call it from a worker.
    /// </summary>
    public async Task<Bitmap?> DecodeAsync(string url, int? width = null)
    {
        try
        {
            var path = await cache.GetAsync(url).ConfigureAwait(false);
            if (path is null)
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            return width is { } wanted ? Bitmap.DecodeToWidth(stream, wanted) : new Bitmap(stream);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UriFormatException)
        {
            // A damaged or unreadable picture is shown as a missing one.
            return null;
        }
    }

    private void Keep(IThumbnailHolder holder)
    {
        _recent.Remove(holder);
        _recent.AddLast(holder);
        while (_recent.Count > Kept)
        {
            var oldest = _recent.First!.Value;
            _recent.RemoveFirst();
            oldest.ReleaseThumbnail();
        }
    }
}
