using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NucleoDelleParole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Core",
                schema: "limbas",
                table: "units",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Finora il nucleo era «priorità diversa da zero» (le parole del corso hanno zero): chi c'è già resta nel nucleo.
            // Il prossimo `make parole` lo riallinea all'elenco.
            migrationBuilder.Sql("""
                UPDATE limbas.units u SET "Core" = true
                FROM limbas.projects p
                WHERE p."Id" = u."ProjectId" AND p."Slug" = 'archivio' AND u."Priority" <> 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Core",
                schema: "limbas",
                table: "units");
        }
    }
}
