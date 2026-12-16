using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    public partial class UnitAvailability : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnavailableReason",
                table: "Units",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Unit_UnavailableReason",
                table: "Units",
                sql: "[UnavailableReason] IS NULL OR LEN(LTRIM(RTRIM([UnavailableReason]))) > 0");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "CK_Unit_UnavailableReason", table: "Units");
            migrationBuilder.DropColumn(name: "UnavailableReason", table: "Units");
        }
    }
}
