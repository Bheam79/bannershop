using BannerShop.Core.Entities;
using BannerShop.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BannerShop.Api.Services.Promotions;

/// <summary>
/// BANNERSH-318: shared rules for the sitewide promotion — which row is active
/// right now and how its discount is applied to a banner price.
/// </summary>
public static class PromotionPricing
{
    /// <summary>
    /// The active promotion at <paramref name="nowUtc"/>: enabled, started, not yet
    /// ended. When several overlap the largest discount wins.
    /// </summary>
    public static Task<Promotion?> GetActiveAsync(BannerShopDbContext db, DateTime nowUtc, CancellationToken ct = default) =>
        db.Promotions
            .AsNoTracking()
            .Where(p => p.IsEnabled && p.StartsAtUtc <= nowUtc && nowUtc < p.EndsAtUtc && p.DiscountPercent > 0)
            .OrderByDescending(p => p.DiscountPercent)
            .ThenBy(p => p.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>Applies <paramref name="discountPercent"/> to a list price, rounded to whole øre.</summary>
    public static decimal Apply(decimal listPrice, decimal discountPercent)
    {
        if (discountPercent <= 0) return listPrice;
        var pct = Math.Min(discountPercent, 100m);
        return decimal.Round(listPrice * (100m - pct) / 100m, 2, MidpointRounding.AwayFromZero);
    }
}
