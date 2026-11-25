namespace BannerShop.Core.Entities;

/// <summary>
/// BANNERSH-318: admin-managed sitewide promotion. While enabled and inside
/// <c>[StartsAtUtc, EndsAtUtc)</c> every banner price (not eyelets, fees or
/// shipping) is reduced by <see cref="DiscountPercent"/>, and the customer-facing
/// <see cref="Title"/>/<see cref="Text"/> are shown on the front page.
/// </summary>
public class Promotion
{
    public int Id { get; set; }

    /// <summary>Internal name, only shown in the admin panel.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Customer-facing headline.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Customer-facing body text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Discount on banner prices, 0–100.</summary>
    public decimal DiscountPercent { get; set; }

    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsEnabled { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
