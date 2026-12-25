using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class SimulatedPaymentDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "Payments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PaymentDate",
                table: "Payments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reference",
                table: "Payments",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_Metadata",
                table: "Payments",
                sql: "([PaymentDate] IS NULL AND [Method] IS NULL AND [Reference] IS NULL) OR ([PaymentDate] IS NOT NULL AND [Method] IS NOT NULL AND LEN(LTRIM(RTRIM([Method]))) > 0 AND [Reference] IS NOT NULL AND LEN(LTRIM(RTRIM([Reference]))) > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Payments] WHERE [PaymentDate] IS NOT NULL OR [Method] IS NOT NULL OR [Reference] IS NOT NULL)
                    THROW 51000, 'Downgrade would discard recorded payment details.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_Metadata",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "PaymentDate",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "Reference",
                table: "Payments");
        }
    }
}
