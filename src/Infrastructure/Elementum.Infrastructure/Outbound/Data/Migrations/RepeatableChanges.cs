using Microsoft.EntityFrameworkCore.Migrations;

namespace Elementum.Infrastructure.Outbound.Data.Migrations;

/// <summary>
/// Changes of tables that can be repeated. MySQL saves each of them immediately, but EF Core only remembers a migration
/// at its end. If the process stops in between, the next start runs the whole migration again. So everything that has
/// already been done must be skipped. Otherwise, no further start would work.
/// </summary>
/// <remarks>
/// New migrations must use these methods in <c>Up</c>. Changing the type of a column can always be repeated, so
/// <c>AlterColumn</c> is also fine. A test interrupts all migrations after every single step.
/// </remarks>
internal static class RepeatableChanges
{
    public static void CreateIndexIfMissing(
        this MigrationBuilder migrationBuilder,
        string name,
        string table,
        string[] columns,
        bool unique = false) =>
        migrationBuilder.ChangeIf(
            "NOT EXISTS (SELECT 1 FROM information_schema.statistics "
            + $"WHERE table_schema = DATABASE() AND table_name = '{table}' AND index_name = '{name}')",
            $"CREATE {(unique ? "UNIQUE " : "")}INDEX `{name}` ON `{table}` ({string.Join(", ", columns.Select(c => $"`{c}`"))})");

    public static void DropColumnIfExists(this MigrationBuilder migrationBuilder, string table, string column) =>
        migrationBuilder.ChangeIf(ColumnExists(table, column), $"ALTER TABLE `{table}` DROP COLUMN `{column}`");

    public static void RenameColumnIfExists(
        this MigrationBuilder migrationBuilder,
        string table,
        string column,
        string newName) =>
        migrationBuilder.ChangeIf(
            ColumnExists(table, column), $"ALTER TABLE `{table}` RENAME COLUMN `{column}` TO `{newName}`");

    /// <summary>
    /// Replaces the foreign key to the metals. With CASCADE, deleting a metal would also delete its rows in the table.
    /// With RESTRICT, a metal with rows cannot be deleted.
    /// </summary>
    public static void RestrictDeletingMetals(this MigrationBuilder migrationBuilder, string table)
    {
        var name = $"FK_{table}_metals_metal_id";
        migrationBuilder.ChangeIf(
            ForeignKeyExists(name, " AND delete_rule = 'CASCADE'"), $"ALTER TABLE `{table}` DROP FOREIGN KEY `{name}`");
        migrationBuilder.ChangeIf(
            $"NOT {ForeignKeyExists(name)}",
            $"ALTER TABLE `{table}` ADD CONSTRAINT `{name}` FOREIGN KEY (`metal_id`) REFERENCES `metals` (`Id`) ON DELETE RESTRICT");
    }

    private static string ColumnExists(string table, string column) =>
        "EXISTS (SELECT 1 FROM information_schema.columns "
        + $"WHERE table_schema = DATABASE() AND table_name = '{table}' AND column_name = '{column}')";

    private static string ForeignKeyExists(string name, string condition = "") =>
        "EXISTS (SELECT 1 FROM information_schema.referential_constraints "
        + $"WHERE constraint_schema = DATABASE() AND constraint_name = '{name}'{condition})";

    /// <summary>
    /// MySQL has no "DROP COLUMN IF EXISTS" and no IF outside of procedures. So the statement is prepared as a text,
    /// or replaced by one that does nothing.
    /// </summary>
    private static void ChangeIf(this MigrationBuilder migrationBuilder, string condition, string statement) =>
        migrationBuilder.Sql($"""
            SET @statement = IF({condition}, '{statement}', 'DO 0');
            PREPARE change_statement FROM @statement;
            EXECUTE change_statement;
            DEALLOCATE PREPARE change_statement;
            """);
}
