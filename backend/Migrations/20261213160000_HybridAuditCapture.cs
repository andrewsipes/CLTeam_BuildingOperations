using Microsoft.EntityFrameworkCore.Migrations;

namespace backend.Migrations;

public sealed partial class HybridAuditCapture : Migration
{
    private sealed record Capture(string Table, string Entity, string[] Fields, string[] Redacted, string Scope);

    // Frozen migration policy: future coverage changes belong in another migration.
    private static readonly Capture[] Tables =
    [
        new("Roles", "RoleAssignment", ["UserAccountId", "Role", "BuildingId"], [], "x.[BuildingId]"),
        new("Leases", "Lease", ["UnitId", "HouseholdId", "From", "Until", "MonthlyRent", "Cancelled"], [],
            "(SELECT [BuildingId] FROM [Units] WHERE [Id] = x.[UnitId])"),
        new("WorkOrders", "WorkOrder", ["BuildingId", "UnitId", "ReportedBy", "TechnicianId", "CategoryId", "Status",
            "Priority", "CreatedAt", "DueAt", "ResolvedAt", "AutoCloseAt", "SlaBreached"], ["Title", "Description"], "x.[BuildingId]"),
        new("History", "StatusHistory", ["WorkOrderId", "Status", "ActorId", "At"], [],
            "(SELECT [BuildingId] FROM [WorkOrders] WHERE [Id] = x.[WorkOrderId])"),
        new("Readings", "MeterReading", ["MeterId", "Date", "Value"], [],
            "(SELECT [BuildingId] FROM [Meters] WHERE [Id] = x.[MeterId])"),
        new("ReadingCorrections", "MeterReadingCorrection", ["ReadingId", "Sequence", "PreviousValue", "Value", "At"], ["Reason"],
            "(SELECT m.[BuildingId] FROM [Readings] r JOIN [Meters] m ON m.[Id] = r.[MeterId] WHERE r.[Id] = x.[ReadingId])"),
        new("BillingRuns", "BillingRun", ["BuildingId", "From", "Until", "SharedCost", "Allocation", "IssuedAt", "DueDate"], [], "x.[BuildingId]"),
        new("Statements", "Statement", ["BillingRunId", "UnitId", "HouseholdId", "Total", "Overdue"], [],
            "(SELECT [BuildingId] FROM [Units] WHERE [Id] = x.[UnitId])"),
        new("StatementLines", "StatementLine", ["StatementId", "Amount"], ["Description"],
            "(SELECT u.[BuildingId] FROM [Statements] s JOIN [Units] u ON u.[Id] = s.[UnitId] WHERE s.[Id] = x.[StatementId])"),
        new("Payments", "SimulatedPayment", ["StatementId", "ActorId", "Amount", "At"], [],
            "(SELECT u.[BuildingId] FROM [Statements] s JOIN [Units] u ON u.[Id] = s.[UnitId] WHERE s.[Id] = x.[StatementId])"),
        new("Announcements", "Announcement", ["BuildingId", "FloorId", "TargetRole", "PublishAt", "ExpiresAt", "Published", "Expired"],
            ["Title", "Body"], "x.[BuildingId]")
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
            migrationBuilder.Sql(Trigger(table));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
            migrationBuilder.Sql($"DROP TRIGGER [TR_{table.Table}_AuditCapture];");
    }

    private static string Snapshot(Capture table, string alias)
    {
        var fields = table.Fields.Select(f => $"{alias}.[{f}] AS [{f}]")
            .Concat(table.Redacted.Select(f => $"N'[redacted]' AS [{f}]"));
        return $"SELECT {string.Join(", ", fields)} FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER";
    }

    private static string Trigger(Capture table) => $$"""
        CREATE TRIGGER [TR_{{table.Table}}_AuditCapture] ON [{{table.Table}}] AFTER INSERT, UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;
            DECLARE @context nvarchar(4000) = CONVERT(nvarchar(4000), SESSION_CONTEXT(N'BuildingOperations.AuditContext'));
            IF @context IS NOT NULL AND ISJSON(@context, OBJECT) <> 1
                THROW 51003, 'Invalid database audit context.', 1;
            IF EXISTS (SELECT 1 FROM OPENJSON(@context)
                WHERE [key] IN (N'actorType', N'actorId', N'correlationId') AND [type] NOT IN (0, 1))
                OR EXISTS (SELECT [key] FROM OPENJSON(@context)
                    WHERE [key] IN (N'actorType', N'actorId', N'correlationId') GROUP BY [key] HAVING COUNT(*) > 1)
                THROW 51003, 'Invalid database audit context fields.', 1;
            DECLARE @actorType nvarchar(4000) = COALESCE(JSON_VALUE(@context, '$.actorType'), N'Unknown');
            DECLARE @actor uniqueidentifier = TRY_CONVERT(uniqueidentifier, JSON_VALUE(@context, '$.actorId'));
            IF @actorType NOT IN (N'Account', N'System', N'Anonymous', N'Unknown')
                OR (@actorType = N'Account' AND (@actor IS NULL OR LEN(JSON_VALUE(@context, '$.actorId')) <> 36))
                OR (@actorType <> N'Account' AND JSON_VALUE(@context, '$.actorId') IS NOT NULL)
                THROW 51003, 'Invalid database audit actor context.', 1;
            DECLARE @correlation nvarchar(4000) = JSON_VALUE(@context, '$.correlationId');
            IF @correlation IS NOT NULL AND DATALENGTH(@correlation) > 0
                AND (DATALENGTH(@correlation) > 200 OR LEN(LTRIM(RTRIM(@correlation))) = 0)
                THROW 51003, 'Invalid database audit correlation context.', 1;
            IF @correlation IS NULL OR DATALENGTH(@correlation) = 0
                SET @correlation = N'sql:' + CONVERT(nvarchar(36), NEWID());
            INSERT INTO [Audit] ([Id], [ActorId], [ActorType], [BuildingId], [ResourceId],
                [Action], [At], [CorrelationId], [EntityType], [Outcome], [ChangesJson])
            SELECT NEWID(), @actor, @actorType,
                CASE WHEN i.[Id] IS NOT NULL AND d.[Id] IS NOT NULL
                    AND (scopes.[AfterScope] <> scopes.[BeforeScope]
                        OR (scopes.[AfterScope] IS NULL AND scopes.[BeforeScope] IS NOT NULL)
                        OR (scopes.[AfterScope] IS NOT NULL AND scopes.[BeforeScope] IS NULL))
                    THEN NULL ELSE COALESCE(scopes.[AfterScope], scopes.[BeforeScope]) END,
                COALESCE(i.[Id], d.[Id]),
                N'database.{{table.Entity}}.' + CASE WHEN d.[Id] IS NULL THEN N'inserted'
                    WHEN i.[Id] IS NULL THEN N'deleted' ELSE N'updated' END,
                TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'), @correlation, N'{{table.Entity}}', N'Success',
                (SELECT N'DatabaseTrigger' AS [source], JSON_QUERY((
                    SELECT N'{{table.Entity}}' AS [entityType], COALESCE(i.[Id], d.[Id]) AS [entityId],
                        CASE WHEN d.[Id] IS NULL THEN N'Added' WHEN i.[Id] IS NULL THEN N'Deleted' ELSE N'Modified' END AS [operation],
                        JSON_QUERY(CASE WHEN d.[Id] IS NOT NULL THEN ({{Snapshot(table, "d")}}) END) AS [before],
                        JSON_QUERY(CASE WHEN i.[Id] IS NOT NULL THEN ({{Snapshot(table, "i")}}) END) AS [after]
                    FOR JSON PATH, INCLUDE_NULL_VALUES)) AS [changes]
                FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
            FROM inserted i FULL OUTER JOIN deleted d ON i.[Id] = d.[Id]
            CROSS APPLY (SELECT {{table.Scope.Replace("x.", "i.", StringComparison.Ordinal)}} AS [AfterScope],
                {{table.Scope.Replace("x.", "d.", StringComparison.Ordinal)}} AS [BeforeScope]) scopes;
        END
        """;
}
