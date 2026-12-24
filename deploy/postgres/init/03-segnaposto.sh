#!/bin/sh
# SPDX-License-Identifier: AGPL-3.0-or-later
# Un volume nuovo nasce già con le regole di questa immagine: il segnaposto evita a limbas-migra di occuparsene (vedi limbas-entrypoint).
touch "$PGDATA/limbas-convertito"
