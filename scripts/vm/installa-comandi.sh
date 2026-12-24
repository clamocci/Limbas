#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Mette i comandi limbas-* in ~/.local/bin (collegamenti a questi file: aggiornare il repository li aggiorna).
set -euo pipefail
QUI="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$HOME/.local/bin"
for f in "$QUI"/limbas-*; do ln -sf "$f" "$HOME/.local/bin/$(basename "$f")"; echo "✔ $(basename "$f")"; done

# I file con segreti e dati personali su questo computer: leggibili solo da chi li usa.
REPO="$(cd "$QUI/../.." && pwd)"
for f in "$REPO/scripts/.deploy.env" "$REPO/deploy/.env"; do [ ! -f "$f" ] || chmod 600 "$f"; done
for d in "${LIMBAS_BACKUP_DIR:-$HOME/Backup/limbas}" "$REPO/../Limbas-riservato" "$REPO/backups"; do [ ! -d "$d" ] || chmod -R go-rwx "$d"; done
