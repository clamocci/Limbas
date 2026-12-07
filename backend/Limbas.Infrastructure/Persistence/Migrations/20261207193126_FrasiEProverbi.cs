using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FrasiEProverbi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "book_permissions",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Author = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Key = table.Column<string>(type: "character varying(420)", maxLength: 420, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RegisteredById = table.Column<Guid>(type: "uuid", nullable: false),
                    RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_permissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "saying_details",
                schema: "limbas",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Meaning = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Literal = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Usage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    BookTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    BookAuthor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    BookYear = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    BookPage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Copy = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saying_details", x => x.ProposalId);
                    table.ForeignKey(
                        name: "FK_saying_details_proposals_ProposalId",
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
                values: new object[,]
                {
                    { new Guid("00000000-0000-0000-0000-00000000a003"), true, true, "Modi di dire e proverbi", "proverbi", null, null },
                    { new Guid("00000000-0000-0000-0000-00000000a004"), true, true, "Frasi di tutti i giorni", "frasi", null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_book_permissions_Key",
                schema: "limbas",
                table: "book_permissions",
                column: "Key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "book_permissions",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "saying_details",
                schema: "limbas");

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a003"));

            migrationBuilder.DeleteData(
                schema: "limbas",
                table: "projects",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000a004"));
        }
    }
}
