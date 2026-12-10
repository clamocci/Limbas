using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Corsi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "course_cards",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Lesson = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Theme = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Tense = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    WordUnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    Situation = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_cards", x => x.Id);
                    table.CheckConstraint("ck_course_cards_kind", "\"Kind\" IN ('word','noun','adjective','verb','phrase')");
                    table.ForeignKey(
                        name: "FK_course_cards_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_course_cards_units_WordUnitId",
                        column: x => x.WordUnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "course_choices",
                schema: "limbas",
                columns: table => new
                {
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChosenById = table.Column<Guid>(type: "uuid", nullable: false),
                    ChosenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_choices", x => new { x.UnitId, x.LanguageCode });
                    table.ForeignKey(
                        name: "FK_course_choices_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_course_choices_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_course_choices_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_course_choices_users_ChosenById",
                        column: x => x.ChosenById,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proposal_forms",
                schema: "limbas",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Text = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proposal_forms", x => new { x.ProposalId, x.Key });
                    table.ForeignKey(
                        name: "FK_proposal_forms_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "course_fields",
                schema: "limbas",
                columns: table => new
                {
                    CardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Hint = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Example = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_fields", x => new { x.CardId, x.Key });
                    table.ForeignKey(
                        name: "FK_course_fields_course_cards_CardId",
                        column: x => x.CardId,
                        principalSchema: "limbas",
                        principalTable: "course_cards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "projects",
                columns: new[] { "Id", "AllLanguages", "AllowsVariants", "Name", "Slug", "SourceRevision", "UploadTokenHash" },
                values: new object[] { new Guid("00000000-0000-0000-0000-00000000a005"), true, true, "Corsi di lingua", "corso", null, null });

            migrationBuilder.CreateIndex(
                name: "IX_course_cards_Lesson_Position",
                schema: "limbas",
                table: "course_cards",
                columns: new[] { "Lesson", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_course_cards_UnitId",
                schema: "limbas",
                table: "course_cards",
                column: "UnitId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_course_cards_WordUnitId",
                schema: "limbas",
                table: "course_cards",
                column: "WordUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_course_choices_ChosenById",
                schema: "limbas",
                table: "course_choices",
                column: "ChosenById");

            migrationBuilder.CreateIndex(
                name: "IX_course_choices_LanguageCode",
                schema: "limbas",
                table: "course_choices",
                column: "LanguageCode");

            migrationBuilder.CreateIndex(
                name: "IX_course_choices_ProposalId",
                schema: "limbas",
                table: "course_choices",
                column: "ProposalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_choices",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "course_fields",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "proposal_forms",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "course_cards",
                schema: "limbas");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a005"));
        }
    }
}
