using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RegistroStaff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SuspendedAt",
                schema: "limbas",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                schema: "limbas",
                table: "curators",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvitedById",
                schema: "limbas",
                table: "curators",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "staff_actions",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: true),
                    Detail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_staff_actions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_staff_actions_At",
                schema: "limbas",
                table: "staff_actions",
                column: "At");

            // Solo aggiunte: il registro non si riscrive e non si cancella, nemmeno per errore.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION limbas.staff_actions_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'staff_actions: il registro accetta solo aggiunte';
                END $$;
                CREATE TRIGGER staff_actions_append_only BEFORE UPDATE OR DELETE ON limbas.staff_actions
                    FOR EACH ROW EXECUTE FUNCTION limbas.staff_actions_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_actions",
                schema: "limbas");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS limbas.staff_actions_append_only();");

            migrationBuilder.DropColumn(
                name: "SuspendedAt",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                schema: "limbas",
                table: "curators");

            migrationBuilder.DropColumn(
                name: "InvitedById",
                schema: "limbas",
                table: "curators");
        }
    }
}
