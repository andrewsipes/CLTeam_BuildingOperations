using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class RolePermissionMatrix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CategoryId",
                table: "WorkOrders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BuildingId",
                table: "Households",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ConfigurationEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfigurationEntries", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ConfigurationEntries",
                columns: new[] { "Id", "Enabled", "Kind", "Name" },
                values: new object[,]
                {
                    { new Guid("40000000-0000-0000-0000-000000000001"), true, 1, "water" },
                    { new Guid("40000000-0000-0000-0000-000000000002"), true, 1, "electricity" },
                    { new Guid("40000000-0000-0000-0000-000000000003"), true, 1, "gas" },
                    { new Guid("40000000-0000-0000-0000-000000000004"), true, 0, "general" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrders_CategoryId",
                table: "WorkOrders",
                column: "CategoryId");

            migrationBuilder.Sql("""
                INSERT INTO [ConfigurationEntries] ([Id], [Kind], [Name], [Enabled])
                SELECT NEWID(), 1, utilities.[Name], 1
                FROM (
                    SELECT LOWER(LTRIM(RTRIM([Utility]))) AS [Name] FROM [Meters]
                    UNION
                    SELECT LOWER(LTRIM(RTRIM([Utility]))) AS [Name] FROM [Tariffs]
                ) AS utilities
                WHERE utilities.[Name] <> '' AND NOT EXISTS (
                    SELECT 1 FROM [ConfigurationEntries] c WHERE c.[Kind] = 1 AND c.[Name] = utilities.[Name]
                );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Households_BuildingId",
                table: "Households",
                column: "BuildingId");

            migrationBuilder.CreateIndex(
                name: "IX_ConfigurationEntries_Kind_Name",
                table: "ConfigurationEntries",
                columns: new[] { "Kind", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Households_Buildings_BuildingId",
                table: "Households",
                column: "BuildingId",
                principalTable: "Buildings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkOrders_ConfigurationEntries_CategoryId",
                table: "WorkOrders",
                column: "CategoryId",
                principalTable: "ConfigurationEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Households_Buildings_BuildingId",
                table: "Households");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkOrders_ConfigurationEntries_CategoryId",
                table: "WorkOrders");

            migrationBuilder.DropTable(
                name: "ConfigurationEntries");

            migrationBuilder.DropIndex(
                name: "IX_WorkOrders_CategoryId",
                table: "WorkOrders");

            migrationBuilder.DropIndex(
                name: "IX_Households_BuildingId",
                table: "Households");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "WorkOrders");

            migrationBuilder.DropColumn(
                name: "BuildingId",
                table: "Households");
        }
    }
}
