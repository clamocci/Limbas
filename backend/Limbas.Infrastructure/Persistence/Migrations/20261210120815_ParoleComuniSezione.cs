using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ParoleComuniSezione : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b003"),
                column: "Description",
                value: "Le voci del menu e i bottoni di ogni pagina.");

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "project_sections",
                columns: new[] { "Id", "Active", "Description", "DisplayName", "ExpectedCount", "Name", "Priority", "ProjectId" },
                values: new object[] { new Guid("00000000-0000-0000-0000-00000000b021"), true, "Le parole che tornano in tutta l'app: Salva, Annulla, Chiudi.", "Parole comuni", null, "Parole comuni", 88, new Guid("00000000-0000-0000-0000-00000000a001") });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b021"));

            migrationBuilder.UpdateData(
                schema: "limbas",
                table: "project_sections",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000b003"),
                column: "Description",
                value: "Le voci del menu e i bottoni che tornano ovunque: Salva, Annulla, Chiudi.");
        }
    }
}
