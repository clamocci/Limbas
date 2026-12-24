# Cluster locale

Riproduce in locale la stessa disposizione che il progetto avrà in rete: un proxy davanti,
il sito pubblico e l'API, il database e la posta come servizi a sé.

```bash
cp deploy/.env.example deploy/.env   # solo la prima volta
make up                              # infrastruttura
make up-app                          # tutto, applicazioni comprese
```

| Indirizzo | Che cos'è |
|---|---|
| `http://limbas.localhost` | sito pubblico |
| `http://api.limbas.localhost` | l'API (il sito la chiama su `/api`) |
| `http://db.limbas.localhost` | adminer, per guardare dentro il database |
| `http://mail.limbas.localhost` | mailpit, raccoglie tutta la posta in uscita |
| `localhost:15433` | Postgres, per gli strumenti da scrivania |

I nomi `*.localhost` li risolvono i browser da soli su 127.0.0.1: non serve toccare
`/etc/hosts` né installare certificati.

## L'ambiente delle prove (E2E)

Le prove nel browser non girano mai sul cluster di sviluppo: hanno un cluster loro, `deploy/docker-compose.prove.yml`
(progetto compose `limbas-prove`), con database `limbas_prove`, cartelle dei file (voci, immagini) e posta propri, e un
indirizzo proprio, `http://prove.limbas.localhost:8090` (anche `mail.`, `api.` e `accesso.prove.limbas.localhost:8090`: il doppio
locale di Macondo è sempre acceso lì, con chiavi finte). Nessun file lo legge da `deploy/.env`: nomi, porte e
password sono scritti, così una variabile di sviluppo non lo punta a `limbas_dev`.

```bash
make e2e          # lo ricrea da zero (database nuovo, volumi nuovi), carica i dati che servono ai test e lancia Playwright
make prove-su     # solo ricrearlo
make prove-giu    # fermarlo e buttare i suoi dati
make token AMBIENTE=prove    # i comandi che caricano dati (token, parole, forme, corso, carica, frasario) agiscono su quello scelto
```

Il sito delle prove sta **dietro l'accesso riservato** (`deploy/gate`), come in esercizio (`docker-compose.vm.yml`): il proxy usa le stesse regole
(`deploy/caddy/riservato.caddy`). Il `global-setup` crea l'utente `e2e`, fa l'accesso e scrive il cookie in `e2e/.gate-stato.json` (fuori da git), da cui partono tutti i
contesti del browser; `e2e/tests/gate.spec.ts` prova il gate stesso (senza credenziali, errori, limite, utente tolto, eccezioni, IP). Un test che esce da Limbas
azzerando i cookie usa `esciDaLimbas` (`e2e/helpers.ts`), che lascia il cookie dell'accesso. `GET /__e2e/eco` (solo prove) rimanda le intestazioni che l'API riceverebbe;
la rete `limbas-prove-davanti` (10.213.78.0/24) fa le veci di quella del Caddy di esercizio per provare l'IP del visitatore.

Il `global-setup` degli E2E rifiuta di partire se `LIMBAS_URL`, `LIMBAS_MAIL`, `LIMBAS_DB_CONTAINER`, `POSTGRES_DB` o `AMBIENTE`
puntano altrove (il sito vero, `limbas_dev`, il contenitore di sviluppo) e controlla che il database interrogato sia `limbas_prove`.
Con `LIMBAS_PROVE_RIUSA=1` non lo ricrea (per rilanciare un solo test mentre lo si scrive). I limiti sugli accessi restano
quelli di sviluppo (`RateLimits__AuthPerHour` e `RateLimits__LoginPerHour`, mille all'ora). I modi di dire e i proverbi delle prove sono inventati
(`e2e/fixtures/frasario-prove.tsv`, segnati [ESEMPIO]): il frasario vero sta fuori dal repository.

## Note

- **Porta 15433**, non 15432: quella è di un altro progetto e i due devono poter girare insieme.
- Le estensioni (`unaccent`, `pg_trgm`) e lo schema `limbas` si creano da soli
  alla prima creazione del volume. Per rifarle da zero: `make reset`. Un volume nato con l'immagine di prima (con PostGIS) si converte
  da sé al primo avvio (PRODUZIONE.md, «Aggiornare il database»).
- Con la sola infrastruttura (`make up`) il proxy risponde con una pagina che dice che il servizio
  non è avviato, invece di un errore.
- Le registrazioni vivono nel volume `audio`, mai nella cartella di build; si ascoltano solo attraverso l'API.
  In locale la pubblicazione è accesa (`Voices__Publish`), in produzione è spenta di default.
- `make pulisci-prove` (sul database di sviluppo; gli E2E non ne hanno più bisogno) toglie gli account di prova (email `@esempio.it`, quelli degli E2E) e ciò che ne dipende,
  dopo una copia di sicurezza; con `PROVA=1` conta soltanto. Il lavoro è in `deploy/pulizia/pulisci-prove.sql`
  (una sola transazione: se le righe da conservare cambiano, si annulla da sola) e il comando toglie anche i file
  di voci e immagini rimasti senza riga. Un database che non sia `limbas_dev` è rifiutato.
- `make reset` **cancella database e registrazioni**. È il comando più distruttivo.
