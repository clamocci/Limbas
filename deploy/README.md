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

## Note

- **Porta 15433**, non 15432: quella è di un altro progetto e i due devono poter girare insieme.
- Le estensioni (`postgis`, `unaccent`, `pg_trgm`) e lo schema `limbas` si creano da soli
  alla prima creazione del volume. Per rifarle da zero: `make reset`.
- Con la sola infrastruttura (`make up`) il proxy risponde con una pagina che dice che il servizio
  non è avviato, invece di un errore.
- Le registrazioni vivono nel volume `audio`, mai nella cartella di build; si ascoltano solo attraverso l'API.
  In locale la pubblicazione è accesa (`Voices__Publish`), in produzione è spenta di default.
- `make pulisci-prove` toglie gli account di prova (email `@esempio.it`, quelli degli E2E) e ciò che ne dipende,
  dopo una copia di sicurezza; con `PROVA=1` conta soltanto. Il lavoro è in `deploy/pulizia/pulisci-prove.sql`
  (una sola transazione: se le righe da conservare cambiano, si annulla da sola) e il comando toglie anche i file
  di voci e immagini rimasti senza riga. Un database che non sia `limbas_dev` è rifiutato.
- `make reset` **cancella database e registrazioni**. È il comando più distruttivo.
