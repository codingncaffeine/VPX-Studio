using SkiaSharp;

namespace VpxStudio.App.Services;

/// <summary>Turns pictures round. It works on the caller's thread: call it from a worker.</summary>
public static class PictureTurner
{
    /// <summary>A picture lying on its side, turned by half a turn. One that stands upright is given back as it is; null when it can't be read.</summary>
    public static byte[]? HalfTurn(byte[] picture)
    {
        // Something that is no picture has no codec, and decoding without one throws.
        using var data = SKData.CreateCopy(picture);
        using var codec = SKCodec.Create(data);
        using var from = codec is null ? null : SKBitmap.Decode(codec);
        if (from is null)
        {
            return null;
        }

        if (from.Height >= from.Width)
        {
            return picture;
        }

        using var to = new SKBitmap(from.Info);
        using (var canvas = new SKCanvas(to))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.RotateDegrees(180, from.Width / 2f, from.Height / 2f);
            canvas.DrawBitmap(from, 0, 0);
        }

        using var turned = to.Encode(SKEncodedImageFormat.Png, 100);
        return turned?.ToArray();
    }
}
