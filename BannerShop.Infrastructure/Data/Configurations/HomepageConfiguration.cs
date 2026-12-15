using BannerShop.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BannerShop.Infrastructure.Data.Configurations;

internal sealed class HomepageExampleConfiguration : IEntityTypeConfiguration<HomepageExample>
{
    public void Configure(EntityTypeBuilder<HomepageExample> builder)
    {
        builder.Property(e => e.AltText).HasMaxLength(160);
        builder.Property(e => e.ImagePath).HasMaxLength(255);
    }
}

internal sealed class HomepageShowcaseConfiguration : IEntityTypeConfiguration<HomepageShowcase>
{
    public void Configure(EntityTypeBuilder<HomepageShowcase> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasOne(s => s.FeaturedTemplate).WithMany()
            .HasForeignKey(s => s.FeaturedTemplateId).OnDelete(DeleteBehavior.SetNull);
    }
}
