using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    public partial class UnitArchivalAndFixedLayoutSizes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt", table: "Units", type: "datetimeoffset", nullable: true);

            migrationBuilder.Sql("""
                DECLARE @geometry TABLE (
                    [Id] uniqueidentifier, [Feature] bit, [FloorId] uniqueidentifier,
                    [X] decimal(18,4), [Y] decimal(18,4),
                    [Width] decimal(18,4), [Height] decimal(18,4), [Changed] bit);
                INSERT INTO @geometry
                SELECT [Id], 0, [FloorId], [X], [Y],
                    CASE WHEN [IsCommonSpace] = 1 AND LOWER(LTRIM(RTRIM([Number]))) IN ('stairs','stairwell','stairs / stairwell','elevator') THEN 90 ELSE [Width] END,
                    CASE WHEN [IsCommonSpace] = 1 AND LOWER(LTRIM(RTRIM([Number]))) IN ('stairs','stairwell','stairs / stairwell','elevator') THEN 80 ELSE [Height] END,
                    CASE WHEN [IsCommonSpace] = 1 AND LOWER(LTRIM(RTRIM([Number]))) IN ('stairs','stairwell','stairs / stairwell','elevator')
                        AND ([Width] <> 90 OR [Height] <> 80) THEN 1 ELSE 0 END
                FROM [Units] WHERE [DeletedAt] IS NULL
                UNION ALL
                SELECT [Id], 1, [FloorId], [X], [Y],
                    CASE WHEN [Kind] IN (0,1) THEN 90 ELSE [Width] END,
                    CASE WHEN [Kind] IN (0,1) THEN 80 ELSE [Height] END,
                    CASE WHEN [Kind] IN (0,1) AND ([Width] <> 90 OR [Height] <> 80) THEN 1 ELSE 0 END
                FROM [LayoutFeatures];
                IF EXISTS (SELECT 1 FROM @geometry a JOIN @geometry b ON a.[FloorId] = b.[FloorId]
                    AND (a.[Id] <> b.[Id] OR a.[Feature] <> b.[Feature])
                    WHERE a.[Changed] = 1 AND a.[X] < b.[X] + b.[Width] AND a.[X] + a.[Width] > b.[X]
                        AND a.[Y] < b.[Y] + b.[Height] AND a.[Y] + a.[Height] > b.[Y])
                    THROW 51000, 'Fixed stairs/elevator sizing would overlap another object. Resolve placement before applying this migration.', 1;
                UPDATE [LayoutFeatures] SET [Width] = 90, [Height] = 80
                    WHERE [Kind] IN (0,1) AND ([Width] <> 90 OR [Height] <> 80);
                UPDATE [LayoutFeatures] SET [Label] = 'Stairs'
                    WHERE [Kind] = 0 AND LOWER(LTRIM(RTRIM([Label]))) IN ('stairwell','stairs / stairwell');
                UPDATE [Units] SET [Width] = 90, [Height] = 80
                    WHERE [IsCommonSpace] = 1 AND LOWER(LTRIM(RTRIM([Number]))) IN ('stairs','stairwell','stairs / stairwell','elevator')
                        AND ([Width] <> 90 OR [Height] <> 80);
                UPDATE [Units] SET [Number] = 'Stairs'
                    WHERE [IsCommonSpace] = 1 AND LOWER(LTRIM(RTRIM([Number]))) IN ('stairwell','stairs / stairwell');
                """);
            migrationBuilder.AddCheckConstraint(
                name: "CK_LayoutFeature_FixedSize", table: "LayoutFeatures",
                sql: "[Kind] NOT IN (0, 1) OR ([Width] = 90 AND [Height] = 80)");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Units] WHERE [DeletedAt] IS NOT NULL)
                    THROW 51000, 'Restore archived units before downgrading; removing their marker would reactivate them.', 1;
                """);
            migrationBuilder.DropCheckConstraint(name: "CK_LayoutFeature_FixedSize", table: "LayoutFeatures");
            migrationBuilder.DropColumn(name: "DeletedAt", table: "Units");
        }
    }
}
