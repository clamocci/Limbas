using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RicercaSenzaAccenti : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // unaccent c'è già dove l'immagine lo crea all'avvio (deploy/postgres/init); qui per i database nati senza.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS unaccent SCHEMA public;");
            // Minuscole e senza accenti: immutabile (dizionario esplicito), così si può usare negli indici e nelle query.
            migrationBuilder.Sql(@"CREATE OR REPLACE FUNCTION limbas.fold(t text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
AS $$ SELECT lower(public.unaccent('public.unaccent'::regdictionary, t)) $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS limbas.fold(text);");
        }
    }
}
