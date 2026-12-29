using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class BillingTermsAndAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PaymentDueDays",
                table: "Buildings",
                type: "int",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>(
                name: "InputFingerprint",
                table: "BillingRuns",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StatementAdjustments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StatementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatementAdjustments", x => x.Id);
                    table.CheckConstraint("CK_Adjustment_Details", "[Amount] <> 0 AND [Amount] = ROUND([Amount], 2) AND LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_StatementAdjustments_Accounts_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementAdjustments_Statements_StatementId",
                        column: x => x.StatementId,
                        principalTable: "Statements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Building_PaymentDueDays",
                table: "Buildings",
                sql: "[PaymentDueDays] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_StatementAdjustments_ActorId_IdempotencyKey",
                table: "StatementAdjustments",
                columns: new[] { "ActorId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StatementAdjustments_StatementId",
                table: "StatementAdjustments",
                column: "StatementId");
            migrationBuilder.Sql("""
                CREATE TRIGGER [TR_StatementAdjustments_Immutable] ON [StatementAdjustments] INSTEAD OF UPDATE, DELETE AS
                BEGIN
                    THROW 51001, 'Financial history is append-only.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER [TR_StatementAdjustments_AuditCapture] ON [StatementAdjustments] AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) RETURN;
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
                    SELECT NEWID(), @actor, @actorType, u.[BuildingId], i.[Id],
                        N'database.StatementAdjustment.inserted', TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'),
                        @correlation, N'StatementAdjustment', N'Success',
                        (SELECT N'DatabaseTrigger' AS [source], JSON_QUERY((
                            SELECT N'StatementAdjustment' AS [entityType], i.[Id] AS [entityId], N'Added' AS [operation],
                                NULL AS [before], JSON_QUERY((
                                    SELECT i.[StatementId], i.[ActorId], i.[Amount], i.[At], N'[redacted]' AS [Reason]
                                    FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER
                                )) AS [after]
                            FOR JSON PATH, INCLUDE_NULL_VALUES)) AS [changes]
                         FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
                    FROM inserted i JOIN [Statements] s ON s.[Id] = i.[StatementId]
                    JOIN [Units] u ON u.[Id] = s.[UnitId];
                END;
                """);
            SetBalanceView(migrationBuilder, includeAdjustments: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [StatementAdjustments]) OR
                    EXISTS (SELECT 1 FROM [Buildings] WHERE [PaymentDueDays] <> 30) OR
                    EXISTS (SELECT 1 FROM [BillingRuns] WHERE [InputFingerprint] IS NOT NULL)
                    THROW 51000, 'Downgrade would discard billing terms, retry identity or financial adjustments.', 1;
                """);
            SetBalanceView(migrationBuilder, includeAdjustments: false);
            migrationBuilder.DropTable(
                name: "StatementAdjustments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Building_PaymentDueDays",
                table: "Buildings");

            migrationBuilder.DropColumn(
                name: "PaymentDueDays",
                table: "Buildings");

            migrationBuilder.DropColumn(
                name: "InputFingerprint",
                table: "BillingRuns");
        }

        private static void SetBalanceView(MigrationBuilder migrationBuilder, bool includeAdjustments)
        {
            var adjustment = includeAdjustments ? "COALESCE(a.[AdjustmentTotal], CONVERT(decimal(28,4), 0))" : "CONVERT(decimal(28,4), 0)";
            var join = includeAdjustments ? """
                LEFT JOIN (
                    SELECT [StatementId], CONVERT(decimal(28,4), SUM([Amount])) AS [AdjustmentTotal]
                    FROM [dbo].[StatementAdjustments] GROUP BY [StatementId]
                ) a ON a.[StatementId] = s.[Id]
                """ : "";
            var additionalColumns = includeAdjustments ? $"""
                , {adjustment} AS [AdjustmentTotal],
                CONVERT(decimal(29,4), CONVERT(decimal(28,4), s.[Total]) + {adjustment}) AS [AdjustedTotal]
                """ : "";
            migrationBuilder.Sql($$"""
                EXEC(N'ALTER VIEW [dbo].[StatementBalances] AS
                SELECT s.[Id] AS [StatementId], s.[BillingRunId], r.[BuildingId],
                    s.[UnitId], s.[HouseholdId], r.[From], r.[Until], r.[DueDate], s.[Total],
                    COALESCE(p.[Paid], CONVERT(decimal(28,4), 0)) AS [Paid],
                    CONVERT(decimal(29,4), CONVERT(decimal(28,4), s.[Total]) + {{adjustment}}
                        - COALESCE(p.[Paid], CONVERT(decimal(28,4), 0))) AS [Balance]
                    {{additionalColumns}}
                FROM [dbo].[Statements] s INNER JOIN [dbo].[BillingRuns] r ON r.[Id] = s.[BillingRunId]
                LEFT JOIN (
                    SELECT [StatementId], CONVERT(decimal(28,4), SUM([Amount])) AS [Paid]
                    FROM [dbo].[Payments] GROUP BY [StatementId]
                ) p ON p.[StatementId] = s.[Id]
                {{join}};');
                """);
        }
    }
}
