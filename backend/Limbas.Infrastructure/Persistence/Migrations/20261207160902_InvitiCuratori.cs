using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvitiCuratori : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InvitationId",
                schema: "limbas",
                table: "staff_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RulesVersion",
                schema: "limbas",
                table: "curators",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "curator_invitations",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    InvitedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcceptedById = table.Column<Guid>(type: "uuid", nullable: true),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_curator_invitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_curator_invitations_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_curator_invitations_Email_LanguageCode",
                schema: "limbas",
                table: "curator_invitations",
                columns: new[] { "Email", "LanguageCode" },
                unique: true,
                filter: "\"AcceptedAt\" IS NULL AND \"WithdrawnAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_curator_invitations_LanguageCode",
                schema: "limbas",
                table: "curator_invitations",
                column: "LanguageCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "curator_invitations",
                schema: "limbas");

            migrationBuilder.DropColumn(
                name: "InvitationId",
                schema: "limbas",
                table: "staff_actions");

            migrationBuilder.DropColumn(
                name: "RulesVersion",
                schema: "limbas",
                table: "curators");
        }
    }
}
