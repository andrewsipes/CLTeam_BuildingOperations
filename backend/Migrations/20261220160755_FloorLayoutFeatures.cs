using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class FloorLayoutFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LayoutFeatures",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BuildingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FloorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    X = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Y = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Width = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Height = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    QuarterTurns = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LayoutFeatures", x => x.Id);
                    table.CheckConstraint("CK_LayoutFeature_Geometry", "[X] BETWEEN 0 AND 1000000 AND [Y] BETWEEN 0 AND 1000000 AND [Width] > 0 AND [Width] <= 1000000 AND [Height] > 0 AND [Height] <= 1000000 AND [QuarterTurns] BETWEEN 0 AND 3");
                    table.CheckConstraint("CK_LayoutFeature_Kind", "[Kind] BETWEEN 0 AND 4");
                    table.CheckConstraint("CK_LayoutFeature_Label", "LEN(LTRIM(RTRIM([Label]))) > 0");
                    table.ForeignKey(
                        name: "FK_LayoutFeatures_Floors_FloorId_BuildingId",
                        columns: x => new { x.FloorId, x.BuildingId },
                        principalTable: "Floors",
                        principalColumns: new[] { "Id", "BuildingId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LayoutFeatures_FloorId_BuildingId",
                table: "LayoutFeatures",
                columns: new[] { "FloorId", "BuildingId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LayoutFeatures");
        }
    }
}
