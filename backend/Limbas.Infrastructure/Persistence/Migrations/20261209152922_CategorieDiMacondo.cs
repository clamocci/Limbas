using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CategorieDiMacondo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxLength",
                schema: "limbas",
                table: "units",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Screen",
                schema: "limbas",
                table: "units",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "project_sections",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    ExpectedCount = table.Column<int>(type: "integer", nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_sections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_project_sections_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "limbas",
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "project_sections",
                columns: new[] { "Id", "Active", "Description", "DisplayName", "ExpectedCount", "Name", "Priority", "ProjectId" },
                values: new object[,]
                {
                    { new Guid("00000000-0000-0000-0000-00000000b001"), true, "La porta d'ingresso: entrare, uscire, la password dimenticata.", "Accesso", null, "Accesso", 100, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b002"), true, "La prima pagina: il saluto e cosa c'è di nuovo oggi.", "Home", null, "Home", 95, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b003"), true, "Le voci del menu e i bottoni che tornano ovunque: Salva, Annulla, Chiudi.", "Menu e bottoni", null, "Menu", 90, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b004"), true, "Scrivere, mandare e ricevere messaggi con una persona.", "Chat: i messaggi", null, "Chat", 85, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b005"), true, "Creare un gruppo, invitare e gestire le persone.", "Chat: gruppi", 214, "Chat: gruppi", 80, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b006"), true, "Organizzare un evento, rispondere all'invito, i posti e la lista d'attesa.", "Chat: eventi", 707, "Chat: eventi", 78, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b007"), true, "Le chiamate vocali e video, e lo storico.", "Chat: chiamate", 94, "Chat: chiamate", 76, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b008"), true, "Le cose da ricordare, con la data e l'avviso.", "Promemoria", 257, "Promemoria", 74, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b009"), true, "Gli impegni del giorno e del mese.", "Calendario", 328, "Calendario", 72, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b010"), true, "La lista della spesa, anche condivisa con chi vive con te.", "Spesa", 285, "Spesa", 70, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b011"), true, "Appunti e liste.", "Note", 120, "Note", 68, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b012"), true, "Spese, entrate e budget.", "Bilancio", 441, "Bilancio", 66, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b013"), true, "Le ricette e gli ingredienti.", "Ricette", 343, "Ricette", 64, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b014"), true, "Profilo, privacy, notifiche e moduli da accendere.", "Impostazioni", 1323, "Impostazioni", 62, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b015"), true, "Il piano dei pasti e come lo si segue.", "Piano alimentare", 900, "Piano alimentare", 50, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b016"), true, "Le tabelle, le sedute e i percorsi.", "Allenamento", 2947, "Allenamento", 48, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b017"), true, "I libri letti, le recensioni e i club.", "Club del libro", 667, "Club del libro", 46, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b018"), true, "Comprare e vendere vicino a te.", "Annunci", 699, "Annunci", 44, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b019"), true, "Il diario del ciclo e le previsioni.", "Ciclo", 472, "Ciclo", 42, new Guid("00000000-0000-0000-0000-00000000a001") },
                    { new Guid("00000000-0000-0000-0000-00000000b020"), true, "Gli avvisi dell'app e le preferenze.", "Notifiche", 327, "Notifiche", 60, new Guid("00000000-0000-0000-0000-00000000a001") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_project_sections_ProjectId_Name",
                schema: "limbas",
                table: "project_sections",
                columns: new[] { "ProjectId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "project_sections",
                schema: "limbas");

            migrationBuilder.DropColumn(
                name: "MaxLength",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropColumn(
                name: "Screen",
                schema: "limbas",
                table: "units");
        }
    }
}
