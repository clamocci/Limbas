#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Scarica le due fonti libere in una cartella (predefinita: data/archivio/fonti, fuori da git).
set -euo pipefail
D="${1:-data/archivio/fonti}"
mkdir -p "$D"
# Frequenze delle forme, da OpenSubtitles 2018: contenuti CC BY-SA 4.0 (codice MIT).
curl -fsSL -o "$D/it_50k.txt" https://raw.githubusercontent.com/hermitdave/FrequencyWords/master/content/2018/it/it_50k.txt
# Morph-it! 0.4.8: forma → lemma e categoria. CC BY-SA 2.0 / LGPL.
curl -fsSL -o "$D/morph-it.tgz" "https://docs.sslmit.unibo.it/lib/exe/fetch.php?media=resources:morph-it.tgz"
tar xzf "$D/morph-it.tgz" -C "$D"
iconv -f ISO-8859-1 -t UTF-8 "$D/current_version/morph-it_048.txt" > "$D/morph-it.utf8.txt"
echo "Fonti in $D"
