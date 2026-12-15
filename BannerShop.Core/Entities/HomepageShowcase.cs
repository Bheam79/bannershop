namespace BannerShop.Core.Entities;

public sealed class HomepageShowcase
{
    public const int SingletonId = 1;

    public int Id { get; set; }
    public int? FeaturedTemplateId { get; set; }
    public BannerTemplate? FeaturedTemplate { get; set; }
}
