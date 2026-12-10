using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cinque nomi dell'archivio avevano il genere sbagliato (informazione, azione, età: femminili; budello, calcagno: maschili).
    /// Un'unità si riconosce da testo + categoria: la categoria sta in <c>Context</c>, quindi si cambia quella, sulla STESSA riga,
    /// così forme, voci, storia e schede del corso restano attaccate. Se la riga non c'è, o esiste già quella col genere giusto
    /// (la sposterebbe su un doppione), non si tocca niente: il caso lo decide una persona. Su un database vuoto non fa niente.
    /// </summary>
    public partial class GenereDeiNomi : Migration
    {
        private static readonly (string Text, string From, string To)[] Changes =
        [
            ("informazione", "nome m", "nome f"),
            ("azione", "nome m", "nome f"),
            ("età", "nome m", "nome f"),
            ("budello", "nome f", "nome m"),
            ("calcagno", "nome f", "nome m"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) { foreach (var c in Changes) Move(migrationBuilder, c.Text, c.From, c.To); }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) { foreach (var c in Changes) Move(migrationBuilder, c.Text, c.To, c.From); }

        private static void Move(MigrationBuilder mb, string text, string from, string to) =>
            mb.Sql($"""
                UPDATE limbas.units u SET "Context" = '{to}'
                WHERE u."ProjectId" = (SELECT p."Id" FROM limbas.projects p WHERE p."Slug" = 'archivio')
                  AND u."Text" = '{text}' AND u."Context" = '{from}'
                  AND NOT EXISTS (SELECT 1 FROM limbas.units o WHERE o."ProjectId" = u."ProjectId" AND o."TextHash" = u."TextHash" AND o."Context" = '{to}');
                """);
    }
}
