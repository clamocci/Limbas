#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Mette i comandi limbas-* in ~/.local/bin (collegamenti a questi file: aggiornare il repository li aggiorna).
set -euo pipefail
QUI="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$HOME/.local/bin"
for f in "$QUI"/limbas-*; do ln -sf "$f" "$HOME/.local/bin/$(basename "$f")"; echo "✔ $(basename "$f")"; done
