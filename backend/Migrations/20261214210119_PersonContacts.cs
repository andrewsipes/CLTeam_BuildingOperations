using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class PersonContacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "People",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "People",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE [People]
                SET [Email] = N'person-' + LOWER(REPLACE(CONVERT(nvarchar(36), [Id]), N'-', N'')) + N'@example.invalid',
                    [Phone] = N'+1 202-555-0100';
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Email", table: "People", type: "nvarchar(254)", maxLength: 254,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(254)",
                oldMaxLength: 254, oldNullable: true);
            migrationBuilder.AlterColumn<string>(
                name: "Phone", table: "People", type: "nvarchar(50)", maxLength: 50,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(50)",
                oldMaxLength: 50, oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Person_Contact",
                table: "People",
                sql: "LEN(LTRIM(RTRIM([Email]))) > 0 AND LEN(LTRIM(RTRIM([Phone]))) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Person_Contact",
                table: "People");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "People");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "People");
        }
    }
}
