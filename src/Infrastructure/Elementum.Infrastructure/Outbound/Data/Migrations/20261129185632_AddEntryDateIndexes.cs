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
            migrationBuilder.CreateIndexIfMissing(
                name: "IX_price_history_entry_date",
                table: "price_history",
                columns: ["entry_date"]);

            migrationBuilder.CreateIndexIfMissing(
                name: "IX_daily_price_summaries_entry_date",
                table: "daily_price_summaries",
                columns: ["entry_date"]);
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
