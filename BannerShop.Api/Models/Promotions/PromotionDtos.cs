using System.ComponentModel.DataAnnotations;

namespace BannerShop.Api.Models.Promotions;

/// <summary>BANNERSH-318: admin view of a sitewide promotion.</summary>
public class PromotionDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public decimal DiscountPercent { get; set; }
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsEnabled { get; set; }
    /// <summary>True when the promotion is the one currently applied to prices.</summary>
    public bool IsActiveNow { get; set; }
}

/// <summary>BANNERSH-318: create/update body for <c>/api/admin/promotions</c>.</summary>
public class SavePromotionRequest
{
    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string Text { get; set; } = string.Empty;

    [Range(0.01, 100)]
    public decimal DiscountPercent { get; set; }

    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsEnabled { get; set; }
}

/// <summary>BANNERSH-318: public (customer-facing) view of the active promotion.</summary>
public class ActivePromotionDto
{
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public decimal DiscountPercent { get; set; }
    public DateTime EndsAtUtc { get; set; }
}
