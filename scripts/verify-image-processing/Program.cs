using BannerShop.Api.Services.BannerBuilder;
using BannerShop.Core.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkiaSharp;

using var temp = new TempDirectory();
string PathFor(string name) => Path.Combine(temp.Root, name);
var images = new ImageProcessingService();
var ct = CancellationToken.None;

using var artwork = new SKBitmap(1600, 800);
using (var canvas = new SKCanvas(artwork))
{
    canvas.Clear(SKColors.Blue);
    using var paint = new SKPaint { Color = SKColors.Red };
    canvas.DrawRect(0, 0, 800, 400, paint);
}

foreach (var format in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp })
{
    var input = PathFor(format.ToString());
    using (var data = artwork.Encode(format, 90))
    using (var file = File.Create(input))
        data.SaveTo(file);

    Check(await images.ReadDimensionsAsync(input, ct) == (1600, 800), $"{format}: identify content, not extension");
    foreach (var (angle, width, height, x, y) in new[]
    {
        (0, 800, 400, 100, 100),
        (90, 400, 800, 300, 100),
        (180, 800, 400, 700, 300),
        (270, 400, 800, 100, 700)
    })
    {
        var preview = PathFor("preview.jpg");
        Check(await images.GeneratePreviewAsync(input, preview, angle, 800, 82, ct) == (width, height),
            $"{format}: rotation {angle}° and longest-side resize");
        using var codec = SKCodec.Create(preview);
        using var bitmap = SKBitmap.Decode(codec);
        Check(codec.EncodedFormat == SKEncodedImageFormat.Jpeg && (bitmap.Width, bitmap.Height) == (width, height),
            $"{format}: preview JPEG dimensions");
        Check(IsRed(bitmap.GetPixel(x, y)) && bitmap.GetPixel(width - x, height - y).Blue > 220,
            $"{format}: rotation {angle}° moves the correct pixels");
    }
}

// The middle of a wide image becomes the whole crop, including translucent pixels.
var source = PathFor("alpha.png");
using (var alpha = new SKBitmap(120, 40))
{
    alpha.Erase(SKColors.Blue);
    using var canvas = new SKCanvas(alpha);
    using var paint = new SKPaint { Color = new SKColor(200, 120, 60, 128), BlendMode = SKBlendMode.Src };
    canvas.DrawRect(40, 0, 40, 40, paint);
    using var output = File.Create(source);
    Check(alpha.Encode(output, SKEncodedImageFormat.Png, 100), "write transparent fixture");
}
var crop = PathFor("crop.png");
Check(await images.CenterCropAsync(source, crop, 1, 1, ct) == (40, 40), "center crop returned dimensions");
using (var codec = SKCodec.Create(crop))
using (var bitmap = SKBitmap.Decode(codec))
{
    Check(codec.EncodedFormat == SKEncodedImageFormat.Png && (bitmap.Width, bitmap.Height) == (40, 40),
        "center crop saved dimensions and format");
    foreach (var color in new[] { bitmap.GetPixel(0, 0), bitmap.GetPixel(39, 39) })
        Check(color.Alpha == 128 && Math.Abs(color.Red - 200) <= 2 && Math.Abs(color.Blue - 60) <= 2,
            "center crop retains the original translucent artwork");
}

// JPEG has no alpha, but its source RGB should not darken after rotation or resizing.
foreach (var (angle, cap) in new[] { (0, 120), (90, 120), (270, 60) })
{
    var preview = PathFor("alpha-preview.jpg");
    var size = await images.GeneratePreviewAsync(source, preview, angle, cap, 95, ct);
    using var bitmap = SKBitmap.Decode(preview);
    var pixel = bitmap.GetPixel(size.WidthPx / 2, size.HeightPx / 2);
    Check(Math.Abs(pixel.Red - 200) < 12 && Math.Abs(pixel.Blue - 60) < 12,
        $"translucent artwork keeps its RGB in JPEG preview ({angle}°, cap {cap})");
}

var pdf = PathFor("two-pages.pdf");
using (var doc = SKDocument.CreatePdf(pdf))
{
    doc.BeginPage(144, 72).Clear(SKColors.Red);
    doc.EndPage();
    doc.BeginPage(72, 144).Clear(SKColors.Blue);
    doc.EndPage();
    doc.Close();
}
var rendered = PathFor("pdf-preview.png");
Check(await images.RenderPdfFirstPageToPngAsync(pdf, rendered, ct) == (400, 200), "first PDF page at 200 DPI");
using (var codec = SKCodec.Create(rendered))
using (var bitmap = SKBitmap.Decode(codec))
    Check(codec.EncodedFormat == SKEncodedImageFormat.Png && (bitmap.Width, bitmap.Height) == (400, 200) &&
        IsRed(bitmap.GetPixel(200, 100)), "PDF PNG contains page one, not page two");

var storage = new BannerFileStorage(Options.Create(new FileStorageOptions { LocalRoot = temp.Root }));
var banners = new BannerPreviewService(storage, NullLogger<BannerPreviewService>.Instance);
var noEyelets = await banners.GetPreviewGuidAsync("Png", 300, 150, EyeletOption.None);
var withEyelets = await banners.GetPreviewGuidAsync("Png", 300, 150, EyeletOption.FourCorners);
Check(noEyelets != withEyelets, "eyelet choice affects cache key");
using (var plain = SKBitmap.Decode(banners.ResolvePreviewPath(noEyelets)!))
using (var overlay = SKBitmap.Decode(banners.ResolvePreviewPath(withEyelets)!))
{
    Check((overlay.Width, overlay.Height) == (800, 400), "banner preview uses the fixed size cap");
    Check(plain.GetPixel(785, 15).Blue > 220 && IsRed(overlay.GetPixel(785, 15)), "eyelet drawn over the artwork");
}
File.Delete(PathFor("Png"));
Check(await banners.GetPreviewGuidAsync("Png", 300, 150, EyeletOption.FourCorners) == withEyelets &&
    banners.ResolvePreviewPath(withEyelets) is not null, "cached preview is reusable without the source");
Console.WriteLine("PASS: PNG/JPEG/WebP identification, rotation and resizing; center crop with alpha; first-page PDF at 200 DPI; banner eyelets and cache.");

static bool IsRed(SKColor c) => c.Red > 150 && c.Green < 100 && c.Blue < 100;
static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class TempDirectory : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("bannershop-image-smoke-").FullName;
    public void Dispose() => Directory.Delete(Root, recursive: true);
}
