using System.ComponentModel.DataAnnotations;

namespace BannerShop.Api.Models.Homepage;

public sealed record HomepageHeroImage(string ImageUrl, string AltText);
public sealed record HomepageFeaturedCategory(string Category, string NameNb);
public sealed record HomepageDto(IReadOnlyList<HomepageHeroImage> HeroExamples, HomepageFeaturedCategory? FeaturedCategory);

public sealed record AdminHomepageExample(int Id, string ImageUrl, string AltText, bool IsShown);
public sealed record AdminHomepageDto(IReadOnlyList<AdminHomepageExample> Examples, int? FeaturedTemplateId);

public sealed class SaveHomepageRequest
{
    [Required]
    public int[] OrderedExampleIds { get; set; } = [];

    [Required, MinLength(2), MaxLength(2)]
    public int[] ShownExampleIds { get; set; } = [];

    public int? FeaturedTemplateId { get; set; }
}
