#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Copia del database (pg_dump, formato custom) e delle voci registrate (archivio tar), con controllo che si leggano e pulizia delle vecchie.
#
#   COMPOSE_FILE=deploy/docker-compose.prod.yml deploy/backup/backup.sh
#
# Variabili (tutte facoltative):
#   COMPOSE_FILE   file compose da usare (predefinito: quello locale)
#   BACKUP_DIR     dove scrivere le copie (predefinito: ./backups, fuori da git)
#   KEEP_DAYS      per quanti giorni tenerle (predefinito: 14); le vecchie si tolgono a ogni copia nuova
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
trap 'rm -f "$tmp" "${out%.dump}-voci.tar.partial" "${out%.dump}-immagini.tar.partial"' EXIT

# Utente e database sono quelli del contenitore: stessi nomi del compose.
compose exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "$tmp"

# Una copia che non si legge non è una copia: si controlla subito che pg_restore la riconosca.
compose exec -T db pg_restore --list < "$tmp" > /dev/null
[ "$(wc -c < "$tmp")" -gt 1024 ] || { echo "Copia sospettamente piccola: scartata." >&2; exit 1; }

mv "$tmp" "$out"
chmod 600 "$out"
echo "Copia scritta: $out ($(wc -c < "$out") byte)"

# Le voci, dopo il database: un file arrivato nel frattempo è in più, mai in meno.
audio="${out%.dump}-voci.tar"
if [ -n "$(compose ps -q --status running api 2>/dev/null)" ]; then
  compose exec -T api tar -C /var/limbas/audio -cf - . > "$audio.partial"
  tar -tf "$audio.partial" > /dev/null
  mv "$audio.partial" "$audio"
  chmod 600 "$audio"
  echo "Voci copiate: $audio ($(wc -c < "$audio") byte)"
else
  echo "ATTENZIONE: l'API non è in funzione, le voci NON sono state copiate." >&2
fi

# Le immagini di profilo, nello stesso modo.
avatars="${out%.dump}-immagini.tar"
if [ -n "$(compose ps -q --status running api 2>/dev/null)" ]; then
  compose exec -T api tar -C /var/limbas/avatars -cf - . > "$avatars.partial"
  tar -tf "$avatars.partial" > /dev/null
  mv "$avatars.partial" "$avatars"
  chmod 600 "$avatars"
  echo "Immagini copiate: $avatars ($(wc -c < "$avatars") byte)"
else
  echo "ATTENZIONE: l'API non è in funzione, le immagini di profilo NON sono state copiate." >&2
fi

# Si tolgono le copie che hanno compiuto KEEP_DAYS giorni (l'informativa dice 14): database, voci, immagini, utenti dell'accesso e file a metà.
# In minuti, con un'ora di margine: con un cron quotidiano la copia di 14 giorni fa se ne va oggi e non domani (`-mtime +14` ne terrebbe 15).
# L'ultimo archivio di voci e di immagini resta comunque: se questo giro non ne ha scritto uno nuovo (API ferma), è l'unica copia di quei file.
ultima() { ls -1 "$BACKUP_DIR"/limbas-*"$1" 2>/dev/null | sort | tail -n 1 | sed 's|.*/||' || true; }
find "$BACKUP_DIR" -maxdepth 1 -type f \( -name 'limbas-*.dump*' -o -name 'limbas-*.tar*' \) -mmin "+$((KEEP_DAYS * 1440 - 60))" \
  ! -name "$(ultima -voci.tar)" ! -name "$(ultima -immagini.tar)" -print -delete | sed 's/^/Tolta la vecchia: /'

if [ -n "${BACKUP_RSYNC:-}" ]; then
  rsync -a "$out" "$BACKUP_RSYNC"
  [ -f "$audio" ] && rsync -a "$audio" "$BACKUP_RSYNC"
  [ -f "$avatars" ] && rsync -a "$avatars" "$BACKUP_RSYNC"
  echo "Copiata anche su $BACKUP_RSYNC"
fi
