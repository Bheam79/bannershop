using BannerShop.Core.Entities;
using BannerShop.Core.Enums;

namespace BannerShop.Api.Services;

public interface IPricingService
{
    /// <summary>
    /// Compute the base banner price (excluding eyelet addon) for the given pricing rule
    /// applied to a specific (width, height) banner.
    ///
    /// BANNERSH-255: the rule now is a range-based row defining
    /// <see cref="BannerSize.PricingHeightCm"/> and
    /// <see cref="BannerSize.PricingMultiplier"/>; the actual dimensions come from
    /// the caller (no more <c>IsCustomWidth/IsCustomHeight</c> branches).
    /// </summary>
    /// <remarks>Uses the larger of the material discount and the active sitewide promotion.</remarks>
    Task<decimal> CalculatePriceAsync(BannerSize rule, int widthCm, int heightCm);

    /// <summary>
    /// Computes the undiscounted list price for the admin size catalogue.
    /// </summary>
    Task<decimal> CalculateListPriceAsync(BannerSize rule, int widthCm, int heightCm);

    /// <summary>
    /// Finds the cheapest matching pricing rule for the given banner dimensions
    /// (optionally restricted to a material or a particular rule). Returns <c>null</c> when no rule covers the
    /// requested dimensions.
    /// </summary>
    Task<PriceMatch?> FindCheapestAsync(int widthCm, int heightCm, int? materialId = null,
        CancellationToken ct = default, int? sizeId = null);

    /// <summary>
    /// Calculate the total eyelet (malje) addon fee for a single banner of the given dimensions.
    /// Returns 0 when <paramref name="option"/> is <see cref="EyeletOption.None"/>.
    /// </summary>
    Task<(decimal FeeNok, int Count)> CalculateEyeletCostAsync(int widthCm, int heightCm, EyeletOption option);

    /// <summary>Price per individual eyelet (malje) in NOK, read from pricing parameters.</summary>
    Task<decimal> GetEyeletPriceNokAsync();

    /// <summary>
    /// Batch variant of <see cref="CalculatePriceAsync"/> + <see cref="CalculateEyeletCostAsync"/>
    /// for pricing several order lines at once: fetches <c>PricingParameters</c> a single time
    /// instead of once per line (was N+1 for an N-item order/cart).
    /// </summary>
    Task<IReadOnlyList<ItemPriceResult>> CalculateItemPricingAsync(IReadOnlyList<ItemPricingInput> items, CancellationToken ct = default);
}

/// <summary>
/// Result of <see cref="IPricingService.FindCheapestAsync"/> — the winning rule + its computed price.
/// When a discount applies, <see cref="ListPriceNok"/> holds the undiscounted price.
/// </summary>
public sealed record PriceMatch(BannerSize Rule, decimal PriceNok, decimal? ListPriceNok = null, decimal DiscountPercent = 0m);

/// <summary>One line's inputs for <see cref="IPricingService.CalculateItemPricingAsync"/>.</summary>
public sealed record ItemPricingInput(BannerSize Rule, int WidthCm, int HeightCm, EyeletOption EyeletOption);

/// <summary>One line's computed price for <see cref="IPricingService.CalculateItemPricingAsync"/>.</summary>
public sealed record ItemPriceResult(decimal UnitPriceNok, decimal EyeletFeeNok, int EyeletCount);
