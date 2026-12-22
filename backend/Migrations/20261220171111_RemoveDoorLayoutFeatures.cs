using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDoorLayoutFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [LayoutFeatures] WHERE [Kind] = 2");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LayoutFeature_Kind",
                table: "LayoutFeatures");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LayoutFeature_Kind",
                table: "LayoutFeatures",
                sql: "[Kind] IN (0, 1, 3, 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LayoutFeature_Kind",
                table: "LayoutFeatures");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LayoutFeature_Kind",
                table: "LayoutFeatures",
                sql: "[Kind] BETWEEN 0 AND 4");
        }
    }
}
