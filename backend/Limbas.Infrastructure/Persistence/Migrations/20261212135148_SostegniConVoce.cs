using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SostegniConVoce : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                schema: "limbas",
                table: "supports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecordingId",
                schema: "limbas",
                table: "supports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_supports_RecordingId",
                schema: "limbas",
                table: "supports",
                column: "RecordingId",
                unique: true,
                filter: "\"RecordingId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_supports_recordings_RecordingId",
                schema: "limbas",
                table: "supports",
                column: "RecordingId",
                principalSchema: "limbas",
                principalTable: "recordings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_supports_recordings_RecordingId",
                schema: "limbas",
                table: "supports");

            migrationBuilder.DropIndex(
                name: "IX_supports_RecordingId",
                schema: "limbas",
                table: "supports");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                schema: "limbas",
                table: "supports");

            migrationBuilder.DropColumn(
                name: "RecordingId",
                schema: "limbas",
                table: "supports");
        }
    }
}
