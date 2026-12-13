using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class PropertyInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Rooms",
                table: "Units",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "Units",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Contact",
                table: "Buildings",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "Buildings",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Not recorded");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Unit_Rooms",
                table: "Units",
                sql: "[Rooms] IS NULL OR [Rooms] BETWEEN 0 AND 1000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Unit_Type",
                table: "Units",
                sql: "[Type] IS NULL OR [Type] BETWEEN 0 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings",
                sql: "LEN(LTRIM(RTRIM([Status]))) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Unit_Rooms",
                table: "Units");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Unit_Type",
                table: "Units");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings");

            migrationBuilder.DropColumn(
                name: "Rooms",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "Contact",
                table: "Buildings");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Buildings");
        }
    }
}
