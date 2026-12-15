namespace BannerShop.Core.Entities;

public sealed class HomepageExample
{
    public int Id { get; set; }
    public string AltText { get; set; } = string.Empty;

    // Shipped examples use a /banners URL. Admin uploads store a relative IFileStore path.
    public string ImagePath { get; set; } = string.Empty;

    public int SortOrder { get; set; }
    public bool IsShown { get; set; }
}
