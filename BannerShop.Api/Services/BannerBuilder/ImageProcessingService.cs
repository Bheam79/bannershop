using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace BannerShop.Api.Services.BannerBuilder;

/// <summary>
/// Image processing backed by SkiaSharp (raster) and PDFtoImage (PDF→PNG).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "File-system + PDFium + SkiaSharp wrapper — tested via integration with real image files")]
public sealed class ImageProcessingService : IImageProcessingService
{
    public Task<(int WidthPx, int HeightPx)> ReadDimensionsAsync(string absolutePath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var codec = RasterImage.OpenCodec(absolutePath);
        return Task.FromResult((codec.Info.Width, codec.Info.Height));
    }

    public Task<(int WidthPx, int HeightPx)> RenderPdfFirstPageToPngAsync(
        string pdfAbsolutePath, string outputAbsolutePath, CancellationToken ct)
    {
        // PDFium rendering is synchronous.
        return Task.Run(() =>
        {
            using var pdfStream = File.OpenRead(pdfAbsolutePath);
            using var page = PDFtoImage.Conversion.ToImage(pdfStream, page: (Index)0,
                options: new PDFtoImage.RenderOptions { Dpi = 200 });
            RasterImage.Save(page, outputAbsolutePath, SKEncodedImageFormat.Png, 100, ct);
            return (page.Width, page.Height);
        }, ct);
    }

    public Task<(int WidthPx, int HeightPx)> GeneratePreviewAsync(
        string sourceAbsolutePath, string outputAbsolutePath,
        int rotationDegrees, int maxWidth, int quality, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            using var thumbnail = RasterImage.DecodeThumbnail(sourceAbsolutePath, maxWidth);
            var rotation = BannerDimensions.NormalizeRotation(rotationDegrees);
            using var rotated = rotation == 0 ? null : RotateThumbnail(thumbnail, rotation);
            var preview = rotated ?? thumbnail;
            RasterImage.Save(preview, outputAbsolutePath, SKEncodedImageFormat.Jpeg, quality, ct);
            return (preview.Width, preview.Height);
        }, ct);
    }

    private static SKBitmap RotateThumbnail(SKBitmap source, int rotation)
    {
        // Quarter turns are exact pixel moves. Keep straight RGB untouched for JPEG.
        var (width, height) = (source.Width, source.Height);
        var info = rotation == 180 ? source.Info : source.Info.WithSize(height, width);
        var rotated = new SKBitmap(info);
        var input = MemoryMarshal.Cast<byte, uint>(source.GetPixelSpan());
        var output = MemoryMarshal.Cast<byte, uint>(rotated.GetPixelSpan());
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = rotation switch
            {
                90 => x * height + (height - 1 - y),
                180 => (height - 1 - y) * width + (width - 1 - x),
                _ => (width - 1 - x) * height + y // 270°
            };
            output[offset] = input[y * width + x];
        }
        return rotated;
    }

    public Task<(int WidthPx, int HeightPx)> CenterCropAsync(
        string sourceAbsolutePath, string outputAbsolutePath,
        int ratioWidth, int ratioHeight, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            if (ratioWidth <= 0 || ratioHeight <= 0)
                throw new ArgumentException("Aspect ratio components must be positive.");

            // Keep straight alpha when cropping print output: no interpolation or re-blending.
            using var source = RasterImage.Decode(sourceAbsolutePath, preserveStraightAlpha: true);
            var srcW = source.Width;
            var srcH = source.Height;
            var targetRatio = (double)ratioWidth / ratioHeight;
            var cropW = srcW;
            var cropH = srcH;
            if ((double)srcW / srcH > targetRatio)
                cropW = Math.Max(1, (int)Math.Round(srcH * targetRatio));
            else
                cropH = Math.Max(1, (int)Math.Round(srcW / targetRatio));

            var offX = (srcW - cropW) / 2;
            var offY = (srcH - cropH) / 2;

            using var crop = new SKBitmap();
            if (!source.ExtractSubset(crop, SKRectI.Create(offX, offY, cropW, cropH)))
                throw new InvalidDataException("Could not crop raster image.");
            RasterImage.Save(crop, outputAbsolutePath, SKEncodedImageFormat.Png, 100, ct);
            return (crop.Width, crop.Height);
        }, ct);
    }
}
