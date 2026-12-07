#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Copia del database (pg_dump, formato custom) con controllo che sia leggibile e pulizia delle vecchie.
#
#   COMPOSE_FILE=deploy/docker-compose.prod.yml deploy/backup/backup.sh
#
# Variabili (tutte facoltative):
#   COMPOSE_FILE   file compose da usare (predefinito: quello locale)
#   BACKUP_DIR     dove scrivere le copie (predefinito: ./backups, fuori da git)
#   KEEP_DAYS      per quanti giorni tenerle (predefinito: 14)
#   BACKUP_RSYNC   se impostato (es. utente@host:/percorso/), copia lì anche il file nuovo
set -euo pipefail
umask 077   # cartella e file solo del proprietario, anche mentre la copia è in scrittura

COMPOSE_FILE="${COMPOSE_FILE:-deploy/docker-compose.local.yml}"
BACKUP_DIR="${BACKUP_DIR:-backups}"
KEEP_DAYS="${KEEP_DAYS:-14}"
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }

mkdir -p "$BACKUP_DIR"
out="$BACKUP_DIR/limbas-$(date -u +%Y%m%d-%H%M%S).dump"
tmp="$out.partial"
trap 'rm -f "$tmp"' EXIT

# Utente e database sono quelli del contenitore: stessi nomi del compose.
compose exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "$tmp"

# Una copia che non si legge non è una copia: si controlla subito che pg_restore la riconosca.
compose exec -T db pg_restore --list < "$tmp" > /dev/null
[ "$(wc -c < "$tmp")" -gt 1024 ] || { echo "Copia sospettamente piccola: scartata." >&2; exit 1; }

mv "$tmp" "$out"
chmod 600 "$out"
echo "Copia scritta: $out ($(wc -c < "$out") byte)"

find "$BACKUP_DIR" \( -name 'limbas-*.dump' -o -name 'limbas-*.dump.partial' \) -mtime "+$KEEP_DAYS" -print -delete | sed 's/^/Tolta la vecchia: /'

if [ -n "${BACKUP_RSYNC:-}" ]; then
  rsync -a "$out" "$BACKUP_RSYNC"
  echo "Copiata anche su $BACKUP_RSYNC"
fi
