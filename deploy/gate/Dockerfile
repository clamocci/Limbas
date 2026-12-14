# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository (servono i caratteri del sito, web/public/fonts).
FROM node:26-alpine
WORKDIR /app
COPY deploy/gate/package.json deploy/gate/server.mjs deploy/gate/utenti.mjs ./
COPY deploy/gate/src src
COPY web/public/fonts fonts
# Il volume degli utenti: creato qui con il proprietario giusto, così un volume nuovo lo eredita.
RUN mkdir /dati && chown node:node /dati
ENV GATE_UTENTI=/dati/utenti.json GATE_FONT_DIR=/app/fonts GATE_PORT=8080 NODE_OPTIONS=--max-old-space-size=40
USER node
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=3s --retries=5 CMD wget -qO- http://127.0.0.1:8080/_accesso/salute >/dev/null || exit 1
CMD ["node", "server.mjs"]
