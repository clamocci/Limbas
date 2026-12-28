#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Copia del database (pg_dump, formato custom), di voci, immagini di profilo e utenti dell'accesso (archivi tar), con controllo che si leggano
# e pulizia delle vecchie.
#
#   COMPOSE_FILE=deploy/docker-compose.prod.yml deploy/backup/backup.sh
#
# Variabili (tutte facoltative):
#   COMPOSE_FILE   file compose da usare (predefinito: quello locale)
#   BACKUP_DIR     dove scrivere le copie (predefinito: ./backups, fuori da git)
#   KEEP_DAYS      per quanti giorni tenerle (predefinito: 14); le vecchie si tolgono a ogni copia nuova
#   BACKUP_RSYNC   se impostato (es. utente@host:/percorso/), copia lì anche i file nuovi (mai riscrivendo quelli che ci sono)
#   BACKUP_RSYNC_SSH       comando ssh per BACKUP_RSYNC (es. 'ssh -i /percorso/chiave')
#   BACKUP_AGE_RECIPIENT   chiave pubblica `age` (age1…): se impostata, ogni file della copia è cifrato (.age) e il chiaro non resta.
#                          La chiave privata sta altrove, mai sul server.
#   BACKUP_CONF    file con queste variabili, se c'è (predefinito: ./backup.conf), così valgono per il cron, il rilascio e i comandi limbas-*
set -euo pipefail
umask 077   # cartella e file solo del proprietario, anche mentre la copia è in scrittura
# Dove la cartella è condivisa con l'utente del rilascio (scripts/vm/server), il gruppo legge.
[ -z "$(find . -maxdepth 0 -group limbas-stack 2>/dev/null)" ] || umask 027

conf="${BACKUP_CONF:-backup.conf}"
case "$conf" in */*) ;; *) conf="./$conf" ;; esac
# shellcheck disable=SC1090
[ ! -r "$conf" ] || . "$conf"

COMPOSE_FILE="${COMPOSE_FILE:-deploy/docker-compose.local.yml}"
BACKUP_DIR="${BACKUP_DIR:-backups}"
KEEP_DAYS="${KEEP_DAYS:-14}"
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }

if [ -n "${BACKUP_AGE_RECIPIENT:-}" ] && ! command -v age > /dev/null 2>&1; then
  echo "BACKUP_AGE_RECIPIENT è impostata ma manca il programma «age»: nessuna copia (mai in chiaro per sbaglio)." >&2; exit 1
fi

mkdir -p "$BACKUP_DIR"
base="$BACKUP_DIR/limbas-$(date -u +%Y%m%d-%H%M%S)"
out="$base.dump"
tmp="$out.partial"
# Se qualcosa va storto non restano file a metà, né il chiaro di una copia che doveva essere cifrata.
pulisci() {
  rm -f "$base".*partial "$base"-*.partial
  [ -z "${BACKUP_AGE_RECIPIENT:-}" ] || rm -f "$base".dump "$base"-*.tar
}
trap pulisci EXIT

# Chiude un file della copia: cifrato se c'è il destinatario. Il nome finale sta in $finale.
nuovi=()
chiudi() {
  finale="$1"
  if [ -n "${BACKUP_AGE_RECIPIENT:-}" ]; then
    age -r "$BACKUP_AGE_RECIPIENT" -o "$1.age.partial" "$1"
    mv "$1.age.partial" "$1.age"; rm -f "$1"; finale="$1.age"
  fi
  nuovi+=("$finale")
}

# Utente e database sono quelli del contenitore: stessi nomi del compose.
compose exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "$tmp"

# Una copia che non si legge non è una copia: si controlla subito che pg_restore la riconosca.
compose exec -T db pg_restore --list < "$tmp" > /dev/null
[ "$(wc -c < "$tmp")" -gt 1024 ] || { echo "Copia sospettamente piccola: scartata." >&2; exit 1; }

mv "$tmp" "$out"
chiudi "$out"
echo "Copia scritta: $finale ($(wc -c < "$finale") byte)"

# archivia <servizio> <cartella nel contenitore> <suffisso> <nome per i messaggi>
archivia() {
  local file="$base-$3.tar"
  if [ -n "$(compose ps -q --status running "$1" 2>/dev/null)" ]; then
    compose exec -T "$1" tar -C "$2" -cf - . > "$file.partial"
    tar -tf "$file.partial" > /dev/null
    mv "$file.partial" "$file"
    chiudi "$file"
    echo "$4: copiato in $finale ($(wc -c < "$finale") byte)"
  else
    echo "ATTENZIONE: il servizio $1 non è in funzione, $4 NON copiato." >&2
  fi
}
# Le voci, dopo il database: un file arrivato nel frattempo è in più, mai in meno.
archivia api /var/limbas/audio voci "Voci"
archivia api /var/limbas/avatars immagini "Immagini di profilo"
# Gli utenti dell'accesso, dove il servizio c'è.
[ -z "$(compose ps -q gate 2>/dev/null || true)" ] || archivia gate /dati accesso "Utenti dell'accesso"

# Si tolgono le copie che hanno compiuto KEEP_DAYS giorni (l'informativa dice 14): database, voci, immagini, utenti dell'accesso e file a metà.
# In minuti, con un'ora di margine: con un cron quotidiano la copia di 14 giorni fa se ne va oggi e non domani (`-mtime +14` ne terrebbe 15).
# L'ultimo archivio di voci e di immagini resta comunque: se questo giro non ne ha scritto uno nuovo (API ferma), è l'unica copia di quei file.
ultima() { { ls -1 "$BACKUP_DIR"/limbas-*"-$1.tar" "$BACKUP_DIR"/limbas-*"-$1.tar.age" 2>/dev/null || true; } | sed 's|.*/||' | sort | tail -n 1; }
find "$BACKUP_DIR" -maxdepth 1 -type f \( -name 'limbas-*.dump*' -o -name 'limbas-*.tar*' \) -mmin "+$((KEEP_DAYS * 1440 - 60))" \
  ! -name "$(ultima voci)" ! -name "$(ultima immagini)" -print -delete | sed 's/^/Tolta la vecchia: /'

if [ -n "${BACKUP_RSYNC:-}" ]; then
  [ -n "${BACKUP_AGE_RECIPIENT:-}" ] || echo "ATTENZIONE: la copia esce dal server NON cifrata (manca BACKUP_AGE_RECIPIENT)." >&2
  rsync -a --ignore-existing -e "${BACKUP_RSYNC_SSH:-ssh}" "${nuovi[@]}" "$BACKUP_RSYNC"
  echo "Copiata anche su $BACKUP_RSYNC"
fi
