using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class LeaseDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LeaseDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UploadedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaseDocuments", x => x.Id);
                    table.CheckConstraint("CK_LeaseDocument_Size", "DATALENGTH([Content]) BETWEEN 1 AND 2097152");
                    table.ForeignKey(
                        name: "FK_LeaseDocuments_Accounts_UploadedBy",
                        column: x => x.UploadedBy,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaseDocuments_Leases_LeaseId",
                        column: x => x.LeaseId,
                        principalTable: "Leases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeaseDocuments_LeaseId",
                table: "LeaseDocuments",
                column: "LeaseId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaseDocuments_UploadedBy",
                table: "LeaseDocuments",
                column: "UploadedBy");

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [dbo].[TR_LeaseDocuments_Immutable]
                ON [dbo].[LeaseDocuments] INSTEAD OF UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51001, ''Lease documents are append-only.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [dbo].[LeaseDocuments])
                    THROW 51000, 'Lease documents would be lost. Use an approved archive and downgrade plan.', 1;
                """);
            migrationBuilder.DropTable(
                name: "LeaseDocuments");
        }
    }
}
