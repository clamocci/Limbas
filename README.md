# Limbas

Archivio e servizio di traduzione delle lingue di Sardegna: sardo (logudorese, campidanese,
nuorese), sassarese, gallurese, catalano di Alghero, tabarchino.

Il sito permette di cercare le parole, aggiungere come si dicono da sé (con il paese e, se si
vuole, la voce), raccogliere proverbi, modi di dire e frasi di tutti i giorni, e tradurre le
frasi dell'app Macondo. Ogni proposta passa da un curatore della lingua e ne resta la storia.
Il progetto non è ancora in rete.

Non ci sono ancora un'API pubblica stabile né un file da scaricare con tutto l'archivio: gli
indirizzi di lettura usati dal sito sono elencati nella pagina «Dati aperti».

## Struttura

```
backend/       API .NET: Api, Application, Domain, Infrastructure, Contracts, Tests
web/           sito (Astro): consultazione, contributi, revisione, amministrazione
e2e/           prove nel browser (Playwright)
data/seed/     comuni della Sardegna (ISTAT)
data/archivio/ elenco delle parole italiane da tradurre e forme da fonte scritta
data/demo/     le 38 frasi di prova per `make carica` (macondo-source.json)
deploy/        compose, configurazioni di esercizio, copie di sicurezza
docs/          documentazione di progetto
```

Le cartelle `console/` e `apps/` sono vuote: la revisione si fa dal sito e non ci sono app native.

## Sviluppo

```bash
cp deploy/.env.example deploy/.env
make up          # database, proxy, posta
make up-app      # anche API e sito
make             # elenco dei comandi
```

Il cluster locale e i suoi indirizzi sono descritti in [deploy/README.md](deploy/README.md),
la messa in rete in [deploy/PRODUZIONE.md](deploy/PRODUZIONE.md).

## Licenze

- **Software**: AGPL-3.0-or-later, vedi [LICENSE](LICENSE).
- **Corpus e registrazioni**: CC BY-SA 4.0 (licenza dichiarata, da confermare prima della messa
  in rete). Non copre le forme prese dallo standard ortografico del sassarese, di proprietà
  riservata: vedi [data/archivio/ATTRIBUZIONE.md](data/archivio/ATTRIBUZIONE.md).
- **Comuni e coordinate**: ISTAT, CC BY 4.0, vedi [data/seed/ATTRIBUZIONE.md](data/seed/ATTRIBUZIONE.md).
- **Caratteri**: SIL Open Font License, licenze in `web/public/fonts/`.
- **Contributi**: DCO, ogni commit va firmato con `git commit -s`.

Il codice è libero e resta libero: chi offre il servizio, anche modificato, è tenuto a
pubblicare le proprie modifiche.

## Documentazione

I piani di lavoro sono in [`docs/`](docs/).
