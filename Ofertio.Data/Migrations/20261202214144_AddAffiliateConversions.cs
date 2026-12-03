using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ofertio.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAffiliateConversions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AffiliateConversions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    MarketplaceType = table.Column<int>(type: "int", nullable: false),
                    MarketplaceAccountId = table.Column<int>(type: "int", nullable: false),
                    LinkGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AffiliateLinkId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ConversionId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OrderId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OrderStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OrderAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Commission = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UtmContent = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PurchaseTimeUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AffiliateConversions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AffiliateConversions_LinkGroupId",
                table: "AffiliateConversions",
                column: "LinkGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_AffiliateConversions_MarketplaceType_MarketplaceAccountId_ConversionId_OrderId",
                table: "AffiliateConversions",
                columns: new[] { "MarketplaceType", "MarketplaceAccountId", "ConversionId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AffiliateConversions_UserId_PurchaseTimeUtc",
                table: "AffiliateConversions",
                columns: new[] { "UserId", "PurchaseTimeUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AffiliateConversions");
        }
    }
}
