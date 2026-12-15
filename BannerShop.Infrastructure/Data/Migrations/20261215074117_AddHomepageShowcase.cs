using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BannerShop.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHomepageShowcase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HomepageExamples",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    AltText = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ImagePath = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsShown = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HomepageExamples", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "HomepageShowcases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    FeaturedTemplateId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HomepageShowcases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HomepageShowcases_BannerTemplates_FeaturedTemplateId",
                        column: x => x.FeaturedTemplateId,
                        principalTable: "BannerTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_HomepageShowcases_FeaturedTemplateId",
                table: "HomepageShowcases",
                column: "FeaturedTemplateId");

            // Initial content only: later migrations must not overwrite an admin's selection.
            migrationBuilder.InsertData(
                table: "HomepageShowcases",
                columns: new[] { "Id" },
                values: new object[] { 1 });
            migrationBuilder.InsertData(
                table: "HomepageExamples",
                columns: new[] { "AltText", "ImagePath", "SortOrder", "IsShown" },
                values: new object[,]
                {
                    { "Bursdagsbanner Emma", "/banners/banner-emma-princess.png", 0, true },
                    { "Sommerfestbanner", "/banners/banner-sommerfest.png", 1, true },
                    { "Konfirmasjonsbanner", "/banners/banner-konfirmasjon.png", 2, false },
                    { "Dåpsbanner", "/banners/banner-dap.png", 3, false },
                    { "Bryllupsbanner", "/banners/banner-bryllup.png", 4, false }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HomepageExamples");

            migrationBuilder.DropTable(
                name: "HomepageShowcases");
        }
    }
}
