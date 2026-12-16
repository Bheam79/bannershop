using SkiaSharp;

namespace BannerShop.Api.Services.BannerBuilder;

/// <summary>Shared raster file I/O for the banner pipelines.</summary>
internal static class RasterImage
{
    internal static readonly SKSamplingOptions ResizeSampling = new(SKCubicResampler.CatmullRom);

    // Open only the codec when inspecting dimensions or format; don't allocate a pixel buffer.
    internal static SKCodec OpenCodec(string path) =>
        SKCodec.Create(path) ?? throw new InvalidDataException("Unsupported or invalid raster image.");

    internal static SKBitmap Decode(string path, bool preserveStraightAlpha = false)
    {
        using var codec = OpenCodec(path);
        return Decode(codec, preserveStraightAlpha);
    }

    internal static SKBitmap Decode(SKCodec codec, bool preserveStraightAlpha = false)
    {
        var info = codec.Info.WithColorType(SKColorType.Rgba8888);
        if (info.AlphaType != SKAlphaType.Opaque)
            info = info.WithAlphaType(preserveStraightAlpha ? SKAlphaType.Unpremul : SKAlphaType.Premul);

        var bitmap = new SKBitmap(info);
        try
        {
            // SKBitmap.Decode also returns a bitmap for incomplete input. Require a full decode.
            var result = codec.GetPixels(info, bitmap.GetPixels());
            if (result != SKCodecResult.Success)
                throw new InvalidDataException($"Could not decode raster image ({result}).");
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static SKBitmap DecodeThumbnail(string path, int longestSide)
    {
        using var codec = OpenCodec(path);
        var size = LimitSize(codec.Info.Width, codec.Info.Height, longestSide);
        // JPEG discards alpha. Without resizing, keep the source RGB as-is.
        if (size == codec.Info.Size) return Decode(codec, preserveStraightAlpha: true);

        // Filter premultiplied pixels to avoid transparent colour bleeding, then return
        // straight RGB so the JPEG encoder won't darken translucent colours.
        using var source = Decode(codec);
        var info = source.Info.WithSize(size);
        if (info.AlphaType == SKAlphaType.Premul)
            info = info.WithAlphaType(SKAlphaType.Unpremul);
        return source.Resize(info, ResizeSampling)
            ?? throw new InvalidDataException("Could not resize raster image.");
    }

    private static SKSizeI LimitSize(int width, int height, int longestSide)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(longestSide);
        var longer = Math.Max(width, height);
        if (longer <= longestSide) return new SKSizeI(width, height);
        var scale = (double)longestSide / longer;
        return new SKSizeI(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
    }

    internal static void Save(SKBitmap bitmap, string path, SKEncodedImageFormat format, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var file = File.Create(path);
        if (!bitmap.Encode(file, format, quality))
            throw new IOException($"Could not encode {format} image.");
    }
}
