using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class NotificationQueueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_DeliveredAt",
                table: "Outbox");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserAccountId",
                table: "Notifications");

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_CreatedAt_Id",
                table: "Outbox",
                columns: new[] { "CreatedAt", "Id" },
                filter: "[DeliveredAt] IS NULL")
                .Annotation("SqlServer:Include", new[] { "Key", "Kind", "ResourceId", "RecipientId", "DeliveredAt", "Version" });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserAccountId_At_Id",
                table: "Notifications",
                columns: new[] { "UserAccountId", "At", "Id" },
                descending: new[] { false, true, false })
                .Annotation("SqlServer:Include", new[] { "Kind", "ResourceId", "Read", "Version" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_CreatedAt_Id",
                table: "Outbox");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserAccountId_At_Id",
                table: "Notifications");

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_DeliveredAt",
                table: "Outbox",
                column: "DeliveredAt");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserAccountId",
                table: "Notifications",
                column: "UserAccountId");
        }
    }
}
