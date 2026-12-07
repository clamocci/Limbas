#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Prova di ripristino: carica una copia in un database di prova (mai quello vero), confronta il numero di
# righe di ogni tabella con quello del database in uso e poi toglie il database di prova.
#
#   COMPOSE_FILE=deploy/docker-compose.prod.yml deploy/backup/restore-test.sh backups/limbas-....dump
#
# Se il database in uso è cambiato dopo la copia, le righe possono non coincidere: lo script lo dice
# e mostra le differenze, senza considerarlo per forza un errore (usare una copia fatta un momento prima).
set -euo pipefail

dump="${1:?Uso: restore-test.sh <file.dump>}"
[ -r "$dump" ] || { echo "Non riesco a leggere $dump" >&2; exit 2; }
COMPOSE_FILE="${COMPOSE_FILE:-deploy/docker-compose.local.yml}"
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }
scratch="limbas_restore_test"

counts_sql="select table_name, (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', table_schema, table_name), false, true, '')))[1]::text
            from information_schema.tables where table_schema = 'limbas' and table_type = 'BASE TABLE' order by 1"
counts() { compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $1 -At -F ' ' -c \"$counts_sql\""; }

cleanup() { compose exec -T db sh -c "dropdb -U \"\$POSTGRES_USER\" --if-exists $scratch" > /dev/null 2>&1 || true; }
trap cleanup EXIT

cleanup
compose exec -T db sh -c "createdb -U \"\$POSTGRES_USER\" -T template0 $scratch"
# --exit-on-error: un ripristino a metà non deve passare per riuscito.
compose exec -T db sh -c "pg_restore -U \"\$POSTGRES_USER\" -d $scratch --exit-on-error --no-owner" < "$dump"

live="$(compose exec -T db sh -c 'echo $POSTGRES_DB' | tr -d '\r')"
counts "$live" > /tmp/limbas-counts-live.$$
counts "$scratch" > /tmp/limbas-counts-restored.$$
trap 'cleanup; rm -f /tmp/limbas-counts-*.$$' EXIT

tables="$(wc -l < /tmp/limbas-counts-restored.$$ | tr -d ' ')"
[ "$tables" -gt 0 ] || { echo "ERRORE: il database ripristinato non ha nessuna tabella dello schema limbas." >&2; exit 1; }

echo "Tabelle ripristinate: $tables"
echo "Righe (ripristinato)  :"; sed 's/^/  /' /tmp/limbas-counts-restored.$$
if diff -u /tmp/limbas-counts-live.$$ /tmp/limbas-counts-restored.$$ > /tmp/limbas-diff.$$; then
  echo "Il numero di righe coincide con il database in uso: ripristino riuscito."
else
  echo "ATTENZIONE: le righe non coincidono con il database in uso (-in uso / +ripristinato):"
  cat /tmp/limbas-diff.$$
  rm -f /tmp/limbas-diff.$$
  exit 3
fi
rm -f /tmp/limbas-diff.$$
