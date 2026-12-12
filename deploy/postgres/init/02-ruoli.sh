#!/bin/sh
# SPDX-License-Identifier: AGPL-3.0-or-later
# Alla creazione del volume, dopo le estensioni: crea il ruolo dell'API (non superutente). Vedi ruoli.psql.
set -eu
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" -f /docker-entrypoint-initdb.d/ruoli.psql
