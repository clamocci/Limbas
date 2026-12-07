# Cluster locale

Riproduce in locale la stessa disposizione che il progetto avrà in rete: un proxy davanti,
il sito pubblico e le API su nomi separati, il database e la posta come servizi a sé.

```bash
cp deploy/.env.example deploy/.env   # solo la prima volta
make up                              # infrastruttura
make up-app                          # tutto, quando il codice esiste
```

| Indirizzo | Che cos'è |
|---|---|
| `http://limbas.localhost` | sito pubblico |
| `http://api.limbas.localhost` | API pubbliche |
| `http://console.limbas.localhost` | console dei curatori |
| `http://db.limbas.localhost` | adminer, per guardare dentro il database |
| `http://mail.limbas.localhost` | mailpit, raccoglie tutta la posta in uscita |
| `localhost:15433` | Postgres, per gli strumenti da scrivania |

I nomi `*.localhost` li risolvono i browser da soli su 127.0.0.1: non serve toccare
`/etc/hosts` né installare certificati.

## Note

- **Porta 15433**, non 15432: quella è di un altro progetto e i due devono poter girare insieme.
- Le estensioni (`postgis`, `unaccent`, `pg_trgm`) e lo schema `limbas` si creano da soli
  alla prima creazione del volume. Per rifarle da zero: `make reset`.
- Finché `backend/` e `web/` sono vuoti, `make up-app` non ha niente da costruire e il proxy
  risponde con una pagina che lo dice invece di un errore.
- Le registrazioni vivono nel volume `audio`, mai nella cartella di build; si ascoltano solo attraverso l'API.
  In locale la pubblicazione è accesa (`Voices__Publish`), in produzione è spenta di default.
- `make reset` **cancella database e registrazioni**. È l'unico comando distruttivo.
