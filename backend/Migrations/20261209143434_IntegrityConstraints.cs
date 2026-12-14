using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class IntegrityConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Announcements_Floors_FloorId",
                table: "Announcements");

            migrationBuilder.DropForeignKey(
                name: "FK_Meters_Units_UnitId",
                table: "Meters");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkOrders_Units_UnitId",
                table: "WorkOrders");

            migrationBuilder.DropIndex(
                name: "IX_WorkOrders_UnitId",
                table: "WorkOrders");

            migrationBuilder.DropIndex(
                name: "IX_Meters_UnitId",
                table: "Meters");

            migrationBuilder.DropIndex(
                name: "IX_Announcements_FloorId",
                table: "Announcements");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Units_Id_BuildingId",
                table: "Units",
                columns: new[] { "Id", "BuildingId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrders_UnitId_BuildingId",
                table: "WorkOrders",
                columns: new[] { "UnitId", "BuildingId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkOrder_Enums",
                table: "WorkOrders",
                sql: "[Status] BETWEEN 0 AND 7 AND [Priority] BETWEEN 0 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sla_Priority",
                table: "SlaPolicies",
                sql: "[Priority] BETWEEN 0 AND 3");

            migrationBuilder.CreateIndex(
                name: "IX_Meters_UnitId_BuildingId",
                table: "Meters",
                columns: new[] { "UnitId", "BuildingId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_History_Status",
                table: "History",
                sql: "[Status] BETWEEN 0 AND 7");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Configuration_Kind",
                table: "ConfigurationEntries",
                sql: "[Kind] BETWEEN 0 AND 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Billing_Allocation",
                table: "BillingRuns",
                sql: "[Allocation] BETWEEN 0 AND 1");

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_FloorId_BuildingId",
                table: "Announcements",
                columns: new[] { "FloorId", "BuildingId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Announcement_Role",
                table: "Announcements",
                sql: "[TargetRole] IS NULL OR [TargetRole] BETWEEN 0 AND 3");

            migrationBuilder.AddForeignKey(
                name: "FK_Announcements_Floors_FloorId_BuildingId",
                table: "Announcements",
                columns: new[] { "FloorId", "BuildingId" },
                principalTable: "Floors",
                principalColumns: new[] { "Id", "BuildingId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Meters_Units_UnitId_BuildingId",
                table: "Meters",
                columns: new[] { "UnitId", "BuildingId" },
                principalTable: "Units",
                principalColumns: new[] { "Id", "BuildingId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkOrders_Units_UnitId_BuildingId",
                table: "WorkOrders",
                columns: new[] { "UnitId", "BuildingId" },
                principalTable: "Units",
                principalColumns: new[] { "Id", "BuildingId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Announcements_Floors_FloorId_BuildingId",
                table: "Announcements");

            migrationBuilder.DropForeignKey(
                name: "FK_Meters_Units_UnitId_BuildingId",
                table: "Meters");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkOrders_Units_UnitId_BuildingId",
                table: "WorkOrders");

            migrationBuilder.DropIndex(
                name: "IX_WorkOrders_UnitId_BuildingId",
                table: "WorkOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkOrder_Enums",
                table: "WorkOrders");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Units_Id_BuildingId",
                table: "Units");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sla_Priority",
                table: "SlaPolicies");

            migrationBuilder.DropIndex(
                name: "IX_Meters_UnitId_BuildingId",
                table: "Meters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_History_Status",
                table: "History");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Configuration_Kind",
                table: "ConfigurationEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Billing_Allocation",
                table: "BillingRuns");

            migrationBuilder.DropIndex(
                name: "IX_Announcements_FloorId_BuildingId",
                table: "Announcements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Announcement_Role",
                table: "Announcements");

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrders_UnitId",
                table: "WorkOrders",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Meters_UnitId",
                table: "Meters",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Announcements_FloorId",
                table: "Announcements",
                column: "FloorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Announcements_Floors_FloorId",
                table: "Announcements",
                column: "FloorId",
                principalTable: "Floors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Meters_Units_UnitId",
                table: "Meters",
                column: "UnitId",
                principalTable: "Units",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkOrders_Units_UnitId",
                table: "WorkOrders",
                column: "UnitId",
                principalTable: "Units",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
