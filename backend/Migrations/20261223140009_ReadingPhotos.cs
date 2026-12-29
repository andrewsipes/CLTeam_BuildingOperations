using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class ReadingPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "Photo",
                table: "Readings",
                type: "varbinary(max)",
                maxLength: 2097152,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoContentType",
                table: "Readings",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reading_Photo",
                table: "Readings",
                sql: "([Photo] IS NULL AND [PhotoContentType] IS NULL) OR ([Photo] IS NOT NULL AND DATALENGTH([Photo]) BETWEEN 1 AND 2097152 AND [PhotoContentType] IS NOT NULL AND [PhotoContentType] IN ('image/png', 'image/jpeg'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Readings] WHERE [Photo] IS NOT NULL OR [PhotoContentType] IS NOT NULL)
                    THROW 51000, 'Reading photos would be lost. Archive them under an approved downgrade plan first.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Reading_Photo",
                table: "Readings");

            migrationBuilder.DropColumn(
                name: "Photo",
                table: "Readings");

            migrationBuilder.DropColumn(
                name: "PhotoContentType",
                table: "Readings");
        }
    }
}
