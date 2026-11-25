using BannerShop.Api.Models.Promotions;
using BannerShop.Api.Services.Promotions;
using BannerShop.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BannerShop.Api.Controllers;

/// <summary>BANNERSH-318: public read of the currently active sitewide promotion.</summary>
[ApiController]
[Route("api/promotions")]
[AllowAnonymous]
public class PromotionsController : ControllerBase
{
    private readonly BannerShopDbContext _db;
    private readonly TimeProvider _time;

    public PromotionsController(BannerShopDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    // ── GET /api/promotions/active ───────────────────────────────────────────
    /// <summary>Returns the active promotion, or 204 No Content when none is running.</summary>
    [HttpGet("active")]
    public async Task<IActionResult> GetActive(CancellationToken ct)
    {
        var promo = await PromotionPricing.GetActiveAsync(_db, _time.GetUtcNow().UtcDateTime, ct);
        if (promo is null) return NoContent();

        return Ok(new ActivePromotionDto
        {
            Title = promo.Title,
            Text = promo.Text,
            DiscountPercent = promo.DiscountPercent,
            EndsAtUtc = DateTime.SpecifyKind(promo.EndsAtUtc, DateTimeKind.Utc)
        });
    }
}
