using SkiaSharp;

namespace VibeShelf.Core;

/// <summary>
/// A downloaded image ready to store: the full-size file, its extension (".webp", or the original's
/// for animations), a moodboard thumbnail (always WebP) and the full image's upright size.
/// </summary>
public sealed record EncodedImage(byte[] Full, string Extension, byte[] Thumb, int Width, int Height);

/// <summary>
/// Re-encodes downloaded images as WebP, which is about a third smaller than JPEG and far smaller
/// than PNG at the same look. Done once at ingest time, so the site only serves files.
/// </summary>
public static class ImageEncoder
{
    public const int Quality = 80;
    /// <summary>Reddit previews are at most 1080px; this only shrinks the odd full-size original.</summary>
    public const int MaxWidth = 1600;
    /// <summary>Wide enough for a 240px moodboard tile on a 1.5x screen.</summary>
    public const int ThumbWidth = 400;

    /// <summary>Full image plus thumbnail, or null when the bytes aren't an image Skia can read.</summary>
    public static EncodedImage? Encode(byte[] source)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        // Re-encoding an animation would keep only its first frame: store it as it came.
        var animated = codec.FrameCount > 1 && codec.EncodedFormat is SKEncodedImageFormat.Gif or SKEncodedImageFormat.Webp;
        var originalExtension = codec.EncodedFormat == SKEncodedImageFormat.Gif ? ".gif" : ".webp";

        using var upright = DecodeUpright(codec);
        if (upright is null) return null;

        using var thumb = Shrink(upright, ThumbWidth);
        var thumbBytes = Webp(thumb ?? upright);
        if (animated) return new EncodedImage(source, originalExtension, thumbBytes, upright.Width, upright.Height);

        using var full = Shrink(upright, MaxWidth);
        var fullBitmap = full ?? upright;
        return new EncodedImage(Webp(fullBitmap), ".webp", thumbBytes, fullBitmap.Width, fullBitmap.Height);
    }

    /// <summary>One still WebP at most <paramref name="maxWidth"/> wide (book covers), or null if unreadable.</summary>
    public static byte[]? EncodeStill(byte[] source, int maxWidth = MaxWidth)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        using var upright = DecodeUpright(codec);
        if (upright is null) return null;
        using var small = Shrink(upright, maxWidth);
        return Webp(small ?? upright);
    }

    private static byte[] Webp(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, Quality);
        return encoded.ToArray();
    }

    /// <summary>A copy at most <paramref name="width"/> wide, or null if it already fits (never upscales).</summary>
    private static SKBitmap? Shrink(SKBitmap source, int width)
    {
        if (source.Width <= width) return null;
        var height = Math.Max(1, (int)Math.Round(source.Height * (width / (double)source.Width)));
        return source.Resize(new SKImageInfo(width, height, source.ColorType, source.AlphaType), new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    /// <summary>
    /// Decodes the first frame and applies the EXIF orientation. Browsers rotate JPEGs by it, but the
    /// WebP we write has no EXIF, so a phone photo would otherwise end up sideways.
    /// </summary>
    private static SKBitmap? DecodeUpright(SKCodec codec)
    {
        var info = codec.Info.WithColorType(SKImageInfo.PlatformColorType)
            .WithAlphaType(codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var decoded = new SKBitmap(info);
        var result = codec.GetPixels(info, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            decoded.Dispose();
            return null;
        }

        var origin = codec.EncodedOrigin;
        if (origin is SKEncodedOrigin.TopLeft) return decoded;

        float w = decoded.Width, h = decoded.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        // x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY
        var m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),     // mirrored
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), // 180°
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),   // flipped
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // transposed
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),     // 90° clockwise
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), // transversed
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),   // 90° counter-clockwise
            _ => SKMatrix.Identity,
        };
        var rotated = new SKBitmap(swap ? info.WithSize(decoded.Height, decoded.Width) : info);
        using (var canvas = new SKCanvas(rotated))
        {
            canvas.SetMatrix(m);
            canvas.DrawBitmap(decoded, 0, 0);
        }
        decoded.Dispose();
        return rotated;
    }
}
