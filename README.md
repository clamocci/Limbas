# Limbas

**Limbas** è un archivio e un servizio di traduzione delle lingue di Sardegna: sardo (logudorese, campidanese, nuorese), sassarese, gallurese, catalano di Alghero e tabarchino.

Sul sito [limbas.app](https://limbas.app) si cercano le parole, si aggiunge come si dicono nel proprio paese (e, se si vuole, la propria voce), si raccolgono proverbi, modi di dire e frasi di tutti i giorni,
e si traducono le frasi dell'app [Macondo](https://macondoapp.eu). **Ogni proposta passa da un curatore della lingua** e di ogni cambiamento resta la storia. Il codice e i dati sono aperti:
chiunque può leggerli, usarli secondo le licenze qui sotto e contribuire.

## Provarlo in locale

Servono [Docker](https://docs.docker.com/get-docker/) con Compose, `make`, e, per lavorare sul codice, [.NET](https://dotnet.microsoft.com/) 10 e [Node.js](https://nodejs.org/) 24.

```bash
cp deploy/.env.example deploy/.env     # solo la prima volta: sono valori di sviluppo, nessun segreto vero
make up-app                            # database, posta finta, proxy, API e sito (la prima volta costruisce le immagini)
make                                   # l'elenco di tutti i comandi
```

Poi, nel browser, senza toccare `/etc/hosts`:

| Indirizzo | Che cos'è |
|---|---|
| `http://limbas.localhost` | il sito |
| `http://mail.limbas.localhost` | la posta in uscita (finta): qui arrivano i link di accesso |
| `http://db.limbas.localhost` | adminer, per guardare dentro il database |

Il database parte vuoto. Per avere qualcosa da guardare: `make parole` (l'elenco delle parole italiane da tradurre), poi `make forme-wikimedia` (forme da Wikimedia) e `make cultura`
(testi di pubblico dominio). Il cluster locale e i suoi comandi sono descritti in [deploy/README.md](deploy/README.md).
Il primo amministratore in locale è `admin@limbas.localhost`: si entra da «Entra» › «Password dimenticata?» e si legge il link nella posta finta.

## Struttura

```
backend/       API .NET (Api, Application, Domain, Infrastructure, Contracts) e le sue prove
web/           il sito (Astro): consultazione, contributi, revisione, amministrazione
e2e/           prove nel browser (Playwright), su un cluster loro (`make e2e`)
data/          i dati: elenco delle parole, forme da fonte scritta, testi di pubblico dominio, corsi, comuni
deploy/        compose, configurazioni di esercizio, copie di sicurezza, il servizio dell'accesso riservato
scripts/       il rilascio (`release-develop.sh`) e i comandi per un server proprio
docs/          documentazione
```

### Prove

```bash
dotnet test backend/Limbas.slnx            # backend (Testcontainers: serve Docker)
cd web && npm ci && npm test && npm run build
node --test deploy/gate/test/*.test.mjs    # il servizio dell'accesso
make e2e                                   # prove nel browser, sull'ambiente delle prove (mai sul cluster di sviluppo)
```

## Licenze

| Che cosa | Licenza |
|---|---|
| **Software** (backend, sito, script, configurazioni) | [AGPL-3.0-or-later](LICENSE). Chi offre il servizio, anche modificato, deve offrire a chi lo usa il sorgente della versione in esercizio |
| **Dati e testi** (`data/`, documentazione, ciò che scrivono le persone sul sito) | [CC BY-SA 4.0](LICENSES/CC-BY-SA-4.0.txt), salvo le eccezioni qui sotto. Le fonti di ogni elenco sono in [data/LICENSE.md](data/LICENSE.md) |
| **Forme e modi di dire dell'Istituto «Camillo Bellieni»** (sassarese) | **Non** CC BY-SA e **non sono in questo repository**: © Istituto di Studi e Ricerche «Camillo Bellieni», pubblicati sul sito con il suo permesso citando sempre la fonte. Chi ripubblica il sito deve chiedere il permesso all'Istituto |
| **Comuni e coordinate** (ISTAT) | CC BY 4.0 |
| **Dati di terzi** (Wikimedia, Morph-it!, FrequencyWords…) | le loro licenze, con fonte e attribuzione in [data/archivio/ATTRIBUZIONE.md](data/archivio/ATTRIBUZIONE.md) e [data/seed/ATTRIBUZIONE.md](data/seed/ATTRIBUZIONE.md) |
| **Caratteri** (Archivo, Bodoni Moda, IBM Plex Mono) | SIL Open Font License 1.1, accanto ai file in `web/public/fonts/` |
| **Nomi e loghi** (Limbas, Macondo) | **Esclusi** da AGPL e CC: tutti i diritti riservati. Non si possono usare per far credere che un altro sito o un'altra app siano i nostri |

Il repository segue la convenzione [REUSE](https://reuse.software/): [REUSE.toml](REUSE.toml) e i testi in [LICENSES/](LICENSES/).

## Contribuire

Il contributo più prezioso sono i dati veri: parole, forme del proprio paese, proverbi. Si possono proporre dal sito (passano da un curatore) o con una pull request sui file di `data/`.
Leggi [CONTRIBUTING.md](CONTRIBUTING.md): ci sono regole precise su **che fonti si possono usare** (mai testi protetti), su come citarle e su come firmare i commit (`git commit -s`).
Chi vuole fare il curatore di una lingua può candidarsi dal sito. Partecipando accetti il [Codice di condotta](CODE_OF_CONDUCT.md).

## Sicurezza

Hai trovato un difetto di sicurezza? **Non aprire una issue pubblica**: scrivi a `supporto@limbas.app` o usa le segnalazioni private di GitHub. Dettagli in [SECURITY.md](SECURITY.md).

## Messa in rete

Chi vuole far girare Limbas su un server proprio trova i passi in [deploy/PRODUZIONE.md](deploy/PRODUZIONE.md).
