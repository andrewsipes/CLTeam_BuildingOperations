using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class BuildingPersonScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BuildingId",
                table: "People",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_People_BuildingId",
                table: "People",
                column: "BuildingId");

            migrationBuilder.AddForeignKey(
                name: "FK_People_Buildings_BuildingId",
                table: "People",
                column: "BuildingId",
                principalTable: "Buildings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_People_Buildings_BuildingId",
                table: "People");

            migrationBuilder.DropIndex(
                name: "IX_People_BuildingId",
                table: "People");

            migrationBuilder.DropColumn(
                name: "BuildingId",
                table: "People");
        }
    }
}
