using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RifinituraCategorie : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b010"),
                column: "Priority",
                value: 68);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b011"),
                column: "Priority",
                value: 66);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b012"),
                column: "Priority",
                value: 64);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b013"),
                column: "Priority",
                value: 62);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b014"),
                column: "Priority",
                value: 60);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b020"),
                column: "Priority",
                value: 70);

            migrationBuilder.AddCheckConstraint(
                name: "ck_units_max_length",
                schema: "limbas",
                table: "units",
                sql: "\"MaxLength\" IS NULL OR (\"MaxLength\" BETWEEN 1 AND 1000)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_units_screen_length",
                schema: "limbas",
                table: "units",
                sql: "\"Screen\" IS NULL OR char_length(\"Screen\") <= 300");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_units_max_length",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropCheckConstraint(
                name: "ck_units_screen_length",
                schema: "limbas",
                table: "units");

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b010"),
                column: "Priority",
                value: 70);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b011"),
                column: "Priority",
                value: 68);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b012"),
                column: "Priority",
                value: 66);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b013"),
                column: "Priority",
                value: 64);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b014"),
                column: "Priority",
                value: 62);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b020"),
                column: "Priority",
                value: 60);
        }
    }
}
