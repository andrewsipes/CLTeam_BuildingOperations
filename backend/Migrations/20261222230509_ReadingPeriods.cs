using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class ReadingPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "PeriodFrom",
                table: "Readings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PeriodUntil",
                table: "Readings",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Readings_MeterId_PeriodFrom_PeriodUntil",
                table: "Readings",
                columns: new[] { "MeterId", "PeriodFrom", "PeriodUntil" },
                unique: true,
                filter: "[PeriodFrom] IS NOT NULL AND [PeriodUntil] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reading_Period",
                table: "Readings",
                sql: "([PeriodFrom] IS NULL AND [PeriodUntil] IS NULL) OR ([PeriodFrom] IS NOT NULL AND [PeriodUntil] IS NOT NULL AND [PeriodFrom] < [Date] AND [Date] <= [PeriodUntil] AND DATEDIFF(day, [PeriodFrom], [PeriodUntil]) BETWEEN 1 AND 366)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Readings] WHERE [PeriodFrom] IS NOT NULL OR [PeriodUntil] IS NOT NULL)
                    THROW 51000, 'Reading period data would be lost. Archive it under an approved downgrade plan first.', 1;
                """);
            migrationBuilder.DropIndex(
                name: "IX_Readings_MeterId_PeriodFrom_PeriodUntil",
                table: "Readings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reading_Period",
                table: "Readings");

            migrationBuilder.DropColumn(
                name: "PeriodFrom",
                table: "Readings");

            migrationBuilder.DropColumn(
                name: "PeriodUntil",
                table: "Readings");
        }
    }
}
