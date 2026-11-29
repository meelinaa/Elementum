using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Elementum.Infrastructure.Outbound.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEntryDateIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_price_history_entry_date",
                table: "price_history",
                column: "entry_date");

            migrationBuilder.CreateIndex(
                name: "IX_daily_price_summaries_entry_date",
                table: "daily_price_summaries",
                column: "entry_date");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_price_history_entry_date",
                table: "price_history");

            migrationBuilder.DropIndex(
                name: "IX_daily_price_summaries_entry_date",
                table: "daily_price_summaries");
        }
    }
}
