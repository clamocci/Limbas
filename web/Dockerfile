# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository. Le basi sono fissate per digest: le aggiorna Dependabot.
FROM --platform=$BUILDPLATFORM node:24-alpine@sha256:deb5d6677935319519001805859a80efb24b45a7e9e291f574809f3b938eba6f AS build
WORKDIR /repo
COPY web web
WORKDIR /repo/web
RUN npm ci && npm run build

# Caddy ricompilato con un Go e dipendenze aggiornate (versioni in deploy/caddy/build/go.mod), sull'architettura di chi costruisce.
FROM --platform=$BUILDPLATFORM golang:1.27-alpine@sha256:8a75a689dd0c842764e6df05ff6d8a06fd2c2824f3668352f747bef28e6b39fa AS caddy
ARG TARGETOS TARGETARCH
WORKDIR /src
COPY deploy/caddy/build/ .
RUN CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -ldflags="-s -w" -o /caddy .

FROM caddy:2-alpine@sha256:003a97808e781aa9f7e75cc2f43d34d461099031faf5e20faefb9f61126836f0
RUN apk upgrade --no-cache
COPY --from=caddy /caddy /usr/bin/caddy
COPY --from=build /repo/web/dist /srv
COPY web/Caddyfile /etc/caddy/Caddyfile
# Non serve root: ascolta sulla 4321 e non scrive niente che debba restare.
ENV XDG_DATA_HOME=/tmp/data XDG_CONFIG_HOME=/tmp/config
USER 1000
EXPOSE 4321
