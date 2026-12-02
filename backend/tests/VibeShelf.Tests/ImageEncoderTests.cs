using SkiaSharp;
using VibeShelf.Core;

namespace VibeShelf.Tests;

public sealed class ImageEncoderTests
{
    [Fact]
    public void Large_jpeg_becomes_capped_webp_with_400px_thumbnail()
    {
        var encoded = ImageEncoder.Encode(TestImages.Jpeg(2000, 1000))!;

        Assert.Equal(".webp", encoded.Extension);
        Assert.Equal((1600, 800), (encoded.Width, encoded.Height));
        AssertWebp(encoded.Full, 1600, 800);
        AssertWebp(encoded.Thumb, 400, 200);
    }

    [Fact]
    public void Small_png_keeps_its_size_and_transparency()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(300, 200, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap)) canvas.DrawRect(0, 0, 150, 200, new SKPaint { Color = SKColors.Red });
        using var png = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);

        var encoded = ImageEncoder.Encode(png.ToArray())!;

        Assert.Equal((300, 200), (encoded.Width, encoded.Height)); // never upscaled
        AssertWebp(encoded.Thumb, 300, 200);
        using var decoded = SKBitmap.Decode(encoded.Full);
        Assert.True(decoded.GetPixel(250, 100).Alpha < 10);
        Assert.True(decoded.GetPixel(50, 100).Red > 200);
    }

    [Fact]
    public void Animated_gif_is_kept_as_is_with_a_webp_thumbnail()
    {
        var gif = TestImages.AnimatedGif();

        var encoded = ImageEncoder.Encode(gif)!;

        Assert.Equal(".gif", encoded.Extension);
        Assert.Equal(gif, encoded.Full);
        AssertWebp(encoded.Thumb, 1, 1);
    }

    [Fact]
    public void Unreadable_bytes_give_null()
    {
        Assert.Null(ImageEncoder.Encode(new byte[5000]));
        Assert.Null(ImageEncoder.EncodeStill(new byte[5000]));
    }

    private static void AssertWebp(byte[] bytes, int width, int height)
    {
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        using var decoded = SKBitmap.Decode(bytes);
        Assert.Equal((width, height), (decoded.Width, decoded.Height));
    }
}

internal static class TestImages
{
    /// <summary>A noisy JPEG, so it's well over Open Library's 1 KB placeholder size.</summary>
    public static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        var random = new Random(42);
        for (var y = 0; y < height; y += 4)
        for (var x = 0; x < width; x += 4)
            bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>A two-frame 1x1 GIF (Skia can read GIFs but not write them).</summary>
    public static byte[] AnimatedGif()
    {
        byte[] header = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00, 0x01, 0x00, 0x80, 0x00, 0x00, 0xFF, 0x00, 0x00, 0x00, 0x00, 0xFF];
        byte[] loop = [0x21, 0xFF, 0x0B, .. "NETSCAPE2.0"u8, 0x03, 0x01, 0x00, 0x00, 0x00];
        // Graphic control (10/100 s delay), image descriptor, LZW data for one pixel of colour 0 or 1.
        byte[] Frame(byte pixelData) =>
            [0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00, 0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x02, 0x02, pixelData, 0x01, 0x00];
        return [.. header, .. loop, .. Frame(0x44), .. Frame(0x4C), 0x3B];
    }
}
