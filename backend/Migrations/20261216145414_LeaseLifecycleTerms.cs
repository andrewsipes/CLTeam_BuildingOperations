using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class LeaseLifecycleTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "Leases",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Deposit",
                table: "Leases",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Leases",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "OriginalUntil",
                table: "Leases",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousLeaseId",
                table: "Leases",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TerminationReason",
                table: "Leases",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "LeaseDrafts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "LeaseDrafts",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Deposit",
                table: "LeaseDrafts",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "LeaseDrafts",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousLeaseId",
                table: "LeaseDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Leases_PreviousLeaseId",
                table: "Leases",
                column: "PreviousLeaseId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lease_Termination",
                table: "Leases",
                sql: "([OriginalUntil] IS NULL AND [TerminationReason] IS NULL) OR ([OriginalUntil] IS NOT NULL AND [OriginalUntil] > [Until] AND [Cancelled] = 0 AND [TerminationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([TerminationReason]))) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Lease_Terms",
                table: "Leases",
                sql: "([Currency] IS NULL OR (DATALENGTH([Currency]) = 6 AND [Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]')) AND ([Deposit] IS NULL OR ([Currency] IS NOT NULL AND [Deposit] >= 0 AND [Deposit] <= 100000000))");

            migrationBuilder.CreateIndex(
                name: "IX_LeaseDrafts_PreviousLeaseId",
                table: "LeaseDrafts",
                column: "PreviousLeaseId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LeaseDraft_Terms",
                table: "LeaseDrafts",
                sql: "([Currency] IS NULL OR (DATALENGTH([Currency]) = 6 AND [Currency] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z][A-Z]')) AND ([Deposit] IS NULL OR ([Currency] IS NOT NULL AND [Deposit] >= 0 AND [Deposit] <= 100000000))");

            migrationBuilder.AddForeignKey(
                name: "FK_LeaseDrafts_Leases_PreviousLeaseId",
                table: "LeaseDrafts",
                column: "PreviousLeaseId",
                principalTable: "Leases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Leases_Leases_PreviousLeaseId",
                table: "Leases",
                column: "PreviousLeaseId",
                principalTable: "Leases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LeaseDrafts_Leases_PreviousLeaseId",
                table: "LeaseDrafts");

            migrationBuilder.DropForeignKey(
                name: "FK_Leases_Leases_PreviousLeaseId",
                table: "Leases");

            migrationBuilder.DropIndex(
                name: "IX_Leases_PreviousLeaseId",
                table: "Leases");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lease_Termination",
                table: "Leases");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Lease_Terms",
                table: "Leases");

            migrationBuilder.DropIndex(
                name: "IX_LeaseDrafts_PreviousLeaseId",
                table: "LeaseDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LeaseDraft_Terms",
                table: "LeaseDrafts");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "Deposit",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "OriginalUntil",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "PreviousLeaseId",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "TerminationReason",
                table: "Leases");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "LeaseDrafts");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "LeaseDrafts");

            migrationBuilder.DropColumn(
                name: "Deposit",
                table: "LeaseDrafts");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "LeaseDrafts");

            migrationBuilder.DropColumn(
                name: "PreviousLeaseId",
                table: "LeaseDrafts");
        }
    }
}
