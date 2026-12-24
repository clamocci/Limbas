# SPDX-License-Identifier: AGPL-3.0-or-later
# Il database con le estensioni di Limbas già dentro l'immagine (nessun file da montare dall'host). La base è fissata per digest: la aggiorna Dependabot.
FROM postgres:16-alpine@sha256:e7642ac3e515e24afb33f63eb6a21f3326e4c0ae6110129f5ef206ee48502c93
# Pacchetti di sistema aggiornati; `gosu` (un binario Go) si sostituisce con `su-exec`, che ha la stessa sintassi.
# Due passi distinti: così la rimozione resta scritta nello strato, e anche chi scansiona l'immagine non vede più il vecchio binario.
RUN apk upgrade --no-cache && apk add --no-cache su-exec && rm /usr/local/bin/gosu
RUN ln -s /sbin/su-exec /usr/local/bin/gosu
# Un volume nuovo nasce con le regole di ordinamento ICU (musl non ha le regole linguistiche della libc).
ENV POSTGRES_INITDB_ARGS="--locale-provider=icu --icu-locale=und"
COPY --chmod=755 deploy/postgres/comandi/ /usr/local/bin/
COPY deploy/postgres/init /docker-entrypoint-initdb.d
ENTRYPOINT ["limbas-entrypoint"]
CMD ["postgres"]
