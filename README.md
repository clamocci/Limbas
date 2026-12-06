# Limbas

Archivio e servizio di traduzione delle cinque lingue di Sardegna: sardo con le sue
varietà, sassarese, gallurese, catalano di Alghero, tabarchino.

Ogni voce porta la forma scritta, la registrazione di chi la pronuncia, il comune di
provenienza e la storia delle sue revisioni. L'archivio è consultabile da chiunque e
interrogabile da qualunque applicazione, senza chiave e senza registrazione.

## Struttura

```
backend/    API .NET — Api, Application, Domain, Infrastructure, Contracts, Tests
web/        sito pubblico (Astro) — ricerca, scheda, Atlante, dati aperti
console/    console dei curatori — coda di revisione, trascrizione, approvazione
apps/       app native: android (Kotlin/Compose), ios (Swift/SwiftUI)
data/seed/  lingue, varietà, comuni ISTAT
data/demo/  dati e registrazioni della dimostrazione
deploy/     compose, configurazioni di esercizio
docs/       documentazione di progetto
```

## Sviluppo

```bash
cp deploy/.env.example deploy/.env
make up          # database, proxy, posta
make             # elenco dei comandi
```

Il cluster locale e i suoi indirizzi sono descritti in [deploy/README.md](deploy/README.md).

## Licenze

- **Software**: AGPL-3.0-or-later — vedi [LICENSE](LICENSE).
- **Corpus e registrazioni**: CC BY-SA 4.0.
- **Contributi**: DCO — ogni commit va firmato con `git commit -s`.

Il codice è libero e resta libero: chi offre il servizio, anche modificato, è tenuto a
pubblicare le proprie modifiche.

## Documentazione

Analisi funzionale, dossier di presentazione e piano di sviluppo sono in
`/home/claudio/Documenti/Limbas` e `/home/claudio/Documenti/Traduttore`.
