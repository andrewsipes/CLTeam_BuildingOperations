using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class LeaseScheduledEnding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EndedAt",
                table: "Leases",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Leases_Until_Id",
                table: "Leases",
                columns: new[] { "Until", "Id" },
                filter: "[EndedAt] IS NULL AND [Cancelled] = 0 AND [OriginalUntil] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lease_Ended",
                table: "Leases",
                sql: "[EndedAt] IS NULL OR ([Cancelled] = 0 AND [OriginalUntil] IS NULL AND DATEPART(TZOFFSET, [EndedAt]) = 0 AND CONVERT(date, [EndedAt]) >= [Until])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Leases_Until_Id",
                table: "Leases");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lease_Ended",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "EndedAt",
                table: "Leases");
        }
    }
}
