# SPDX-License-Identifier: AGPL-3.0-or-later
# Contesto di build: la radice del repository.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/ backend/
# Elenchi inclusi nell'API quando si costruisce (vedi Limbas.Application.csproj).
COPY data/seed/comuni-sardegna.tsv data/seed/
COPY data/archivio/esempi-significati.tsv data/archivio/
RUN dotnet publish backend/Limbas.Api/Limbas.Api.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:11.0
# ffmpeg riscrive ogni voce in MP3 (vedi AudioConverter) e ogni immagine di profilo in JPEG 256 px (vedi AvatarConverter).
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg && rm -rf /var/lib/apt/lists/*
# Le cartelle delle voci e delle immagini di profilo nascono nell'immagine con il proprietario giusto: il volume nuovo (o vuoto) lo eredita.
RUN mkdir -p /var/limbas/audio /var/limbas/avatars && chown $APP_UID /var/limbas/audio /var/limbas/avatars
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Limbas.Api.dll"]
