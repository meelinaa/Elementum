using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Elementum.Infrastructure.Outbound.Data.Migrations
{
    /// <summary>
    /// A metal with candles can no longer be deleted, because this also deleted its candles. Removes the exchange rate:
    /// nothing uses it, and it depended on the order in which the quotes were saved. It is also roughly the price of a
    /// metal in US dollars divided by its price in euros.
    /// </summary>
    public partial class ProtectCandles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumnIfExists("daily_price_summaries", "exchange_rate_eur_usd");
            migrationBuilder.RestrictDeletingMetals("daily_price_summaries");
            migrationBuilder.RestrictDeletingMetals("price_history");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_daily_price_summaries_metals_metal_id",
                table: "daily_price_summaries");

            migrationBuilder.DropForeignKey(
                name: "FK_price_history_metals_metal_id",
                table: "price_history");

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate_eur_usd",
                table: "daily_price_summaries",
                type: "decimal(18,8)",
                precision: 18,
                scale: 8,
                nullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_daily_price_summaries_metals_metal_id",
                table: "daily_price_summaries",
                column: "metal_id",
                principalTable: "metals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_price_history_metals_metal_id",
                table: "price_history",
                column: "metal_id",
                principalTable: "metals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
