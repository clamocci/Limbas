using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SezioniDiCultura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_kind",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.AddColumn<Guid>(
                name: "AuthorId",
                schema: "limbas",
                table: "culture_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                schema: "limbas",
                table: "culture_items",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "culture_authors",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    BornYear = table.Column<int>(type: "integer", nullable: false),
                    BornApprox = table.Column<bool>(type: "boolean", nullable: false),
                    DiedYear = table.Column<int>(type: "integer", nullable: true),
                    Bio = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    BioBy = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ShowBio = table.Column<bool>(type: "boolean", nullable: false),
                    NameKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    PlaceKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_authors", x => x.Id);
                    table.CheckConstraint("ck_culture_authors_died", "\"DiedYear\" IS NULL OR \"DiedYear\" >= \"BornYear\"");
                    table.CheckConstraint("ck_culture_authors_key", "\"NameKey\" <> '' AND \"PlaceKey\" <> ''");
                });

            migrationBuilder.CreateTable(
                name: "culture_figures",
                schema: "limbas",
                columns: table => new
                {
                    ItemId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Looks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Threatens = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WhenWhere = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    QuoteText = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    QuotePage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    QuoteImageUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_figures", x => new { x.ItemId, x.Position });
                    table.CheckConstraint("ck_culture_figures_quote", "(\"QuoteText\" IS NULL) = (\"QuotePage\" IS NULL) AND (\"QuoteText\" IS NULL) = (\"QuoteImageUrl\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_culture_figures_culture_items_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "limbas",
                        principalTable: "culture_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "culture_item_topics",
                schema: "limbas",
                columns: table => new
                {
                    ItemId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Topic = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_item_topics", x => new { x.ItemId, x.Topic });
                    table.CheckConstraint("ck_culture_item_topics_topic", "\"Topic\" IN ('natura','casa-famiglia','lavoro-campagna','nostalgia','amore','fede-feste')");
                    table.ForeignKey(
                        name: "FK_culture_item_topics_culture_items_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "limbas",
                        principalTable: "culture_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "culture_figure_words",
                schema: "limbas",
                columns: table => new
                {
                    ItemId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    FigurePosition = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Word = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_figure_words", x => new { x.ItemId, x.FigurePosition, x.Position });
                    table.ForeignKey(
                        name: "FK_culture_figure_words_culture_figures_ItemId_FigurePosition",
                        columns: x => new { x.ItemId, x.FigurePosition },
                        principalSchema: "limbas",
                        principalTable: "culture_figures",
                        principalColumns: new[] { "ItemId", "Position" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_culture_figure_words_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_AuthorId",
                schema: "limbas",
                table: "culture_items",
                column: "AuthorId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_author",
                schema: "limbas",
                table: "culture_items",
                sql: "(\"Kind\" = 'poesia') = (\"AuthorId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_kind",
                schema: "limbas",
                table: "culture_items",
                sql: "\"Kind\" IN ('filastrocca','canto','ninna-nanna','indovinelli','curiosita','poesia')");

            migrationBuilder.CreateIndex(
                name: "IX_culture_authors_NameKey_PlaceKey_BornYear",
                schema: "limbas",
                table: "culture_authors",
                columns: new[] { "NameKey", "PlaceKey", "BornYear" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_culture_figure_words_LanguageCode",
                schema: "limbas",
                table: "culture_figure_words",
                column: "LanguageCode");

            migrationBuilder.CreateIndex(
                name: "IX_culture_item_topics_Topic",
                schema: "limbas",
                table: "culture_item_topics",
                column: "Topic");

            migrationBuilder.AddForeignKey(
                name: "FK_culture_items_culture_authors_AuthorId",
                schema: "limbas",
                table: "culture_items",
                column: "AuthorId",
                principalSchema: "limbas",
                principalTable: "culture_authors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Le figure delle curiosità già caricate diventano schede con la sola riga breve (nome e descrizione): le altre voci la fonte le tace.
            // Le righe vecchie restano dov'erano, ma il codice non le legge più.
            migrationBuilder.Sql(@"INSERT INTO limbas.culture_figures (""ItemId"", ""Position"", ""Name"", ""Summary"")
SELECT ""ItemId"", ""Position"", ""Text"", ""Translation"" FROM limbas.culture_lines WHERE ""Role"" = 'figure';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Il vecchio vincolo non conosce le poesie: senza questa riga il ritorno indietro fallirebbe su un database che ne ha.
            migrationBuilder.Sql(@"DELETE FROM limbas.culture_items WHERE ""Kind"" = 'poesia';");

            migrationBuilder.DropForeignKey(
                name: "FK_culture_items_culture_authors_AuthorId",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropTable(
                name: "culture_authors",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "culture_figure_words",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "culture_item_topics",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "culture_figures",
                schema: "limbas");

            migrationBuilder.DropIndex(
                name: "IX_culture_items_AuthorId",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_author",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_kind",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "AuthorId",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "SearchText",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_kind",
                schema: "limbas",
                table: "culture_items",
                sql: "\"Kind\" IN ('filastrocca','canto','ninna-nanna','indovinelli','curiosita')");
        }
    }
}
