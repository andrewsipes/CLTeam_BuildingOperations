using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace backend.Migrations;

[DbContext(typeof(OperationsDbContext))]
[Migration("20261130161000_ImmutableHistory")]
public sealed class ImmutableHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "Audit", "History", "Readings", "Tariffs", "StatementLines", "Payments", "BillingRuns" })
            migrationBuilder.Sql($"""
                CREATE TRIGGER [TR_{table}_Immutable] ON [{table}] INSTEAD OF UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51001, 'Historical records are append-only.', 1;
                END
                """);
        migrationBuilder.Sql("""
            CREATE TRIGGER [TR_Statements_Immutable] ON [Statements] AFTER UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (
                    SELECT [Id], [BillingRunId], [UnitId], [HouseholdId], [Total] FROM deleted
                    EXCEPT
                    SELECT [Id], [BillingRunId], [UnitId], [HouseholdId], [Total] FROM inserted
                )
                    THROW 51001, 'Issued statement content is immutable.', 1;
            END
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER [TR_Statements_Immutable];");
        foreach (var table in new[] { "Audit", "History", "Readings", "Tariffs", "StatementLines", "Payments", "BillingRuns" })
            migrationBuilder.Sql($"DROP TRIGGER [TR_{table}_Immutable];");
    }
}
