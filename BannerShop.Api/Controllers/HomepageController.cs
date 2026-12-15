using BannerShop.Api.Models.Homepage;
using BannerShop.Api.Services.BannerBuilder;
using BannerShop.Core;
using BannerShop.Core.Entities;
using BannerShop.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BannerShop.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
public sealed class HomepageController(
    BannerShopDbContext db, IFileStore files, UploadValidator uploads) : ControllerBase
{
    private const int MaxImageBytes = 10 * 1024 * 1024;

    [HttpGet("api/homepage")]
    [AllowAnonymous]
    public async Task<HomepageDto> GetPublic(CancellationToken ct)
    {
        var shown = await OrderedExamples().Where(e => e.IsShown).Take(2).ToListAsync(ct);
        var featured = await db.HomepageShowcases.AsNoTracking()
            .Where(s => s.Id == HomepageShowcase.SingletonId && s.FeaturedTemplate != null)
            .Select(s => new HomepageFeaturedCategory(s.FeaturedTemplate!.Category.ToString(), s.FeaturedTemplate.NameNb))
            .SingleOrDefaultAsync(ct);

        return new HomepageDto(shown.Select(e => new HomepageHeroImage(ImageUrl(e), e.AltText)).ToList(), featured);
    }

    [HttpGet("api/admin/homepage")]
    public async Task<AdminHomepageDto> GetAdmin(CancellationToken ct)
    {
        var examples = await OrderedExamples().ToListAsync(ct);
        var featuredId = await db.HomepageShowcases.AsNoTracking()
            .Where(s => s.Id == HomepageShowcase.SingletonId)
            .Select(s => s.FeaturedTemplateId)
            .SingleOrDefaultAsync(ct);

        return new AdminHomepageDto(examples.Select(ToAdminExample).ToList(), featuredId);
    }

    [HttpPut("api/admin/homepage")]
    public async Task<IActionResult> Save(SaveHomepageRequest request, CancellationToken ct)
    {
        var examples = await db.HomepageExamples.ToDictionaryAsync(e => e.Id, ct);
        var ordered = request.OrderedExampleIds;
        if (ordered.Length != examples.Count || !examples.Keys.ToHashSet().SetEquals(ordered))
            return Conflict(new { error = "Bildelisten er endret. Last siden på nytt og prøv igjen." });

        var shown = request.ShownExampleIds.ToHashSet();
        if (shown.Count != 2 || !shown.All(examples.ContainsKey))
            return BadRequest(new { error = "Velg to forskjellige eksempelbilder." });

        if (request.FeaturedTemplateId is int templateId && !await db.BannerTemplates.AnyAsync(t => t.Id == templateId, ct))
            return BadRequest(new { error = "Den valgte feiringsmalen finnes ikke." });

        for (int i = 0; i < ordered.Length; i++)
        {
            var example = examples[ordered[i]];
            example.SortOrder = i;
            example.IsShown = shown.Contains(example.Id);
            // Publish the whole selection atomically, even if another admin has
            // saved since these rows were read. Do not merge individual flags.
            db.Entry(example).Property(e => e.SortOrder).IsModified = true;
            db.Entry(example).Property(e => e.IsShown).IsModified = true;
        }

        var settings = await db.HomepageShowcases.FindAsync([HomepageShowcase.SingletonId], ct);
        if (settings is null)
        {
            settings = new HomepageShowcase { Id = HomepageShowcase.SingletonId };
            db.HomepageShowcases.Add(settings);
        }
        settings.FeaturedTemplateId = request.FeaturedTemplateId;
        if (db.Entry(settings).State != EntityState.Added)
            db.Entry(settings).Property(s => s.FeaturedTemplateId).IsModified = true;

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("api/admin/homepage/examples")]
    [RequestSizeLimit(MaxImageBytes + 64 * 1024)]
    public async Task<IActionResult> UploadExample([FromForm] IFormFile image, [FromForm] string altText, CancellationToken ct)
    {
        altText = altText.Trim();
        if (altText.Length is 0 or > 160)
            return BadRequest(new { error = "Beskriv bildet med 1–160 tegn." });

        if (image.Length > MaxImageBytes)
            return BadRequest(new { error = "Bildet kan ikke være større enn 10 MB." });

        var (valid, error, extension) = await uploads.ValidateAsync(image, ct);
        if (extension == "pdf")
            return BadRequest(new { error = "Bruk et bilde i JPEG-, PNG- eller WebP-format." });
        if (!valid)
            return BadRequest(new { error });

        await using var content = image.OpenReadStream();
        var stored = await files.SaveAsync(content, image.ContentType, "homepage-examples", $"{Guid.NewGuid():N}.{extension}", ct);
        var example = new HomepageExample
        {
            ImagePath = stored.StoragePath,
            AltText = altText,
            SortOrder = int.MaxValue,
        };
        db.HomepageExamples.Add(example);
        await db.SaveChangesAsync(ct);
        return Ok(ToAdminExample(example));
    }

    private IQueryable<HomepageExample> OrderedExamples() =>
        db.HomepageExamples.AsNoTracking().OrderBy(e => e.SortOrder).ThenBy(e => e.Id);

    private string ImageUrl(HomepageExample example) =>
        example.ImagePath.StartsWith("/banners/", StringComparison.Ordinal)
            ? example.ImagePath
            : files.GetPublicUrl(example.ImagePath);

    private AdminHomepageExample ToAdminExample(HomepageExample example) =>
        new(example.Id, ImageUrl(example), example.AltText, example.IsShown);
}
