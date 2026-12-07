using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SetteLingue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "skips",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)",
                oldMaxLength: 3);

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "proposals",
                type: "character varying(20)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)");

            migrationBuilder.AddColumn<bool>(
                name: "AllLanguages",
                schema: "limbas",
                table: "projects",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                schema: "limbas",
                table: "languages",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)",
                oldMaxLength: 3);

            migrationBuilder.AddColumn<bool>(
                name: "ArchiveOnly",
                schema: "limbas",
                table: "languages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Iso6393",
                schema: "limbas",
                table: "languages",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "curators",
                type: "character varying(20)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)");

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "sdc",
                columns: new[] { "ArchiveOnly", "Iso6393" },
                values: new object[] { false, "sdc" });

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "sdn",
                columns: new[] { "ArchiveOnly", "Iso6393" },
                values: new object[] { false, "sdn" });

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "src",
                columns: new[] { "ArchiveOnly", "Iso6393", "Name" },
                values: new object[] { false, "src", "Sardo logudorese" });

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "sro",
                columns: new[] { "ArchiveOnly", "Iso6393", "Name" },
                values: new object[] { false, "sro", "Sardo campidanese" });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "languages",
                columns: new[] { "Code", "ArchiveOnly", "Iso6393", "Name", "OpenForProposals", "OrthographyRules" },
                values: new object[,]
                {
                    { "algherese", true, null, "Algherese", false, null },
                    { "nuorese", true, null, "Sardo nuorese", false, null },
                    { "tabarchino", true, null, "Tabarchino", false, null }
                });

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a001"),
                column: "AllLanguages",
                value: false);

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a002"),
                column: "AllLanguages",
                value: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "algherese");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "nuorese");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "tabarchino");

            migrationBuilder.DropColumn(
                name: "AllLanguages",
                schema: "limbas",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "ArchiveOnly",
                schema: "limbas",
                table: "languages");

            migrationBuilder.DropColumn(
                name: "Iso6393",
                schema: "limbas",
                table: "languages");

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "skips",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "proposals",
                type: "character varying(3)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)");

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                schema: "limbas",
                table: "languages",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "curators",
                type: "character varying(3)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)");

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "src",
                column: "Name",
                value: "Logudorese");

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "languages",
                keyColumn: "Code",
                keyValue: "sro",
                column: "Name",
                value: "Campidanese");
        }
    }
}
