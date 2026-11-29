using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SkiaSharp;
using VibeShelf.Core;

namespace VibeShelf.Api;

/// <summary>
/// Small JPEG versions of post images for the moodboard, which shows a hundred or more at once.
/// Made on first request and kept in the data directory's thumbs/ folder.
/// </summary>
public sealed partial class Thumbnails(DataPaths paths, ILogger<Thumbnails> logger)
{
    /// <summary>Wide enough for a 240px board tile on a 1.5x screen.</summary>
    public const int Width = 400;

    private readonly string _dir = Directory.CreateDirectory(Path.Combine(paths.Root, "thumbs")).FullName;
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new();
    // Shared hosting: don't let a zoomed-out board pin every core decoding JPEGs.
    private readonly SemaphoreSlim _throttle = new(3);

    public bool Exists(string file) => File.Exists(Path.Combine(_dir, Path.ChangeExtension(file, ".jpg")));

    /// <summary>Path of the thumbnail for an image file name, or null if there is no such image.</summary>
    public async Task<string?> GetAsync(string file)
    {
        if (!SafeName().IsMatch(file)) return null;
        var thumb = Path.Combine(_dir, Path.ChangeExtension(file, ".jpg"));
        if (File.Exists(thumb)) return thumb;

        // Concurrent requests for the same image share one resize.
        var work = _inFlight.GetOrAdd(file, f => new Lazy<Task<string?>>(() => CreateAsync(f, thumb)));
        try
        {
            return await work.Value;
        }
        finally
        {
            _inFlight.TryRemove(file, out _);
        }
    }

    private async Task<string?> CreateAsync(string file, string thumb)
    {
        var source = Path.Combine(paths.Images, file);
        if (!File.Exists(source)) return null;

        await _throttle.WaitAsync();
        try
        {
            using var original = SKBitmap.Decode(source);
            if (original is null)
            {
                logger.LogWarning("Could not decode {File} for a thumbnail", file);
                return null;
            }
            // Already small: just re-encode, never upscale.
            var width = Math.Min(Width, original.Width);
            var height = Math.Max(1, (int)Math.Round(original.Height * (width / (double)original.Width)));
            using var resized = original.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var image = SKImage.FromBitmap(resized ?? original);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 78);

            // Write to a temp file first so a half-written thumbnail is never served.
            var temp = $"{thumb}.{Guid.NewGuid():N}.tmp";
            await using (var fs = File.Create(temp)) data.SaveTo(fs);
            File.Move(temp, thumb, overwrite: true);
            return thumb;
        }
        finally
        {
            _throttle.Release();
        }
    }

    /// <summary>Image file names as the pipeline writes them ("1lnx20c-0.jpg"); nothing that could leave the folder.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_-]+\.(jpg|jpeg|png|webp|gif)$")]
    private static partial Regex SafeName();
}

/// <summary>
/// Makes missing thumbnails in the background after startup, so the first visitor to the moodboard
/// after a data upload doesn't wait for a hundred resizes. One at a time with a pause in between:
/// shared hosting, and real requests come first. Set Thumbnails:Warm=false to switch it off.
/// </summary>
public sealed class ThumbnailWarmer(Thumbnails thumbnails, DataPaths paths, IConfiguration config, ILogger<ThumbnailWarmer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Thumbnails:Warm", true) || !Directory.Exists(paths.Images)) return;
        var made = 0;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            foreach (var file in Directory.EnumerateFiles(paths.Images).Select(Path.GetFileName).OfType<string>())
            {
                if (thumbnails.Exists(file)) continue;
                try
                {
                    if (await thumbnails.GetAsync(file) is not null) made++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Thumbnail for {File} failed: {Error}", file, ex.Message);
                }
                await Task.Delay(100, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // App shutting down (or IIS recycling it); the next start carries on where this left off.
        }
        // An exception escaping a BackgroundService stops the whole app, so nothing else may get out.
        catch (Exception ex)
        {
            logger.LogError(ex, "Thumbnail warm-up stopped");
        }
        if (made > 0) logger.LogInformation("Thumbnails: made {Made} in the background", made);
    }
}
