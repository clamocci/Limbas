using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AggiungiUnaParola : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AddedByPeople",
                schema: "limbas",
                table: "units",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "word_details",
                schema: "limbas",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    Meaning = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_word_details", x => x.ProposalId);
                    table.ForeignKey(
                        name: "FK_word_details_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "projects",
                columns: new[] { "Id", "AllLanguages", "AllowsVariants", "Name", "Slug", "SourceRevision", "UploadTokenHash" },
                values: new object[] { new Guid("00000000-0000-0000-0000-00000000a006"), true, true, "Parole locali", "locali", null, null });

            // Una parola aggiunta da una persona è accesa solo mentre ha almeno una forma approvata: lo tiene il database, così
            // approvare, annullare, correggere, unire, togliere, ritirare (e ogni strada futura) non possono lasciarla accesa senza forme.
            migrationBuilder.Sql("""
                CREATE FUNCTION limbas.sync_added_unit_active() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE ids uuid[];
                BEGIN
                    ids := ARRAY[]::uuid[];
                    IF TG_OP <> 'INSERT' THEN ids := ids || OLD."UnitId"; END IF;
                    IF TG_OP <> 'DELETE' THEN ids := ids || NEW."UnitId"; END IF;
                    UPDATE limbas.units u SET "Active" = EXISTS (SELECT 1 FROM limbas.proposals p WHERE p."UnitId" = u."Id" AND p."Status" = 'Approved')
                    WHERE u."Id" = ANY (ids) AND u."AddedByPeople"
                      AND u."Active" <> EXISTS (SELECT 1 FROM limbas.proposals p WHERE p."UnitId" = u."Id" AND p."Status" = 'Approved');
                    RETURN NULL;
                END $$;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_proposals_sync_added_unit AFTER INSERT OR DELETE OR UPDATE OF "Status", "UnitId" ON limbas.proposals
                FOR EACH ROW EXECUTE FUNCTION limbas.sync_added_unit_active();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER trg_proposals_sync_added_unit ON limbas.proposals;");
            migrationBuilder.Sql("DROP FUNCTION limbas.sync_added_unit_active();");

            migrationBuilder.DropTable(
                name: "word_details",
                schema: "limbas");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a006"));

            migrationBuilder.DropColumn(
                name: "AddedByPeople",
                schema: "limbas",
                table: "units");
        }
    }
}
