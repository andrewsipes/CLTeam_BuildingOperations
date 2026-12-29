using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class MeterDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "InstalledOn",
                table: "Meters",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitOfMeasure",
                table: "Meters",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql("""
                INSERT INTO [ConfigurationEntries] ([Id], [Enabled], [Kind], [Name])
                SELECT seeds.[Id], 1, 1, seeds.[Name]
                FROM (VALUES
                    (CONVERT(uniqueidentifier, '40000000-0000-0000-0000-000000000005'), N'cold-water'),
                    (CONVERT(uniqueidentifier, '40000000-0000-0000-0000-000000000006'), N'hot-water'),
                    (CONVERT(uniqueidentifier, '40000000-0000-0000-0000-000000000007'), N'heating')
                ) seeds ([Id], [Name])
                WHERE NOT EXISTS (SELECT 1 FROM [ConfigurationEntries] currentEntry
                    WHERE currentEntry.[Kind] = 1 AND currentEntry.[Name] = seeds.[Name]);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Meter_Details",
                table: "Meters",
                sql: "([UnitOfMeasure] IS NULL AND [InstalledOn] IS NULL) OR ([UnitOfMeasure] IS NOT NULL AND LEN(LTRIM(RTRIM([UnitOfMeasure]))) > 0 AND [InstalledOn] IS NOT NULL AND ([RetiredOn] IS NULL OR [RetiredOn] >= [InstalledOn]))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Meters] WHERE [InstalledOn] IS NOT NULL OR [UnitOfMeasure] IS NOT NULL)
                    THROW 51000, 'Meter installation and measurement details would be lost. Archive them before an approved downgrade.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Meter_Details",
                table: "Meters");

            migrationBuilder.DeleteData(
                table: "ConfigurationEntries",
                keyColumn: "Id",
                keyValue: new Guid("40000000-0000-0000-0000-000000000005"));

            migrationBuilder.DeleteData(
                table: "ConfigurationEntries",
                keyColumn: "Id",
                keyValue: new Guid("40000000-0000-0000-0000-000000000006"));

            migrationBuilder.DeleteData(
                table: "ConfigurationEntries",
                keyColumn: "Id",
                keyValue: new Guid("40000000-0000-0000-0000-000000000007"));

            migrationBuilder.DropColumn(
                name: "InstalledOn",
                table: "Meters");

            migrationBuilder.DropColumn(
                name: "UnitOfMeasure",
                table: "Meters");
        }
    }
}
