using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Cultura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "culture_items",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    PeriodFrom = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    PeriodTo = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    When = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Intro = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Preview = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SourceAuthor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SourceWork = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SourcePublisher = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SourceYear = table.Column<int>(type: "integer", nullable: false),
                    SourcePage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SourceImageUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SourceCopyUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    License = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    SourceFile = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    LoadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_items", x => x.Id);
                    table.CheckConstraint("ck_culture_items_kind", "\"Kind\" IN ('filastrocca','canto','ninna-nanna','indovinelli','curiosita')");
                    table.CheckConstraint("ck_culture_items_license", "\"License\" IN ('pubblico dominio','CC BY-SA 4.0','permesso scritto')");
                    table.CheckConstraint("ck_culture_items_period", "(\"PeriodFrom\" IS NULL) = (\"PeriodTo\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_culture_items_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "culture_lines",
                schema: "limbas",
                columns: table => new
                {
                    ItemId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Translation = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Answer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AnswerTranslation = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_lines", x => new { x.ItemId, x.Role, x.Position });
                    table.CheckConstraint("ck_culture_lines_role", "\"Role\" IN ('verse','alt','word','figure','riddle')");
                    table.ForeignKey(
                        name: "FK_culture_lines_culture_items_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "limbas",
                        principalTable: "culture_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_Active_Kind",
                schema: "limbas",
                table: "culture_items",
                columns: new[] { "Active", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_LanguageCode",
                schema: "limbas",
                table: "culture_items",
                column: "LanguageCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "culture_lines",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "culture_items",
                schema: "limbas");
        }
    }
}
