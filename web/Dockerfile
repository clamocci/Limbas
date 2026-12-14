# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository.
FROM node:26-alpine AS build
WORKDIR /repo
COPY web web
WORKDIR /repo/web
RUN npm ci && npm run build

FROM caddy:2-alpine
COPY --from=build /repo/web/dist /srv
COPY web/Caddyfile /etc/caddy/Caddyfile
EXPOSE 4321
