using BannerShop.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BannerShop.Infrastructure.Data.Configurations;

// BANNERSH-318: sitewide promotions
public class PromotionConfiguration : IEntityTypeConfiguration<Promotion>
{
    public void Configure(EntityTypeBuilder<Promotion> e)
    {
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(200).IsRequired();
        e.Property(x => x.Title).HasMaxLength(200).IsRequired();
        e.Property(x => x.Text).HasMaxLength(1000).IsRequired();
        e.Property(x => x.DiscountPercent).HasColumnType("decimal(5,2)");
        e.HasIndex(x => new { x.IsEnabled, x.StartsAtUtc, x.EndsAtUtc });
    }
}
