# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository. Le basi sono fissate per digest: le aggiorna Dependabot.
# La costruzione gira sull'architettura di chi costruisce (il risultato è portabile): niente emulazione.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
COPY backend/ backend/
# Elenchi inclusi nell'API quando si costruisce (vedi Limbas.Application.csproj).
COPY data/seed/comuni-sardegna.tsv data/seed/
COPY data/archivio/esempi-significati.tsv data/archivio/
RUN dotnet publish backend/Limbas.Api/Limbas.Api.csproj -c Release -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:9dd98219c969bce690111b002347724bbcb903c4604ec3bd09b452ed640b816a
# ffmpeg riscrive ogni voce in MP3 (vedi AudioConverter) e ogni immagine di profilo in JPEG 256 px (vedi AvatarConverter).
# Le culture (ICU) e i fusi orari non stanno nell'immagine Alpine di base.
RUN apk upgrade --no-cache && apk add --no-cache ffmpeg icu-libs icu-data-full tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
# Le cartelle delle voci e delle immagini di profilo nascono nell'immagine con il proprietario giusto: il volume nuovo (o vuoto) lo eredita.
RUN mkdir -p /var/limbas/audio /var/limbas/avatars && chown $APP_UID /var/limbas/audio /var/limbas/avatars
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Limbas.Api.dll"]
