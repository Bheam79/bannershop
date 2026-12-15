using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BannerShop.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateStandardProductionLeadTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Replace the old default without overwriting a lead time set by an admin.
            migrationBuilder.Sql("""
                UPDATE `PricingParameters`
                SET `Value` = 4,
                    `Name` = 'Standard produksjonstid (dager)',
                    `Description` = 'Produksjonstid for standardordre før frakt (dager)'
                WHERE `Key` = 'standard_lead_time_days' AND `Value` = 14;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE `PricingParameters`
                SET `Value` = 14,
                    `Name` = 'Standard leveringstid (dager)',
                    `Description` = 'Produksjons- og leveringstid for standard ordre (dager fra bestilling)'
                WHERE `Key` = 'standard_lead_time_days' AND `Value` = 4
                  AND `Name` = 'Standard produksjonstid (dager)';
                """);
        }
    }
}
