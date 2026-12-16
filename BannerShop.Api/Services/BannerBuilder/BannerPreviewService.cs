using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BannerShop.Core.Enums;
using BannerShop.Core.Helpers;
using SkiaSharp;

namespace BannerShop.Api.Services.BannerBuilder;

/// <summary>
/// Generates server-side banner preview images with eyelet overlays and serves them
/// via opaque GUID-based URLs so callers cannot manipulate the output dimensions.
///
/// Preview size is fixed at <see cref="FixedMaxPx"/> pixels on the longer side —
/// this value is intentionally not a public API parameter.
///
/// Cache: previews are written to {LocalRoot}/banner-builder/preview-cache/{guid}.jpg.
/// The GUID is a deterministic MD5 hash of (sourceStoragePath, widthCm, heightCm, eyelet)
/// so the same inputs always reuse the same cache file without a database lookup.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Image processing + file I/O wrapper — tested via integration with real image files")]
public sealed class BannerPreviewService
{
    // ── Fixed server-controlled constants (never exposed to callers) ───────────
    /// <summary>Maximum pixel length on the longer side of the generated preview.</summary>
    private const int FixedMaxPx = 800;

    /// <summary>
    /// Eyelet circle radius in pixels.  Fixed at 4 (⇒ 8 px diameter) so eyelets remain
    /// clearly visible even on small thumbnails.
    /// </summary>
    private const int EyeletRadius = 4;

    // Bright red fill + 1 px black border for maximum visibility.
    private static readonly SKColor EyeletFill = new(255, 40, 40);

    // Validates that a GUID string is exactly 32 lowercase hex digits (our MD5 format).
    private static readonly Regex GuidPattern =
        new(@"^[0-9a-f]{32}$", RegexOptions.Compiled);

    private readonly BannerFileStorage _storage;
    private readonly ILogger<BannerPreviewService> _logger;

    public BannerPreviewService(
        BannerFileStorage storage,
        ILogger<BannerPreviewService> logger)
    {
        _storage = storage;
        _logger  = logger;
    }

    // ── Public API ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the opaque GUID for a banner preview with eyelet overlay.
    /// If the preview has not been generated yet it is created and cached.
    ///
    /// Pass the result to <see cref="ResolvePreviewPath"/> to get the filesystem path,
    /// or surface it to the frontend as <c>/api/banner-preview/{guid}</c>.
    /// </summary>
    /// <param name="sourceStoragePath">
    ///   Relative storage path of the source image (e.g. <c>BannerDesign.PreviewStoragePath</c>
    ///   or <c>BannerDesign.StoragePath</c>).
    /// </param>
    /// <param name="widthCm">Banner physical width in cm (used for eyelet placement).</param>
    /// <param name="heightCm">Banner physical height in cm (used for eyelet placement).</param>
    /// <param name="eyelet">Which eyelet option to overlay.</param>
    public async Task<string> GetPreviewGuidAsync(
        string sourceStoragePath,
        int widthCm,
        int heightCm,
        EyeletOption eyelet,
        CancellationToken ct = default)
    {
        var guid = ComputeGuid(sourceStoragePath, widthCm, heightCm, eyelet);
        var cachePath = GetCachePath(guid);

        if (!File.Exists(cachePath))
        {
            var sourceAbs = _storage.AbsolutePathFor(sourceStoragePath);
            await Task.Run(() => GenerateCachedPreview(sourceAbs, cachePath, widthCm, heightCm, eyelet, ct), ct);
        }

        return guid;
    }

    /// <summary>
    /// Returns the absolute filesystem path for a cached preview,
    /// or <see langword="null"/> if the GUID is invalid or the cache file is missing.
    /// </summary>
    public string? ResolvePreviewPath(string? guid)
    {
        if (guid is null || !GuidPattern.IsMatch(guid)) return null;
        var path = GetCachePath(guid);
        return File.Exists(path) ? path : null;
    }

    // ── Private helpers ─────────────────────────────────────────────────────────

    private void GenerateCachedPreview(
        string sourceAbsPath,
        string outputAbsPath,
        int widthCm,
        int heightCm,
        EyeletOption eyelet,
        CancellationToken ct)
    {
        if (!File.Exists(sourceAbsPath))
        {
            _logger.LogWarning(
                "BannerPreviewService: source file not found at {Path}; skipping generation.",
                sourceAbsPath);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputAbsPath)!);

        using var img = RasterImage.DecodeThumbnail(sourceAbsPath, FixedMaxPx);

        if (eyelet != EyeletOption.None && widthCm > 0 && heightCm > 0)
        {
            var positions = EyeletPositionHelper.GetPixelPositions(
                img.Width, img.Height, widthCm, heightCm, eyelet);

            if (positions.Count > 0)
                DrawEyelets(img, positions);
        }

        RasterImage.Save(img, outputAbsPath, SKEncodedImageFormat.Jpeg, 82, ct);

        _logger.LogDebug(
            "BannerPreviewService: generated preview {Output} ({W}×{H}px, eyelet={Eyelet}).",
            outputAbsPath, img.Width, img.Height, eyelet);
    }

    // Red fill and a one-pixel black border, centered on the same artwork pixels.
    private static void DrawEyelets(SKBitmap image, IReadOnlyList<(int X, int Y)> positions)
    {
        // Thumbnails use RGBA8888. Write opaque marker pixels without re-blending the artwork.
        const int outer = EyeletRadius + 1;
        var pixels = image.GetPixelSpan();
        foreach (var (cx, cy) in positions)
        {
            for (var dy = -outer; dy <= outer; dy++)
            for (var dx = -outer; dx <= outer; dx++)
            {
                var x = cx + dx;
                var y = cy + dy;
                var distanceSquared = dx * dx + dy * dy;
                if (x < 0 || y < 0 || x >= image.Width || y >= image.Height ||
                    distanceSquared > outer * outer) continue;
                var color = distanceSquared <= EyeletRadius * EyeletRadius ? EyeletFill : SKColors.Black;
                var offset = y * image.RowBytes + x * 4;
                pixels[offset] = color.Red;
                pixels[offset + 1] = color.Green;
                pixels[offset + 2] = color.Blue;
                pixels[offset + 3] = color.Alpha;
            }
        }
    }

    private string GetCachePath(string guid)
    {
        // Stored under {LocalRoot}/banner-builder/preview-cache/{guid}.jpg
        // so it lives alongside the existing banner-builder uploads.
        var cacheDir = Path.Combine(
            _storage.AbsolutePathFor(BannerFileStorage.SubFolder),
            "preview-cache");
        return Path.Combine(cacheDir, $"{guid}.jpg");
    }

    /// <summary>
    /// Computes a deterministic, path-safe GUID (lowercase hex MD5) from the inputs.
    /// Same inputs always map to the same GUID → same cache file.
    /// </summary>
    private static string ComputeGuid(
        string sourceStoragePath, int widthCm, int heightCm, EyeletOption eyelet)
    {
        var key = $"{sourceStoragePath}|{widthCm}|{heightCm}|{(int)eyelet}|{FixedMaxPx}";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
