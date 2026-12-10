#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Toglie dal database locale gli account di prova (email @esempio.it) e ciò che ne dipende, poi i file audio
# e le immagini di profilo rimasti senza riga. Il lavoro sul database è pulisci-prove.sql, da leggere prima.
#
#   make pulisci-prove              # copia di sicurezza, poi cancella
#   make pulisci-prove PROVA=1      # conta soltanto, non scrive niente
#
# Variabili (tutte facoltative):
#   PROVA=1          conta soltanto
#   SENZA_COPIA=1    salta `make backup` (lo usa la pulizia a fine E2E)
#   LIMBAS_DB        database: solo limbas_dev (predefinito) o limbas_copia_prova (la copia per provare lo script)
#   AUDIO_DIR, AVATAR_DIR   cartelle sul computer al posto di quelle del contenitore dell'API (per provarlo su una copia)
#   ORFANI_MINUTI    un file più recente di così non si tocca (predefinito 2: potrebbe essere un caricamento in corso)
set -euo pipefail
cd "$(dirname "$0")/../.."

COMPOSE_FILE="deploy/docker-compose.local.yml"
compose() { docker compose -f "$COMPOSE_FILE" "$@"; }
DB="${LIMBAS_DB:-limbas_dev}"
case "$DB" in limbas_dev|limbas_copia_prova) ;; *) echo "Rifiuto di partire: il database è $DB, non limbas_dev." >&2; exit 2 ;; esac
prova=off; [ -n "${PROVA:-}" ] && [ "${PROVA}" != "0" ] && prova=on
minuti="${ORFANI_MINUTI:-2}"

[ "$(compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $DB -At -c 'select current_database()'" | tr -d '\r')" = "$DB" ] \
  || { echo "Il database $DB non risponde: il cluster è acceso? (make up)" >&2; exit 2; }

if [ "$prova" = off ] && [ -z "${SENZA_COPIA:-}" ]; then
  echo "== Copia di sicurezza"
  [ "$DB" = limbas_dev ] || { echo "La copia di sicurezza è solo del database vero: usare SENZA_COPIA=1 sulla copia di prova." >&2; exit 2; }
  deploy/backup/backup.sh
fi

echo "== Database $DB (prova=$prova)"
compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $DB -X -q -v ON_ERROR_STOP=1 -v prova=$prova" < deploy/pulizia/pulisci-prove.sql

# ---------------------------------------------------------------- File rimasti senza riga
# Una cartella è quella del contenitore dell'API (volume) o, se data, una cartella del computer.
files() { # files <audio|avatars> <comando sh con $D = la cartella>
  local nome="$1" cmd="$2" dir
  if [ "$nome" = audio ]; then dir="${AUDIO_DIR:-}"; else dir="${AVATAR_DIR:-}"; fi
  if [ -n "$dir" ]; then D="$dir" sh -c "$cmd"
  else compose exec -T -e D="/var/limbas/$nome" api sh -c "$cmd"; fi
}
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT

# orfani <audio|avatars> <query dei nomi di file che hanno una riga>: scrive in $tmp/<nome>.orfani i file senza riga.
# Niente sostituzioni di comando: ogni passo ha il suo esito controllato, e un elenco che non si è potuto
# leggere interrompe tutto PRIMA che si cancelli un file (un elenco vuoto per errore farebbe passare per orfano ogni file).
orfani() {
  local nome="$1" query="$2"
  compose exec -T db sh -c "psql -U \"\$POSTGRES_USER\" -d $DB -X -At -v ON_ERROR_STOP=1" <<< "$query" > "$tmp/$nome.grezzo" \
    || { echo "ERRORE: non riesco a leggere dal database i file di $nome. Non è stato tolto nessun file." >&2; return 1; }
  tr -d '\r' < "$tmp/$nome.grezzo" | sort -u > "$tmp/$nome.righe"
  files "$nome" "cd \"\$D\" && find . -maxdepth 1 -type f -mmin +$minuti | sed 's|^\./||'" > "$tmp/$nome.grezzo2" \
    || { echo "ERRORE: non riesco a leggere la cartella dei file di $nome. Non è stato tolto nessun file." >&2; return 1; }
  tr -d '\r' < "$tmp/$nome.grezzo2" | sort -u > "$tmp/$nome.dischi"
  # Sui file di una cartella con righe in tabella ma nessuna sul disco (o viceversa) non c'è niente di strano: conta l'esito dei comandi.
  comm -13 "$tmp/$nome.righe" "$tmp/$nome.dischi" | { grep -E '^[A-Za-z0-9][A-Za-z0-9._-]*$' || true; } > "$tmp/$nome.orfani"
}

# Prima si calcolano tutti e due gli elenchi; solo dopo si cancella.
orfani audio 'select "FileName" from limbas.recordings where "FileName" is not null' || exit 1
orfani avatars 'select "AvatarFile" || '"'"'.jpg'"'"' from limbas.users where "AvatarFile" is not null' || exit 1
na="$(wc -l < "$tmp/audio.orfani" | tr -d ' ')"
ni="$(wc -l < "$tmp/avatars.orfani" | tr -d ' ')"
if [ "$prova" = on ]; then
  echo "== File senza riga (non toccati): voci $na, immagini $ni"
else
  [ "$na" -eq 0 ] || files audio 'while IFS= read -r f; do rm -f -- "$D/$f"; done' < "$tmp/audio.orfani"
  [ "$ni" -eq 0 ] || files avatars 'while IFS= read -r f; do rm -f -- "$D/$f"; done' < "$tmp/avatars.orfani"
  echo "== File senza riga tolti: voci $na, immagini $ni"
fi
