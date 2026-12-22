using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations;

public partial class StatementReconciliationObjects : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC(N'CREATE VIEW [dbo].[StatementBalances] AS
            SELECT s.[Id] AS [StatementId], s.[BillingRunId], r.[BuildingId],
                   s.[UnitId], s.[HouseholdId], r.[From], r.[Until], r.[DueDate],
                   s.[Total],
                   COALESCE(p.[Paid], CONVERT(decimal(28,4), 0)) AS [Paid],
                   CONVERT(decimal(29,4), CONVERT(decimal(28,4), s.[Total])
                       - COALESCE(p.[Paid], CONVERT(decimal(28,4), 0))) AS [Balance]
            FROM [dbo].[Statements] s
            INNER JOIN [dbo].[BillingRuns] r ON r.[Id] = s.[BillingRunId]
            LEFT JOIN (
                SELECT [StatementId], CONVERT(decimal(28,4), SUM([Amount])) AS [Paid]
                FROM [dbo].[Payments] GROUP BY [StatementId]
            ) p ON p.[StatementId] = s.[Id];');
            """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE FUNCTION [dbo].[StatementBalancesForBuilding] (@BuildingId uniqueidentifier)
            RETURNS TABLE AS RETURN (
                SELECT [StatementId], [BillingRunId], [BuildingId], [UnitId], [HouseholdId],
                       [From], [Until], [DueDate], [Total], [Paid], [Balance]
                FROM [dbo].[StatementBalances]
                WHERE [BuildingId] = @BuildingId
            );');
            """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE FUNCTION [dbo].[OutstandingStatementsForBuilding]
                (@BuildingId uniqueidentifier, @AsOf date)
            RETURNS TABLE AS RETURN (
                SELECT [StatementId], [BillingRunId], [BuildingId], [UnitId], [HouseholdId],
                       [From], [Until], [DueDate], [Total], [Paid], [Balance],
                       DATEDIFF(day, [DueDate], @AsOf) AS [DaysPastDue]
                FROM [dbo].[StatementBalancesForBuilding](@BuildingId)
                WHERE [DueDate] < @AsOf AND [Balance] > 0
            );');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP FUNCTION [dbo].[OutstandingStatementsForBuilding];");
        migrationBuilder.Sql("DROP FUNCTION [dbo].[StatementBalancesForBuilding];");
        migrationBuilder.Sql("DROP VIEW [dbo].[StatementBalances];");
    }
}
