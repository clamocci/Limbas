// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RegistroConScadenza : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Il registro resta di sole aggiunte, con una eccezione: si possono cancellare le righe più vecchie di 24 mesi
            // (i tempi di conservazione dell'informativa). Modifiche, TRUNCATE (stessa funzione, a livello di istruzione) e righe recenti restano vietate.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION limbas.staff_actions_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD."At" < now() - interval '24 months' THEN RETURN OLD; END IF;
                    END IF;
                    RAISE EXCEPTION 'staff_actions: il registro accetta solo aggiunte (si cancellano solo le righe più vecchie di 24 mesi)';
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION limbas.staff_actions_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'staff_actions: il registro accetta solo aggiunte';
                END $$;
                """);
        }
    }
}
