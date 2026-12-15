# Limbas — indicazioni per chi lavora nel repository (persone e strumenti automatici)

Per cos'è il progetto e come provarlo: [README.md](README.md). Per le regole di contribuzione (dati, commit firmati, pull request): [CONTRIBUTING.md](CONTRIBUTING.md). Sotto, solo le regole tecniche che non si indovinano.

## Regole tecniche

- **Segreti**: mai nel repository. I segreti veri stanno in `deploy/.env` (e sul server nel suo `.env`), in `scripts/.deploy.env` (rilascio, non versionato) o nelle variabili d'ambiente. I valori d'esempio sono finti e lo dicono.
  Niente indirizzi di server, host o percorsi del proprio computer nei file versionati.
- **Dati**: solo fonti con licenza libera scritta, ognuna con fonte, indirizzo e licenza; mai testi protetti (dizionari, libri, siti senza licenza). I dati dell'Istituto Bellieni non stanno nel repository e non se ne aggiungono (il file riservato vive in `../Limbas-riservato/`). Dettagli in CONTRIBUTING.md.
<!-- REUSE-IgnoreStart -->
- **Licenze**: i file di codice portano `SPDX-License-Identifier: AGPL-3.0-or-later` in testa; dati e testi sono coperti da `REUSE.toml` (CC BY-SA 4.0 e le eccezioni). Nomi e loghi sono esclusi (`LICENSES/LicenseRef-Marchi.txt`).
<!-- REUSE-IgnoreEnd -->
- **Commit**: firmati (`git commit -s`), in italiano, nel formato `tipo(ambito): cosa e perché`.
- **Statistiche**: contatore interno (`backend/Limbas.Api/Metrics/`), nessun servizio esterno e niente nel browser. Mai un indirizzo IP, un'impronta o la stringa del browser in tabelle o log; le dimensioni vengono da elenchi chiusi e il testo di una ricerca si mostra solo sopra la soglia di visitatori. Le soglie le applica il server.
- **Database**: lo schema è `limbas`; le migration (EF Core) partono all'avvio dell'API. L'API entra con il ruolo `limbas_app`, **non superutente**; l'amministratore (`POSTGRES_USER`) serve solo a estensioni, copie e `psql`.
  Dopo un ripristino da copia si rilancia `deploy/postgres/init/ruoli.psql` (`make ruoli` in locale). `make reset` cancella database e registrazioni: non usarlo senza chiedere.
- **Prove**: `dotnet test backend/Limbas.slnx`, `cd web && npm test && npm run build`, `node --test deploy/gate/test/*.test.mjs`. Gli E2E (`make e2e`) girano **solo** sull'ambiente delle prove (`deploy/docker-compose.prove.yml`, database `limbas_prove`),
  mai sul cluster di sviluppo: il `global-setup` rifiuta di partire altrove.
- **Rilascio**: `scripts/release-develop.sh` (o `limbas-rilascia`) fa i test prima di costruire; non si salta (`--skip-tests`) per rilasciare. Il server esegue l'immagine di uno **sha** preciso (`LIMBAS_TAG`), mai un tag mobile
  (`deploy/PRODUZIONE.md`, «Rilascio per sha»). Il token con cui si carica su GHCR ha il solo permesso `write:packages` e sta solo sul computer di chi rilascia.
- **Sito dietro l'accesso riservato** (`deploy/gate`, `LIMBAS_ACCESSO=riservato`) o aperto (`aperto`): le protezioni del proxy valgono in entrambi i casi.
- **Motori di ricerca**: gli elenchi di ciò che si fa trovare vanno tenuti aggiornati. Una pagina nuova si classifica in `web/src/lib/seo.ts` (pubblica, per voce, privata o bozza; se privata anche in `deploy/caddy/riservato.caddy`), e un test lo controlla.
  Le parole le elenca il server (`/sitemap-parole.xml`); un tipo di contenuto nuovo con un indirizzo per voce va aggiunto lì apposta.
