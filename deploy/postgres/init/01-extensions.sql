-- SPDX-License-Identifier: AGPL-3.0-or-later
-- Estensioni richieste dal progetto. Eseguito una sola volta, alla creazione del volume.
CREATE EXTENSION IF NOT EXISTS postgis;      -- interrogazioni geografiche per l'Atlante
CREATE EXTENSION IF NOT EXISTS unaccent;     -- ricerca senza accenti
CREATE EXTENSION IF NOT EXISTS pg_trgm;      -- somiglianza, tolleranza agli errori di battitura
CREATE EXTENSION IF NOT EXISTS "uuid-ossp";

-- Schema dedicato: mai public.
CREATE SCHEMA IF NOT EXISTS limbas;

-- Configurazione di ricerca italiana senza accenti, usata dalla ricerca del lessico.
CREATE TEXT SEARCH CONFIGURATION limbas_it (COPY = italian);
ALTER TEXT SEARCH CONFIGURATION limbas_it
  ALTER MAPPING FOR hword, hword_part, word WITH unaccent, italian_stem;
