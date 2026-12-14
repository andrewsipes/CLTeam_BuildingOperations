using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class BuildingStatusOptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [Buildings] SET [Status] = N'Inactive'
                WHERE [Id] = '53000000-0000-0000-0000-000000000002'
                  AND [Name] = N'Cedar Residence' AND [Status] = N'Under refurbishment'
                  AND EXISTS (
                      SELECT 1 FROM [Audit]
                      WHERE [Action] = N'demo.seeded'
                        AND [ResourceId] = '53000000-0000-0000-0000-000000000001'
                        AND JSON_VALUE(CASE WHEN ISJSON([ChangesJson]) = 1
                            THEN [ChangesJson] ELSE N'{}' END, '$.version') = N'2');
                IF EXISTS (
                    SELECT 1 FROM [Buildings]
                    WHERE NOT (
                        ([Status] COLLATE Latin1_General_100_BIN2 = N'Active' AND DATALENGTH([Status]) = 12) OR
                        ([Status] COLLATE Latin1_General_100_BIN2 = N'Inactive' AND DATALENGTH([Status]) = 16)))
                    THROW 51000, 'Classify existing building statuses as Active or Inactive before applying BuildingStatusOptions. No business status is inferred.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "Buildings",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Active",
                oldClrType: typeof(string),
                oldType: "nvarchar(40)",
                oldMaxLength: 40);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings",
                sql: "([Status] COLLATE Latin1_General_100_BIN2 = N'Active' AND DATALENGTH([Status]) = 12) OR ([Status] COLLATE Latin1_General_100_BIN2 = N'Inactive' AND DATALENGTH([Status]) = 16)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "Buildings",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Not recorded",
                oldClrType: typeof(string),
                oldType: "nvarchar(40)",
                oldMaxLength: 40,
                oldDefaultValue: "Active");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Building_Status",
                table: "Buildings",
                sql: "LEN(LTRIM(RTRIM([Status]))) > 0");
        }
    }
}
