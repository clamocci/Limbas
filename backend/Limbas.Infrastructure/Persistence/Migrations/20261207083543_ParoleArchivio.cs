using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ParoleArchivio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_proposals_one_approved",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.AddColumn<bool>(
                name: "IsVariant",
                schema: "limbas",
                table: "proposals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Place",
                schema: "limbas",
                table: "proposals",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowsVariants",
                schema: "limbas",
                table: "projects",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a001"),
                column: "AllowsVariants",
                value: false);

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "projects",
                columns: new[] { "Id", "AllowsVariants", "Name", "Slug", "SourceRevision", "UploadTokenHash" },
                values: new object[] { new Guid("00000000-0000-0000-0000-00000000a002"), true, "Archivio delle parole", "archivio", null, null });

            migrationBuilder.CreateIndex(
                name: "ux_proposals_one_approved",
                schema: "limbas",
                table: "proposals",
                columns: new[] { "UnitId", "LanguageCode" },
                unique: true,
                filter: "\"Status\" = 'Approved' AND NOT \"IsVariant\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_proposals_one_approved",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a002"));

            migrationBuilder.DropColumn(
                name: "IsVariant",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropColumn(
                name: "Place",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropColumn(
                name: "AllowsVariants",
                schema: "limbas",
                table: "projects");

            migrationBuilder.CreateIndex(
                name: "ux_proposals_one_approved",
                schema: "limbas",
                table: "proposals",
                columns: new[] { "UnitId", "LanguageCode" },
                unique: true,
                filter: "\"Status\" = 'Approved'");
        }
    }
}
