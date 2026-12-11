# SPDX-License-Identifier: AGPL-3.0-or-later
# Parte comune dei comandi limbas-*: dove sta il repository, quale host SSH e quale cartella sulla VM.
# Si legge con `source`. L'host è la voce di ~/.ssh/config (predefinito: limbas-vm); si cambia con LIMBAS_SSH_HOST in scripts/.deploy.env.
QUI="$(cd "$(dirname "$(readlink "${BASH_SOURCE[1]}" || echo "${BASH_SOURCE[1]}")")" && pwd)"
REPO="$(cd "$QUI/../.." && pwd)"
# shellcheck disable=SC1091
[ -f "$REPO/scripts/.deploy.env" ] && source "$REPO/scripts/.deploy.env"
HOST="${LIMBAS_SSH_HOST:-limbas-vm}"
DIR="${LIMBAS_VM_DIR:-limbas}"      # relativa alla casa dell'utente sulla VM
vm() { ssh -o BatchMode=yes "$HOST" "$@"; }
dc() { vm "cd $DIR && docker compose $*"; }
