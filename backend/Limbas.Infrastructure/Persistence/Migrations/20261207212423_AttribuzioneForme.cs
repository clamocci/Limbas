using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AttribuzioneForme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Source",
                schema: "limbas",
                table: "proposals",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "License",
                schema: "limbas",
                table: "proposals",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceUrl",
                schema: "limbas",
                table: "proposals",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_proposals_attribution",
                schema: "limbas",
                table: "proposals",
                sql: "\"License\" IS DISTINCT FROM 'CC BY-SA 4.0' OR (\"Source\" IS NOT NULL AND \"SourceUrl\" IS NOT NULL)");

            // Prima di questa migration nell'archivio entrava importato solo il volume del sassarese (load-forms):
            // quelle righe, e le correzioni che ne derivano, si marcano «riservata». Testo, stato e fonte non cambiano.
            migrationBuilder.Sql("""
                UPDATE limbas.proposals p SET "License" = 'riservata'
                FROM limbas.units u JOIN limbas.projects pr ON pr."Id" = u."ProjectId"
                WHERE u."Id" = p."UnitId" AND pr."Slug" = 'archivio' AND p."Origin" = 'Import';

                UPDATE limbas.proposals c SET "License" = o."License", "Source" = o."Source"
                FROM limbas.proposals o
                WHERE c."OriginalProposalId" = o."Id" AND o."License" = 'riservata';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_proposals_attribution",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropColumn(
                name: "License",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropColumn(
                name: "SourceUrl",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.AlterColumn<string>(
                name: "Source",
                schema: "limbas",
                table: "proposals",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000,
                oldNullable: true);
        }
    }
}
