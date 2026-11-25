using BannerShop.Api.Models.Promotions;
using BannerShop.Api.Services.Promotions;
using BannerShop.Core.Entities;
using BannerShop.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BannerShop.Api.Controllers.Admin;

/// <summary>BANNERSH-318: CRUD for sitewide promotions.</summary>
[ApiController]
[Route("api/admin/promotions")]
[Authorize(Roles = "Admin")]
public class AdminPromotionsController : ControllerBase
{
    private readonly BannerShopDbContext _db;
    private readonly TimeProvider _time;

    public AdminPromotionsController(BannerShopDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    // ── GET /api/admin/promotions ────────────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var active = await PromotionPricing.GetActiveAsync(_db, _time.GetUtcNow().UtcDateTime, ct);
        var promos = await _db.Promotions.AsNoTracking()
            .OrderByDescending(p => p.StartsAtUtc)
            .ThenByDescending(p => p.Id)
            .ToListAsync(ct);
        return Ok(promos.Select(p => ToDto(p, active?.Id)));
    }

    // ── POST /api/admin/promotions ───────────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SavePromotionRequest req, CancellationToken ct)
    {
        if (Validate(req) is { } error) return BadRequest(new { error });

        var promo = new Promotion();
        Apply(promo, req);
        promo.CreatedAtUtc = promo.UpdatedAtUtc = _time.GetUtcNow().UtcDateTime;
        _db.Promotions.Add(promo);
        await _db.SaveChangesAsync(ct);

        return Ok(await ToDtoAsync(promo, ct));
    }

    // ── PUT /api/admin/promotions/{id} ───────────────────────────────────────
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] SavePromotionRequest req, CancellationToken ct)
    {
        var promo = await _db.Promotions.FindAsync([id], ct);
        if (promo is null) return NotFound();
        if (Validate(req) is { } error) return BadRequest(new { error });

        Apply(promo, req);
        promo.UpdatedAtUtc = _time.GetUtcNow().UtcDateTime;
        await _db.SaveChangesAsync(ct);

        return Ok(await ToDtoAsync(promo, ct));
    }

    // ── DELETE /api/admin/promotions/{id} ────────────────────────────────────
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var promo = await _db.Promotions.FindAsync([id], ct);
        if (promo is null) return NotFound();
        _db.Promotions.Remove(promo);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string? Validate(SavePromotionRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Name is required.";
        if (string.IsNullOrWhiteSpace(req.Title)) return "Title is required.";
        if (string.IsNullOrWhiteSpace(req.Text)) return "Text is required.";
        if (req.DiscountPercent <= 0 || req.DiscountPercent > 100) return "Discount must be between 0 and 100 %.";
        if (ToUtc(req.EndsAtUtc) <= ToUtc(req.StartsAtUtc)) return "End must be after start.";
        return null;
    }

    private static void Apply(Promotion promo, SavePromotionRequest req)
    {
        promo.Name = req.Name.Trim();
        promo.Title = req.Title.Trim();
        promo.Text = req.Text.Trim();
        promo.DiscountPercent = decimal.Round(req.DiscountPercent, 2);
        promo.StartsAtUtc = ToUtc(req.StartsAtUtc);
        promo.EndsAtUtc = ToUtc(req.EndsAtUtc);
        promo.IsEnabled = req.IsEnabled;
    }

    /// <summary>Clients send ISO timestamps with an offset; unspecified kinds are treated as UTC.</summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private async Task<PromotionDto> ToDtoAsync(Promotion promo, CancellationToken ct)
    {
        var active = await PromotionPricing.GetActiveAsync(_db, _time.GetUtcNow().UtcDateTime, ct);
        return ToDto(promo, active?.Id);
    }

    private static PromotionDto ToDto(Promotion p, int? activeId) => new()
    {
        Id = p.Id,
        Name = p.Name,
        Title = p.Title,
        Text = p.Text,
        DiscountPercent = p.DiscountPercent,
        // MySQL returns DateTimeKind.Unspecified; mark as UTC so JSON carries a "Z".
        StartsAtUtc = DateTime.SpecifyKind(p.StartsAtUtc, DateTimeKind.Utc),
        EndsAtUtc = DateTime.SpecifyKind(p.EndsAtUtc, DateTimeKind.Utc),
        IsEnabled = p.IsEnabled,
        IsActiveNow = p.Id == activeId,
    };
}
