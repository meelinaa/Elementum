using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Elementum.Infrastructure.Outbound.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS `distributed_locks` (
                    `resource` varchar(128) CHARACTER SET utf8mb4 NOT NULL,
                    `acquired_by` varchar(128) CHARACTER SET utf8mb4 NOT NULL,
                    `acquired_at_utc` datetime(6) NOT NULL,
                    `expires_at_utc` datetime(6) NOT NULL,
                    CONSTRAINT `PK_distributed_locks` PRIMARY KEY (`resource`)
                ) CHARACTER SET=utf8mb4;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS `metals` (
                    `Id` int NOT NULL AUTO_INCREMENT,
                    `Symbol` longtext CHARACTER SET utf8mb4 NOT NULL,
                    `Name` longtext CHARACTER SET utf8mb4 NOT NULL,
                    `created_at` datetime(6) NULL,
                    CONSTRAINT `PK_metals` PRIMARY KEY (`Id`)
                ) CHARACTER SET=utf8mb4;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS `daily_price_summaries` (
                    `Id` int NOT NULL AUTO_INCREMENT,
                    `metal_id` int NOT NULL,
                    `currency` varchar(3) CHARACTER SET utf8mb4 NOT NULL,
                    `entry_date` date NOT NULL,
                    `open_price` decimal(18,4) NOT NULL,
                    `high_price` decimal(18,4) NOT NULL,
                    `low_price` decimal(18,4) NOT NULL,
                    `close_price` decimal(18,4) NOT NULL,
                    `exchange_rate_usd_eur` decimal(18,8) NULL,
                    `created_at_utc` datetime(6) NOT NULL,
                    `updated_at_utc` datetime(6) NOT NULL,
                    CONSTRAINT `PK_daily_price_summaries` PRIMARY KEY (`Id`),
                    CONSTRAINT `FK_daily_price_summaries_metals_metal_id` FOREIGN KEY (`metal_id`)
                        REFERENCES `metals` (`Id`) ON DELETE CASCADE
                ) CHARACTER SET=utf8mb4;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS `price_history` (
                    `Id` int NOT NULL AUTO_INCREMENT,
                    `metal_id` int NOT NULL,
                    `currency` varchar(3) CHARACTER SET utf8mb4 NOT NULL,
                    `Symbol` longtext CHARACTER SET utf8mb4 NOT NULL,
                    `reference_timestamp` bigint NOT NULL,
                    `entry_date` date NOT NULL,
                    `price` decimal(18,4) NOT NULL,
                    `prev_close_price` decimal(18,4) NULL,
                    `open_price` decimal(18,4) NULL,
                    `low_price` decimal(18,4) NULL,
                    `high_price` decimal(18,4) NULL,
                    `ch` decimal(18,4) NULL,
                    `chp` decimal(18,4) NULL,
                    CONSTRAINT `PK_price_history` PRIMARY KEY (`Id`),
                    CONSTRAINT `FK_price_history_metals_metal_id` FOREIGN KEY (`metal_id`)
                        REFERENCES `metals` (`Id`) ON DELETE CASCADE
                ) CHARACTER SET=utf8mb4;
                """);

            migrationBuilder.CreateIndexIfMissing(
                name: "IX_daily_price_summaries_metal_id_currency_entry_date",
                table: "daily_price_summaries",
                columns: ["metal_id", "currency", "entry_date"],
                unique: true);

            migrationBuilder.CreateIndexIfMissing(
                name: "IX_price_history_metal_id_currency_entry_date",
                table: "price_history",
                columns: ["metal_id", "currency", "entry_date"]);

            migrationBuilder.CreateIndexIfMissing(
                name: "IX_price_history_metal_id_currency_reference_timestamp",
                table: "price_history",
                columns: ["metal_id", "currency", "reference_timestamp"],
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "daily_price_summaries");

            migrationBuilder.DropTable(
                name: "distributed_locks");

            migrationBuilder.DropTable(
                name: "price_history");

            migrationBuilder.DropTable(
                name: "metals");
        }
    }
}
