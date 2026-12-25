#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Prova di ripristino: carica una copia in un database di prova (mai quello vero), confronta il numero di
# righe di ogni tabella con quello del database in uso e poi toglie il database di prova.
# Controlla anche l'archivio delle voci che sta accanto alla copia (…-voci.tar): si deve leggere per intero e
# contenere il file di ogni voce in attesa o approvata del database ripristinato.
#
#   COMPOSE_FILE=deploy/docker-compose.prod.yml deploy/backup/restore-test.sh backups/limbas-....dump
#
# Una copia cifrata (.age) vuole la chiave privata: BACKUP_AGE_IDENTITY=/percorso/chiave. La prova si fa dove la chiave sta, mai sul server.
#
# Esce con errore (3) anche se le righe non coincidono con il database in uso: se nel frattempo qualcuno ha
# scritto, la differenza è normale. Provare con una copia appena fatta, o leggere le differenze che mostra.
set -euo pipefail

dump="${1:?Uso: restore-test.sh <file.dump>}"
[ -r "$dump" ] || { echo "Non riesco a leggere $dump" >&2; exit 2; }
COMPOSE_FILE="${COMPOSE_FILE:-deploy/docker-compose.local.yml}"
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }
scratch="limbas_restore_test"

counts_sql="select table_name, (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', table_schema, table_name), false, true, '')))[1]::text
            from information_schema.tables where table_schema = 'limbas' and table_type = 'BASE TABLE' order by 1"
counts() { compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $1 -At -F ' ' -c \"$counts_sql\""; }

tmp="$(umask 077; mktemp -d)"
drop_scratch() { compose exec -T db sh -c "dropdb -U \"\$POSTGRES_USER\" --if-exists $scratch" > /dev/null 2>&1 || true; }
cleanup() { drop_scratch; rm -rf "$tmp"; }
trap cleanup EXIT

# decifra <file .age> <dove>: in una cartella temporanea che si cancella all'uscita.
decifra() {
  [ -r "${BACKUP_AGE_IDENTITY:-}" ] || { echo "La copia è cifrata: serve BACKUP_AGE_IDENTITY (il file della chiave privata)." >&2; exit 2; }
  ( umask 077; age -d -i "$BACKUP_AGE_IDENTITY" -o "$2" "$1" )
}
voices="${dump%.age}"; voices="${voices%.dump}-voci.tar"
case "$dump" in *.age)
  decifra "$dump" "$tmp/copia.dump"; dump="$tmp/copia.dump"
  if [ -r "$voices.age" ]; then decifra "$voices.age" "$tmp/voci.tar"; voices="$tmp/voci.tar"; fi ;;
esac

drop_scratch
# Con l'immagine di oggi ripristina limbas-ripristina (salta le voci di PostGIS delle copie vecchie); un server con l'immagine di prima usa pg_restore.
# --exit-on-error: un ripristino a metà non deve passare per riuscito.
if compose exec -T db sh -c 'command -v limbas-ripristina' > /dev/null 2>&1; then
  compose exec -T db limbas-ripristina "$scratch" < "$dump"
else
  compose exec -T db sh -c "createdb -U \"\$POSTGRES_USER\" -T template0 $scratch"
  compose exec -T db sh -c "pg_restore -U \"\$POSTGRES_USER\" -d $scratch --exit-on-error --no-owner" < "$dump"
fi

live="$(compose exec -T db sh -c 'echo $POSTGRES_DB' | tr -d '\r')"
counts "$live" > "$tmp/live"
counts "$scratch" > "$tmp/restored"

tables="$(wc -l < "$tmp/restored" | tr -d ' ')"
[ "$tables" -gt 0 ] || { echo "ERRORE: il database ripristinato non ha nessuna tabella dello schema limbas." >&2; exit 1; }

echo "Tabelle ripristinate: $tables"

# Le voci: l'archivio si estrae in una cartella di prova (mai nel volume vero) e si confronta con il database ripristinato.
needed_sql="select \\\"FileName\\\" from limbas.recordings where \\\"FileName\\\" is not null and \\\"Status\\\" in ('Pending','Approved') order by 1"
has_recordings="$(grep -c '^recordings ' "$tmp/restored" || true)"
if [ "$has_recordings" -gt 0 ]; then
  compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $scratch -At -c \"$needed_sql\"" | tr -d '\r' > "$tmp/needed"
  [ -r "$voices" ] || { echo "ERRORE: manca l'archivio delle voci $voices." >&2; exit 1; }
  mkdir "$tmp/voices"
  tar -xf "$voices" -C "$tmp/voices"
  missing=0
  while IFS= read -r name; do
    [ -s "$tmp/voices/$name" ] || { echo "  manca la voce $name" >&2; missing=$((missing + 1)); }
  done < "$tmp/needed"
  [ "$missing" -eq 0 ] || { echo "ERRORE: nell'archivio delle voci mancano $missing file." >&2; exit 1; }
  echo "Voci ripristinate: $(find "$tmp/voices" -type f | wc -l | tr -d ' ') file, di cui richiesti dal database $(wc -l < "$tmp/needed" | tr -d ' ')."
fi
echo "Righe (ripristinato)  :"; sed 's/^/  /' "$tmp/restored"
if diff -u "$tmp/live" "$tmp/restored" > "$tmp/diff"; then
  echo "Il numero di righe coincide con il database in uso: ripristino riuscito."
else
  echo "ATTENZIONE: le righe non coincidono con il database in uso (-in uso / +ripristinato):"
  cat "$tmp/diff"
  exit 3
fi
