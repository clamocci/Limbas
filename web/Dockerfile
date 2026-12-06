# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository (il sito legge data/demo).
FROM node:24-alpine AS build
WORKDIR /repo
COPY data/demo data/demo
COPY web web
WORKDIR /repo/web
RUN npm ci && npm run build

FROM caddy:2-alpine
COPY --from=build /repo/web/dist /srv
COPY web/Caddyfile /etc/caddy/Caddyfile
EXPOSE 4321
