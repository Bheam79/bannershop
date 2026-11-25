using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BannerShop.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPromotions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Promotions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Text = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    DiscountPercent = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Promotions", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Promotions_IsEnabled_StartsAtUtc_EndsAtUtc",
                table: "Promotions",
                columns: new[] { "IsEnabled", "StartsAtUtc", "EndsAtUtc" });

            // BANNERSH-318: Black Friday 2026 — 20 % on all banners until Friday
            // 27 Nov 23:59 Oslo time (CET = UTC+1, so the exclusive end is 23:00 UTC).
            // Inserted as plain data (not HasData) so admins can edit/delete it freely.
            migrationBuilder.InsertData(
                table: "Promotions",
                columns: new[] { "Name", "Title", "Text", "DiscountPercent", "StartsAtUtc", "EndsAtUtc", "IsEnabled", "CreatedAtUtc", "UpdatedAtUtc" },
                values: new object[]
                {
                    "Black Friday 2026",
                    "Black Friday: 20 % på alle bannere",
                    "Gjelder alle bannere til og med fredag 27. november kl. 23:59. Rabatten trekkes automatisk fra prisen.",
                    20m,
                    new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc),
                    new DateTime(2026, 11, 27, 23, 0, 0, DateTimeKind.Utc),
                    true,
                    new DateTime(2026, 11, 25, 21, 0, 0, DateTimeKind.Utc),
                    new DateTime(2026, 11, 25, 21, 0, 0, DateTimeKind.Utc),
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Promotions");
        }
    }
}
