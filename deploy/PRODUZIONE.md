# Messa in rete

Cosa serve prima di cominciare (sono le decisioni **A4** e **A5** del piano):
un server Linux con Docker e almeno 2 GB di memoria, un dominio con il record DNS verso il server,
e un servizio che invia la posta (SMTP) per quel dominio.

> **L'immagine del database è solo amd64.** Un server ARM la esegue emulata: funziona, ma è lento.
> Usare un server x86.

## Prima volta

1. **DNS**: `limbas.example` e `www.limbas.example` puntano all'indirizzo del server. Le porte 80 e 443 sono aperte.
2. **Posta**: SPF e DKIM del dominio mittente configurati presso chi invia, altrimenti i link di accesso finiscono nello spam.
3. Sul server: `git clone` del repository, poi
   ```bash
   cp deploy/.env.production.example deploy/.env
   chmod 600 deploy/.env
   # compilare tutte le righe; la password del database: openssl rand -base64 32
   ```
4. Avvio (la prima volta costruisce le immagini, qualche minuto):
   ```bash
   docker compose -f deploy/docker-compose.prod.yml up -d --build
   ```
   Lo schema del database si crea da solo. Caddy ottiene il certificato al primo accesso: se `docker logs limbas-proxy`
   dice che non ci riesce, quasi sempre è il DNS o una porta chiusa.
5. Controlli: `https://limbas.example/api/health` risponde `{"status":"ok"}`; `http://` rimanda a `https://`.
6. **Primo accesso**: aprire `https://limbas.example/entra/`, scrivere `ADMIN_EMAIL`, aprire il link ricevuto.
   Poi, dalla pagina Amministrazione, nominare i curatori.
7. **Collegare Macondo**: creare il token di caricamento (si vede una volta sola, conservarlo):
   ```bash
   docker compose -f deploy/docker-compose.prod.yml exec -T api dotnet Limbas.Api.dll project-token macondo | grep '^lmb_'
   ```
   Rifarlo invalida il token precedente.

Verifiche da fare una volta, a mano, dal telefono: ricevere il link, entrare, proporre una frase, vederla in revisione.

## Backup

Copia giornaliera e prova di ripristino. Dal server, nella cartella del repository:

```bash
export COMPOSE_FILE=deploy/docker-compose.prod.yml BACKUP_DIR=/var/backups/limbas
deploy/backup/backup.sh                      # scrive limbas-AAAAMMGG-hhmmss.dump e -voci.tar, tiene 14 giorni
deploy/backup/restore-test.sh "$BACKUP_DIR"/limbas-….dump
```

`restore-test.sh` carica la copia in un database di prova, confronta le righe di ogni tabella con quello in uso e poi
toglie il database di prova: **non tocca mai quello vero**. Esce con errore se la copia è rotta o se le righe non coincidono: su un database che riceve scritture, provare con una copia appena fatta.
Controlla anche il `-voci.tar` che sta accanto alla copia: deve contenere il file di ogni voce in attesa o approvata.

Se il server ha IPv6 ma la rete Docker no, i visitatori IPv6 possono apparire tutti con lo stesso indirizzo e dividersi il limite di accessi: controllare con `docker logs limbas-api` dopo i primi accessi veri.

Per averla ogni notte alle 03:15 (`crontab -e`):

```
15 3 * * * cd /percorso/Limbas && COMPOSE_FILE=deploy/docker-compose.prod.yml BACKUP_DIR=/var/backups/limbas deploy/backup/backup.sh >> /var/log/limbas-backup.log 2>&1
```

- **Copiare le copie fuori dal server**: con `BACKUP_RSYNC=utente@altro-host:/percorso/` lo script le manda anche lì.
  Una copia solo sullo stesso disco non salva da un disco rotto.
- **Provare il ripristino ogni tanto** (una volta al mese, e subito dopo aver cambiato server): una copia mai ripristinata è un'ipotesi.
- Le **voci registrate** stanno nel volume `audio`, non nel database: `backup.sh` le copia accanto al dump
  (`limbas-…-voci.tar`) solo se l'API è in funzione. Una voce tolta o rifiutata resta nelle copie vecchie fino a quando
  scadono (14 giorni).
- Le **immagini di profilo** (facoltative) stanno nel volume `avatars`, anche questo fuori dal database e fuori da ogni cartella pubblica:
  `backup.sh` le copia in `limbas-…-immagini.tar`. Chi cancella l'account perde il file subito; nelle copie vecchie resta fino a 14 giorni.
- Le copie contengono email, frasi, voci e immagini degli utenti: cartella accessibile solo a chi amministra (`chmod 700`), mai in un posto pubblico.

### Ripristino vero (database perso)

```bash
docker compose -f deploy/docker-compose.prod.yml stop api
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'dropdb -U "$POSTGRES_USER" "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" -T template0 "$POSTGRES_DB"'
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --exit-on-error --no-owner' < "$BACKUP_DIR"/limbas-….dump
docker compose -f deploy/docker-compose.prod.yml start api
docker compose -f deploy/docker-compose.prod.yml exec -T api tar -C /var/limbas/audio -xf - < "$BACKUP_DIR"/limbas-…-voci.tar   # le voci
docker compose -f deploy/docker-compose.prod.yml exec -T api tar -C /var/limbas/avatars -xf - < "$BACKUP_DIR"/limbas-…-immagini.tar   # le immagini di profilo
```

Si cancella il database in uso: farlo solo dopo aver provato la copia con `restore-test.sh`.

## Aggiornare

```bash
git pull
docker compose -f deploy/docker-compose.prod.yml up -d --build
```

Le migration si applicano da sole all'avvio. **Prima di un aggiornamento che cambia lo schema fare una copia** (`backup.sh`).
Dopo il riavvio del server tutto riparte da solo (`restart: unless-stopped`); se l'API parte prima del database riprova la migration per circa un minuto.

## Voci registrate

- La pubblicazione è **spenta** (`VOICES_PUBLISH=false` in `deploy/.env`): si registrano e si rivedono, ma chi visita non le sente.
  Accenderla solo dopo aver confermato la licenza (CC BY-SA 4.0), il testo del consenso e l'informativa.
- Il server riscrive ogni voce in MP3 mono con `ffmpeg` (incluso nell'immagine dell'API): Safari registra in MP4/AAC,
  Chrome e Firefox in WebM/Opus, e l'MP3 lo leggono tutti. La riscrittura toglie anche i metadati.
- Il microfono chiede `https://`, e `Caddyfile.prod` lo consente solo al sito stesso (`Permissions-Policy`).
- **Qualcuno chiede di togliere la sua voce**: Amministrazione, scheda «Voci», cercare la parola o il paese, «Togli…» con il motivo.
  Il file si cancella subito; nelle copie di backup resta fino a quando scadono.

## Cose da sapere

- **Sicurezza dell'IP dei visitatori**: l'API si fida dell'IP dichiarato solo da Caddy (`Proxy__TrustedNetworks` è la rete
  fissa del compose, `172.28.0.0/24`). Se quella rete si scontra con un'altra del server, cambiarla in entrambi i punti
  del compose.
- **Cookie**: in produzione hanno `Secure` (l'ambiente è `Production`). Provare l'accesso solo via `https://`.
- **Limite di accessi**: 20 richieste l'ora per indirizzo IP (link e conferma insieme). Si cambia aggiungendo `RateLimits__AuthPerHour: "100"`
  fra le variabili dell'API nel compose, se un'associazione o una scuola accede da un'unica connessione.
- **Dati di prova**: il database di produzione parte vuoto (solo lingue e progetti). Le frasi di Macondo si caricano con
  `make carica` indicando il file vero, `FILE=…`, adattato all'indirizzo `https://…/api/v1/projects/macondo/source` e con il
  token del punto 7. **Mai senza `FILE`**: il predefinito è `data/demo/macondo-source.json`, che sono frasi di prova.
- **Elenco delle parole** (facoltativo, quando è chiarita la licenza di Morph-it!):
  ```bash
  docker cp data/archivio/lemmi-10000.tsv limbas-api:/tmp/parole.tsv
  docker compose -f deploy/docker-compose.prod.yml exec -T api dotnet Limbas.Api.dll load-words /tmp/parole.tsv
  ```
- **Forme Wikimedia** (facoltative, dopo l'elenco delle parole; CC BY-SA 4.0; solo Incubator, liste Swadesh e Wikizionario
  catalano, fonti in `data/archivio/ATTRIBUZIONE.md`):
  una lingua alla volta, con il codice uguale al nome del file (`src sro nuorese sdc sdn algherese tabarchino`):
  ```bash
  for l in src sro nuorese sdc sdn algherese tabarchino; do
    docker cp data/archivio/wikimedia/$l.tsv limbas-api:/tmp/wikimedia-$l.tsv
    docker compose -f deploy/docker-compose.prod.yml exec -T api dotnet Limbas.Api.dll load-forms /tmp/wikimedia-$l.tsv $l
  done
  ```
- **Mai il Wikizionario italiano** (anche via Kaikki): copia un dizionario protetto (verifica-licenze.md). `load-forms`
  rifiuta ogni file che lo cita, e con righe sue nel database l'API non parte, anche con `ALLOW_RESERVED_FORMS=true`;
  si tolgono con `exclude-reserved` (qui sotto).
- **Forme di proprietà riservata** (`data/archivio/sassarese-standard.tsv`, Istituto Bellieni): senza permesso scritto non
  vanno in rete, e **lo controlla l'API**. Nel database hanno `"License" = 'riservata'` (le Wikimedia `'CC BY-SA 4.0'`,
  ciò che scrivono le persone nessuna). In produzione:
  - `load-forms` sul volume risponde `reserved_not_allowed` e non carica niente;
  - se nel database ce ne sono di approvate o in attesa (per esempio un database copiato da un computer di sviluppo),
    **l'API non parte**. Si tolgono dalla pubblicazione con
    ```bash
    docker compose -f deploy/docker-compose.prod.yml run --rm api exclude-reserved
    ```
    Restano nel database come «tolte», con la loro storia (e quindi nelle copie di backup); rilanciando poi il ciclo qui
    sopra, le grafie uguali attestate da Wikimedia rientrano con la loro fonte. La strada più pulita resta partire da un
    database vuoto e non caricarle mai.
  - Lo stesso vale per i **modi di dire** del capitolo di fraseologia del volume (`make frasario`, solo in locale; il file
    dei testi sta fuori dal repository e non si copia sul server). Sono marcati `riservata`: `load-sayings` in produzione
    risponde `reserved_not_allowed`, con righe loro l'API non parte e `exclude-reserved` le toglie insieme alle forme.
    Finché ci sono, il sito e `/api/v1/phrases` ne dicono fonte e «proprietà riservata», mai CC BY-SA. Nel registro dei
    permessi dei libri non va scritto niente finché il permesso non arriva.
  - Solo con il permesso scritto: `ALLOW_RESERVED_FORMS=true` in `deploy/.env`.
  - Per contarle: `select count(*) from limbas.proposals where "License" = 'riservata' and "Status" in ('Approved','Pending');`
- **Posta**: con `SMTP_USE_TLS=true` si usa STARTTLS (porta 587); la porta 465 non è gestita. `false` manda in chiaro,
  password compresa: solo in locale.
- **Log**: i contenitori tengono al massimo 5 file da 10 MB ciascuno.
- **Mai** `make up-social` né il profilo `social-finto`, e mai `AUTH_*_AUTHORITY` per Google e Apple: l'API non parte.
- **Manca ancora** (L5, lo decidi tu): i testi veri di informativa (`/privacy/`) e regole di grafia (`/regole-sassarese/`),
  ora bozze con i punti `[DA COMPLETARE]`; il parere sulla licenza CC0 (A2).
