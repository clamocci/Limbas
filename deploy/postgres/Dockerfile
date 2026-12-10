# SPDX-License-Identifier: AGPL-3.0-or-later
# Il database con le estensioni di Limbas già dentro l'immagine (per Coolify: nessun file da montare dall'host).
FROM postgis/postgis:16-3.4
COPY deploy/postgres/init /docker-entrypoint-initdb.d
