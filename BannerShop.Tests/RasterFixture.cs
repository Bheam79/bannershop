using SkiaSharp;

namespace BannerShop.Tests;

internal static class RasterFixture
{
    internal static void Write(string path, int width, int height, SKColor color,
        SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var output = File.Create(path);
        if (!bitmap.Encode(output, format, 95))
            throw new IOException("Could not encode raster test fixture.");
    }
}
