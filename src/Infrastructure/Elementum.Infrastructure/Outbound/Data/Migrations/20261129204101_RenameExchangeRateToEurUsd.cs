using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Elementum.Infrastructure.Outbound.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameExchangeRateToEurUsd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumnIfExists(
                table: "daily_price_summaries",
                column: "exchange_rate_usd_eur",
                newName: "exchange_rate_eur_usd");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "exchange_rate_eur_usd",
                table: "daily_price_summaries",
                newName: "exchange_rate_usd_eur");
        }
    }
}
