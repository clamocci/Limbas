# Messa in rete

Due modi di far girare Limbas su un server tuo, entrambi con Docker:

- **Un server con le immagini già pronte** (`deploy/docker-compose.vm.yml`): le immagini si costruiscono sul tuo computer, si caricano su GHCR e il server le scarica; non costruisce niente.
  È la strada consigliata, e quella dei comandi `limbas-*` (`scripts/vm/`). Qui sotto, «Su un server con le immagini da GHCR».
- **Un server che costruisce da sé** (`deploy/docker-compose.prod.yml`): più semplice, senza GHCR, ma la costruzione pesa sul server. Più sotto, «Su un server proprio che costruisce le immagini da sé».

In entrambi, l'API entra nel database con un ruolo che **non** è il superutente di PostgreSQL (sezione «Il ruolo dell'API»), e il server esegue sempre l'immagine
di uno sha preciso (sezione «Rilascio per sha»). Il dominio d'esempio è `limbas.example`: sostituirlo con il tuo.

## Su un server con le immagini da GHCR

Come è fatto: cinque contenitori (database, API, sito, **gate** e **proxy**) più un Caddy davanti (`tls`), l'unico con le porte 80 e 443, che prende il certificato
Let's Encrypt e passa al `proxy`. Il `proxy` ascolta solo in HTTP dentro la rete del compose e non pubblica porte. Ogni contenitore ha un tetto di memoria e di CPU.
Con `LIMBAS_ACCESSO=riservato` (il predefinito) **tutto il sito sta dietro una pagina «Entra»** (nome utente e password, il servizio `gate`) riservata alle persone che scegli tu: non è
l'account di Limbas, quello resta quello con username e password. Solo tre cose sono aperte senza accesso: `PUT /api/v1/projects/<progetto>/source` (ha il suo token),
`GET /api/v1/catalogs/…` e `GET /api/health`. Con `LIMBAS_ACCESSO=aperto` il sito è pubblico, con le stesse protezioni del proxy, e si fa trovare dai motori di ricerca (sezione «Motori di ricerca»).

Dove si scrive: `[Mac]` sul tuo computer, `[VM]` collegato al server (ssh). Sul server il compose sta in `~/limbas`; `docker compose …` si lancia da lì
(`limbas-connetti-vm` apre la sessione). Nei comandi `$GATE` è il servizio `gate`, `$API` il servizio `api`: con Compose basta `docker compose exec gate …`.

### 0. Controlli prima di cominciare ([VM], solo lettura)

```bash
free -h                      # RAM libera: ne servono ~1,8 GB per Limbas (la costruzione delle immagini non avviene sul server)
df -h /                      # disco: almeno 10 GB liberi
docker network ls -q | xargs docker network inspect --format '{{range .IPAM.Config}}{{.Subnet}} {{end}}' | tr ' ' '\n' | sort -u     # le sottoreti già usate
```
La sottorete di Limbas (`LIMBAS_SUBNET`, predefinita `10.213.80.0/24`) **non deve comparire in quell'elenco**: se compare, scriverne un'altra nel `.env` (`10.213.81.0/24`, …).

### 1. DNS

Record A del dominio (e di `www`) → l'indirizzo del server, nessun IPv6, porte 80 e 443 aperte. Controllo: `dig +short limbas.example` deve dare l'indirizzo del server (può servire un'ora).
Il certificato non si può ottenere prima.

### 2. La posta

Limbas manda per email il link con cui le persone entrano. Serve un servizio SMTP per il dominio mittente, con SPF e DKIM a posto (altrimenti i link finiscono nello spam).
Esempio con Resend (un account proprio di Limbas, il mittente su un dominio verificato):

1. **[Resend]** Domains › Add Domain › il tuo dominio, poi i record DNS che mostra (DKIM, SPF) **esattamente come mostrati**, e «Verify DNS Records»: finché non è *Verified* non si invia.
2. **[Resend]** API Keys › Create API Key, permesso **Sending access**, per quel dominio. La chiave si vede **una volta sola**: in un gestore di password.
3. Le variabili del `.env` del server (`limbas-config NOME`, che chiede il valore senza mostrarlo):

| Variabile | Valore |
|---|---|
| `SMTP_HOST` | `smtp.resend.com` |
| `SMTP_PORT` / `SMTP_USE_TLS` | `587` / `true` (STARTTLS; la 465 non è gestita) |
| `SMTP_USER` | `resend` (la parola, non un nome) |
| `SMTP_PASSWORD` | la chiave API |
| `SMTP_FROM` | `Limbas <accesso@limbas.example>` |

4. **Prova [Mac]**, con la chiave che non resta nella cronologia del terminale:
```bash
read -s KEY          # incolla la chiave e premi Invio: non si vede niente
curl --ssl-reqd --url 'smtp://smtp.resend.com:587' --user "resend:$KEY" --mail-from accesso@limbas.example --mail-rcpt TU@ESEMPIO.IT \
  -T <(printf 'From: Limbas <accesso@limbas.example>\nTo: TU@ESEMPIO.IT\nSubject: prova\n\nprova\n')
unset KEY
```
Si vede: nessun errore e l'email nella posta in arrivo (controlla anche lo spam). `Authentication failed` = chiave sbagliata; `domain is not verified` = la verifica del punto 1 non è finita.
`ADMIN_EMAIL` è un indirizzo **personale** e diverso dal mittente. Controllare i tetti di invio del piano scelto (un messaggio per accesso).

### 3. Accesso al server

**[Mac]** una voce `limbas-vm` in `~/.ssh/config` (indirizzo, utente e chiave stanno lì, mai nel repository), poi `scripts/vm/installa-comandi.sh` mette i comandi `limbas-*` in `~/.local/bin`
(elenco in `scripts/vm/README.md`). Il server ha solo Docker con il plugin Compose.

### 4. Preparare il server

**[Mac]** `limbas-prepara` (una volta): copia il compose e lo script di copia sul server e crea `~/limbas/.env` con le password generate **sul server** (`POSTGRES_PASSWORD`, `LIMBAS_APP_PASSWORD`, `GATE_SECRET`: non passano mai da qui).
Poi i valori che mancano, uno per uno, senza che il segreto resti nella cronologia:

```bash
limbas-config LIMBAS_DOMAIN        # il dominio, senza https://
limbas-config LIMBAS_IMAGES        # dove stanno le immagini: ghcr.io/<proprietario>, minuscolo
limbas-config ADMIN_EMAIL          # il tuo indirizzo personale
limbas-config SMTP_HOST ; limbas-config SMTP_USER ; limbas-config SMTP_PASSWORD ; limbas-config SMTP_FROM
```
Rispondere **no** a «Applico subito?» finché non c'è un rilascio (`LIMBAS_TAG` lo scrive il rilascio). Le altre variabili (limiti, `AUTH_*`) hanno già un valore adatto: modello commentato in `deploy/.env.vm.example`.
**`VOICES_PUBLISH` resta `false`** finché non si decide (sezione «Voci registrate»); **`ALLOW_RESERVED_FORMS`** vale `true` nel modello solo perché c'è il permesso dell'Istituto Bellieni (sezione «Cose da sapere»): senza il permesso, `false`. I segreti non si scrivono in nessun file del repository né in chat.

### 5. Le immagini, dal tuo computer

Le immagini **non si costruiscono sul server**: si costruiscono sul tuo computer e si caricano su GHCR con `scripts/release-develop.sh`.

1. **[Mac]** `cp scripts/.deploy.env.example scripts/.deploy.env` (copiare, non rinominare) e compilarlo, **ogni valore fra apici singoli**; `chmod 600`. Il file non si versiona. Servono:
   - `GHCR_TOKEN`: GitHub › Settings › Developer settings › Personal access tokens (classic), **solo** `write:packages`, con una scadenza. Sta solo su questo computer;
   - `LIMBAS_SSH_HOST`: `limbas-vm` (la voce del punto 3);
   - facoltativi: `GHCR_OWNER` (se non è quello di `origin`), `LIMBAS_BACKUP_CMD` (`limbas-backup`), `LIMBAS_HEALTH_URL` (`https://limbas.example/api/health`).
2. **[Mac]** la prima volta soltanto le immagini, senza deploy: `scripts/release-develop.sh --build-only`. Si vede: cinque immagini `limbas-api`, `-web`, `-gate`, `-db`, `-proxy` sotto il tuo nome su GitHub › Packages.
   Su un Mac ARM la costruzione per x86 è lenta (15–30 minuti la prima volta).
3. **[GitHub]** ogni pacchetto › Package settings › Change visibility › **Public**: il codice è libero e le immagini contengono solo codice e l'elenco dei comuni, così il server le scarica senza credenziali.
   Se preferisci tenerle private: **[VM]** `docker login ghcr.io -u NOME` con un token che ha il **solo** `read:packages`, mai quello che scrive.

### 6. Primo rilascio

**[Mac]** `limbas-rilascia` (test, immagini, copia di sicurezza se `LIMBAS_BACKUP_CMD` c'è, poi l'aggiornamento del server con lo sha scritto in `LIMBAS_TAG`). La prima volta il server scarica le cinque immagini (circa 1 GB).
Se si ferma con `pull access denied` / `manifest unknown`: l'immagine non c'è o il pacchetto non è pubblico (punto 5); con un errore di rete («Pool overlaps»): sottorete già usata, cambiare `LIMBAS_SUBNET`.

### 7. Controlli

```bash
limbas-stato                                                       # [Mac] contenitori, memoria, disco, risposta del sito
curl -s https://limbas.example/api/health                          # {"status":"ok"}  (senza accesso: è una delle tre eccezioni)
curl -sI https://limbas.example/ | head -5                         # con l'accesso riservato: 303 e «location: /_accesso/entra?next=%2F»
curl -s https://limbas.example/robots.txt                          # riservato: «Disallow: /»; aperto: solo le pagine private e la riga «Sitemap:»
curl -s -o /dev/null -w '%{http_code}\n' https://limbas.example/api/v1/home      # 401 con l'accesso riservato
curl -vI https://limbas.example/ 2>&1 | grep -iE 'issuer|subject:' # certificato Let's Encrypt per il dominio
```
Se il certificato non arriva: `limbas-log tls` (quasi sempre DNS o porta chiusa). `502` dal proxy: `limbas-log proxy`. `{"status":"ok"}` assente: `limbas-log api`
(la migration del database parte da sola; per circa un minuto riprova se il database non c'è ancora).

### Motori di ricerca

Il proxy decide con due variabili: il sito si fa trovare **solo** con `LIMBAS_ACCESSO=aperto` **e** `LIMBAS_INDICIZZA=true`. In `docker-compose.vm.yml` la seconda è `true` se nel `.env`
non c'è (il rilascio non tocca il `.env`); in locale e nelle prove non è impostata. Dietro l'accesso riservato non si indicizza mai.
Questo interruttore è solo del proxy con il gate (`riservato.caddy`): la via che costruisce le immagini sul server (`docker-compose.prod.yml`, `Caddyfile.prod`) non ne ha, e lì, come prima, niente ferma i motori di ricerca.

- **Accesa**: `robots.txt` vieta solo le pagine private e indica le due sitemap; `X-Robots-Tag: noindex` resta su API, gate e pagine private.
  - `/sitemap.xml` (dal sito) elenca le pagine con un indirizzo fisso.
  - `/sitemap-parole.xml` (dall'API, attraverso il proxy) elenca le pagine delle parole (`/parola/?p=…` e `?s=…`) che hanno almeno una forma approvata, con lo stesso indirizzo del loro `canonical`.
    Si tiene in memoria un'ora (una parola appena approvata o tolta di solito la rifà subito), non ha il tetto delle letture pubbliche e non dice `lastmod`. Oltre 50.000 indirizzi diventa da sola un indice (`?pagina=1`, `?pagina=2`…).
  - Le altre voci (frasi, modi di dire, «Cultura») si raggiungono dai collegamenti.
- **Spenta**: `robots.txt` vieta tutto, ogni risposta ha `X-Robots-Tag: noindex, nofollow`, le due sitemap rispondono 404 (anche `/api/sitemap-parole.xml`).
- **Spegnere**: `[Mac]` `limbas-config LIMBAS_INDICIZZA`, valore `false`, e applicare (ricrea il `proxy`). Ciò che un motore ha già preso sparisce solo quando ripassa: per toglierlo in fretta serve la richiesta di rimozione dai suoi strumenti.
- L'indirizzo scritto nelle sitemap, in `canonical` e `robots.txt` è `https://limbas.app` (`web/astro.config.mjs`, `deploy/caddy/riservato.caddy` e `SitemapEndpoints.Site` nell'API): chi usa un altro dominio li cambia, o tiene l'indicizzazione spenta.
- Una pagina nuova va in uno degli elenchi di `web/src/lib/seo.ts` (le private anche in `riservato.caddy`): lo controlla `npm test`.

### 8. Gli utenti dell'accesso ([VM])

Le persone che possono aprire il sito (solo con `LIMBAS_ACCESSO=riservato`). La password si digita (due volte, senza che si veda) oppure si lascia generare e si legge una volta sola:
```bash
cd ~/limbas
docker compose exec -it -u node gate node utenti.mjs aggiungi maria            # chiede la password due volte
docker compose exec    -u node gate node utenti.mjs aggiungi giovanni --genera # la stampa una volta sola: passarla alla persona
docker compose exec    -u node gate node utenti.mjs elenca                     # nome, ruolo (pieno o lettura), data
docker compose exec -it -u node gate node utenti.mjs cambia maria              # le sessioni aperte di Maria finiscono
docker compose exec    -u node gate node utenti.mjs aggiungi ospite --genera --solo-lettura   # un utente che può solo guardare
docker compose exec    -u node gate node utenti.mjs ruolo ospite pieno         # oppure lettura: vale entro un secondo, senza far uscire chi è dentro
docker compose exec    -u node gate node utenti.mjs togli maria                # perde la sessione entro un secondo
```
**Sempre `-u node`**: il file degli utenti è di quell'utente, e senza il gate non lo legge. Nomi in minuscolo (lettere, cifre, `.`, `-`, `_`).
**Due ruoli.** `pieno` (il predefinito) è l'accesso di sempre: chi entra può poi aprire `/entra/`, avere un account Limbas e proporre. `lettura` è per chi deve solo guardare (una password da dare a molti,
per esempio): il proxy risponde `403 {"error":"read_only"}` a ogni richiesta che non sia GET, HEAD o OPTIONS e a ogni `/api/v1/auth/…` (anche in GET: `…/macondo/start` avvia un accesso) tranne l'elenco dei provider;
le pagine, le ricerche e i cataloghi si leggono come prima, e in cima al sito compare una fascia che dice «sola lettura», senza «Contribuisci» né «Entra». Il ruolo si legge dal file a ogni verifica, mai dal cookie:
`ruolo` lo cambia subito per le sessioni già aperte, `togli` e `cambia` le chiudono. **Limite**: una password condivisa si cambia per tutti: l'utente in sola lettura vale per un gruppo che si fida, non per il pubblico.
Il blocco è del proxy, la fascia è solo cortesia (un cookie `limbas_lettura`, non segreto).
Si vede: «Utente aggiunto: maria». Provare da una finestra privata. Cinque errori in dieci minuti fermano quell'indirizzo per un po' (anche con la password giusta). Gli utenti stanno nel volume `limbas_gate_dati` e `limbas-backup` li copia.

### 9. Primo ingresso e curatori

Entrati dall'accesso, aprire `https://limbas.example/entra/`, scegliere «Password dimenticata?», scrivere `ADMIN_EMAIL`, aprire il link che arriva (vale 30 minuti, una volta sola) e scegliere la password:
l'amministratore nasce senza (l'account c'è già, confermato). Poi entrare con l'email e quella password. Poi **Amministrazione** › nominare i curatori delle lingue. I curatori e i collaboratori si registrano da «Entra» › «Registrati»
(email, username, password; l'email si conferma una volta sola), **e con l'accesso riservato devono anche avere un utente dell'accesso** (punto 8), altrimenti non aprono il sito.
Se il link non arriva: spam; poi `limbas-log api` e cercare `smtp`.

### 10. Il token di Macondo

```bash
cd ~/limbas && docker compose exec -T api dotnet Limbas.Api.dll project-token macondo | grep '^lmb_'      # [VM] si vede una volta sola: salvarlo in un gestore di password
```
Rifarlo invalida il precedente.

### 11. Caricare i dati ([VM], dentro il contenitore dell'API)

Il database nasce **vuoto**. Mai una copia di un database di sviluppo (account di prova e forme riservate). Prima portare i file sul server (`[Mac]`, solo queste cartelle):
```bash
rsync -av data/cultura data/archivio/wikimedia limbas-vm:limbas-dati/
```
- **Cultura**:
  ```bash
  cd ~/limbas && docker compose cp ~/limbas-dati/cultura api:/tmp/cultura && docker compose exec -T api dotnet Limbas.Api.dll load-culture /tmp/cultura
  ```
- **Frasi di Macondo**: dal tuo computer, dopo il punto 12 (`manda.mjs`, con il token del punto 10).
- **Elenco delle parole italiane e forme Wikimedia**: licenza e fonti in `data/archivio/ATTRIBUZIONE.md`; le forme Wikimedia si agganciano all'elenco, che si carica prima:
  ```bash
  rsync -av data/archivio/lemmi-10000.tsv limbas-vm:limbas-dati/
  docker compose cp ~/limbas-dati/lemmi-10000.tsv api:/tmp/parole.tsv && docker compose exec -T api dotnet Limbas.Api.dll load-words /tmp/parole.tsv
  for l in src sro nuorese sdc sdn algherese tabarchino; do
    docker compose cp ~/limbas-dati/wikimedia/$l.tsv api:/tmp/wikimedia-$l.tsv && docker compose exec -T api dotnet Limbas.Api.dll load-forms /tmp/wikimedia-$l.tsv $l
  done
  ```
- **Forme e frasario del sassarese** (Istituto Bellieni, con il suo permesso e citando la fonte): con `ALLOW_RESERVED_FORMS=true` (`limbas-config ALLOW_RESERVED_FORMS`), copiare il file delle forme e il frasario
  (nessuno dei due è nel repository) in `~/limbas-dati/` e caricarli con `load-forms <file> sdc` e `load-sayings <file> sdc`. Senza la variabile l'API li rifiuta (`reserved_not_allowed`).
Si vede: `load-culture` stampa i conteggi; la pagina `/cultura/` li mostra.

### 12. Collegare Macondo ([Mac])

Le frasi vanno e vengono tra Macondo e Limbas con `scripts/limbas/manda.mjs` e `prendi.mjs` (nel repository di Macondo). Passano per le due eccezioni dell'accesso
(`PUT …/source` e `GET /catalogs/…`), quindi non servono cookie.
```bash
export LIMBAS_URL=https://limbas.example/api
LIMBAS_TOKEN='lmb_…' node scripts/limbas/manda.mjs --prova      # numeri e dieci frasi, non manda niente
LIMBAS_TOKEN='lmb_…' node scripts/limbas/manda.mjs              # poi, se i numeri tornano
node scripts/limbas/prendi.mjs --prova
```
Una risposta `Limbas non risponde` o `401` = indirizzo o token sbagliati.

### 13. Copia di sicurezza ([VM])

**[Mac]** `limbas-backup` copia subito database, voci, immagini di profilo e utenti dell'accesso e le porta in `~/Backup/limbas`. Le copie durano **14 giorni** (l'informativa lo dice): `backup.sh` toglie quelle che li hanno compiuti a ogni copia nuova, e `limbas-backup` lo fa anche sul Mac (l'ultimo archivio di voci e di immagini resta comunque: se la copia nuova non riesce, è l'unico). Senza una copia che parte da sola non si cancella niente: **il cron di ogni notte sul server serve** (`crontab -e`):
```
15 3 * * * cd ~/limbas && COMPOSE_FILE=docker-compose.yml BACKUP_DIR=backups BACKUP_RSYNC=utente@altro-host:/percorso/ ./backup.sh >> ~/limbas/backup.log 2>&1
```
La destinazione di `BACKUP_RSYNC` **non viene pulita** da `backup.sh`: se la si usa, va pulita là con lo stesso limite
(`find /percorso -name 'limbas-*' -mtime +13 -delete`, ogni giorno).

`backup.sh` (lo copiano `limbas-prepara` e, a ogni copia, `limbas-backup`) fa database, voci e immagini; **gli utenti dell'accesso li aggiunge `limbas-backup`**. **La copia fuori dal server** (`BACKUP_RSYNC`, o `limbas-backup` dal tuo computer)
è ciò che salva da un disco perso: fare almeno questa, a mano, una volta alla settimana. Il ripristino è quello della sezione «Ripristino vero» più sotto, con `docker compose` dalla cartella `~/limbas`
(compreso il passo che rimette lo schema al ruolo dell'API); gli utenti dell'accesso si rimettono con `docker compose exec -T -u node gate tar -C /dati -xf - < limbas-….-accesso.tar`.

### 14. Aggiornare

**La strada normale è la pipeline** ([`.github/workflows/rilascio.yml`](../.github/workflows/rilascio.yml)): su GitHub una pull request `develop` → `main`, e quando la si unisce
(«Create a merge commit») partono i controlli, le immagini, la copia di sicurezza **sul server** e l'aggiornamento. `main` è ciò che è in esercizio. Gli E2E non ci sono ancora
(caricano un file riservato che sta fuori dal repository): si lanciano dal Mac con `make e2e` prima della pull request.

- **Permessi sulle immagini** (una volta): su GitHub, in ciascuno dei cinque pacchetti `limbas-*` → Package settings → «Manage Actions access» → `Limbas` con ruolo **Write**; senza, il caricamento risponde 403.
- **Tornare indietro**: Actions → Rilascio → «Run workflow» su `main`, con lo sha intero di un rilascio precedente (`rilasci.log` sul server). Il database non torna indietro.
- **Urgenza** con lavoro non pronto su `develop`: un ramo da `main`, pull request su `main`, poi si riporta `main` in `develop`.
- **La copia sul Mac** non la fa la pipeline: `limbas-backup` ogni tanto.

**A mano dal Mac** (se GitHub non c'è; poi si porta in `main` ciò che si è rilasciato):

Prima **[Mac]** il commit, poi `limbas-rilascia`: prova il codice, costruisce solo le immagini cambiate, le carica, fa la copia di sicurezza (se `LIMBAS_BACKUP_CMD` c'è), scrive lo sha in `LIMBAS_TAG` e aggiorna il server
(vedi «Rilascio per sha»). Con `--deploy-only` rifà solo copia e aggiornamento; `--skip-tests` salta i test; `--dry-run` mostra cosa farebbe. Le migration si applicano da sole all'avvio.
Il compose si copia a ogni rilascio, ma il `.env` no: se un aggiornamento aggiunge una variabile obbligatoria, il rilascio si ferma con «Manca NOME» e si aggiunge con `limbas-config NOME`.

### 15. Passare a un altro server

1. Sul vecchio: copia fresca (`limbas-backup`).
2. Sul nuovo: punti 3–6 senza il caricamento dei dati; con il database appena avviato e vuoto, **ripristino** (sezione «Ripristino vero») dei file della copia, e gli utenti dell'accesso:
   con lo **stesso `GATE_SECRET`** le sessioni restano valide.
3. Controllare sul nuovo (stessi controlli del punto 7, con `curl --resolve limbas.example:443:IP_NUOVO …`).
4. **Cambiare il DNS** (record A → indirizzo nuovo), aspettare, rifare i controlli; **solo dopo** spegnere il vecchio (punto 16).

### 16. Spegnere tutto

`cd ~/limbas && docker compose down` (i dati restano nei volumi); `docker compose down -v` li cancella: farlo solo dopo una copia fresca. `docker volume ls | grep limbas` per controllare cosa resta.
Togliere il record A, il cron di backup e, se l'hai usato, il token su GHCR.

### Cosa non va, in breve

| Sintomo | Causa probabile |
|---|---|
| Tutti vedono «Entra» ma nessuno entra | utente non creato (punto 8) o `-u node` dimenticato: `docker compose exec -u node gate node utenti.mjs elenca` |
| «Troppi tentativi» | cinque errori in dieci minuti da quell'indirizzo: aspettare |
| Dopo un aggiornamento tutti devono rientrare | `GATE_SECRET` cambiato |
| I limiti di accesso per IP scattano su tutti insieme | l'IP del visitatore non arriva: `LIMBAS_SUBNET` non è la rete vera del compose (`CADDY_TRUSTED_PROXIES`, `Proxy__TrustedNetworks`) |
| Il sito è lento o l'API si riavvia | `docker stats --no-stream` e `docker inspect -f '{{.State.OOMKilled}}' limbas-api-1`: se `true`, alzare `API_MEM_LIMIT` |

---

## Su un server proprio che costruisce le immagini da sé (compose `prod`)

È l'alternativa senza GHCR: il server costruisce le immagini dal codice. Cosa serve prima di cominciare:
un server Linux con Docker e almeno 2 GB di memoria, un dominio con il record DNS verso il server,
e un servizio che invia la posta (SMTP) per quel dominio.

### Prima volta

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

### Backup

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

#### Ripristino vero (database perso)

```bash
docker compose -f deploy/docker-compose.prod.yml stop api
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'dropdb -U "$POSTGRES_USER" "$POSTGRES_DB"'
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'limbas-ripristina "$POSTGRES_DB"' < "$BACKUP_DIR"/limbas-….dump
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /docker-entrypoint-initdb.d/ruoli.psql'   # lo schema torna al ruolo dell'API
docker compose -f deploy/docker-compose.prod.yml start api
docker compose -f deploy/docker-compose.prod.yml exec -T api tar -C /var/limbas/audio -xf - < "$BACKUP_DIR"/limbas-…-voci.tar   # le voci
docker compose -f deploy/docker-compose.prod.yml exec -T api tar -C /var/limbas/avatars -xf - < "$BACKUP_DIR"/limbas-…-immagini.tar   # le immagini di profilo
```

Si cancella il database in uso: farlo solo dopo aver provato la copia con `restore-test.sh`.

`limbas-ripristina` (nell'immagine del database) crea il database con le regole di ordinamento ICU e salta le voci di PostGIS delle copie
fatte con l'immagine precedente: un `pg_restore` diretto di quelle copie si fermerebbe. Una copia cifrata (`….age`) si decifra prima, sul computer
che ha la chiave privata: `age -d -i chiave limbas-….dump.age | ssh limbas-vm 'cd limbas && docker compose exec -T db sh -c '"'"'limbas-ripristina "$POSTGRES_DB"'"'"''`.

### Aggiornare

```bash
git pull
docker compose -f deploy/docker-compose.prod.yml up -d --build
```

Le migration si applicano da sole all'avvio. **Prima di un aggiornamento che cambia lo schema fare una copia** (`backup.sh`).
Dopo il riavvio del server tutto riparte da solo (`restart: unless-stopped`); se l'API parte prima del database riprova la migration per circa un minuto.

### Voci registrate

- La pubblicazione è **spenta** (`VOICES_PUBLISH=false` in `deploy/.env`): si registrano e si rivedono, ma chi visita non le sente.
  Accenderla solo dopo aver confermato la licenza (CC BY-SA 4.0), il testo del consenso e l'informativa.
- Il server riscrive ogni voce in MP3 mono con `ffmpeg` (incluso nell'immagine dell'API): Safari registra in MP4/AAC,
  Chrome e Firefox in WebM/Opus, e l'MP3 lo leggono tutti. La riscrittura toglie anche i metadati.
- Il microfono chiede `https://`, e `Caddyfile.prod` lo consente solo al sito stesso (`Permissions-Policy`).
- **Qualcuno chiede di togliere la sua voce**: Amministrazione, scheda «Voci», cercare la parola o il paese, «Togli…» con il motivo.
  Il file si cancella subito; nelle copie di backup resta fino a quando scadono.

### Cose da sapere

- **Modulo «Scrivici» della pagina Contatti (`/contatti/`)**: i messaggi partono per email verso `CONTACT_EMAIL` (`Contact__Recipient`, predefinito `contatti@limbas.app`),
  con il Reply-To di chi scrive; niente si salva nel database. **L'indirizzo di destinazione deve avere una casella che riceve**: senza una casella
  che riceve (un inoltro o un record MX) i messaggi non arrivano. Limite: 5 messaggi l'ora per IP
  (`RateLimits__ContactPerHour`). Dietro l'accesso riservato il modulo funziona per chi è entrato con la scrittura; il ruolo «lettura» del gate blocca ogni POST.

- **Modulo «Diventa curatore» (`/contribuisci/curatore/`)**: stessa posta del modulo Contatti (stesso `CONTACT_EMAIL`, Reply-To di chi si candida, nessun dato nel database, niente allegati); la email dice anche se l'indirizzo ha già un account o è già curatore. Limite: 10 richieste l'ora per IP (`RateLimits__CuratorApplicationPerHour`). `GET /v1/public/languages-needing-curators` è pubblico (solo i codici delle lingue senza curatori attivi); l'unica cache è l'intestazione `Cache-Control: public, max-age=60` (browser e proxy), il server legge ogni volta dal database.
  **Tetto sulla posta dei moduli**: Contatti e candidature condividono un conto orario proprio, 100 messaggi l'ora in tutto (`RateLimits__FormMailPerHour`), separato da quelli dell'accesso (registrazioni e «password dimenticata» hanno un conto ciascuna, 200 l'ora, `RateLimits__MailPerHour`; le registrazioni hanno anche una quota per IP, 20 l'ora, `RateLimits__MailPerIpPerHour`; oltre il tetto delle nuove password la risposta resta 202 e la mail non parte): chi riempie i moduli non può togliere posta a chi deve entrare. Oltre il tetto il modulo risponde 429. Nell'oggetto della email nome e cognome non portano mai caratteri di controllo né di formato Unicode.

- **Sicurezza dell'IP dei visitatori**: l'API si fida dell'IP dichiarato solo da Caddy (`Proxy__TrustedNetworks` è la rete
  fissa del compose, `172.28.0.0/24`). Se quella rete si scontra con un'altra del server, cambiarla in entrambi i punti
  del compose.
- **Cookie**: in produzione hanno `Secure` (l'ambiente è `Production`). Provare l'accesso solo via `https://`.
- **Limite di accessi**: per indirizzo IP, 20 richieste l'ora alle rotte che mandano un'email (registrazione, conferma, password dimenticata e nuova password) e 30 l'ora
  agli accessi con password (e al cambio di password dal profilo). Si cambiano con `RateLimits__AuthPerHour` e `RateLimits__LoginPerHour` (per esempio `"100"`)
  fra le variabili dell'API nel compose, se un'associazione o una scuola accede da un'unica connessione. In più, dopo 10 password sbagliate in 15 minuti si ferma
  per 15 minuti la coppia account e indirizzo IP, dopo 25 l'intero account (non cancella niente; scade da solo o con «Password dimenticata?»;
  non vale per un indirizzo da cui quell'account è già entrato negli ultimi 30 giorni, ricordato in memoria fino al riavvio).
- **Dati di prova**: il database di produzione parte vuoto (solo lingue e progetti). Le frasi di Macondo si caricano con
  `make carica` indicando il file vero, `FILE=…`, adattato all'indirizzo `https://…/api/v1/projects/macondo/source` e con il
  token del punto 7. **Mai senza `FILE`**: il predefinito è `data/demo/macondo-source.json`, che sono frasi di prova.
  Se il caricamento spegnerebbe più della metà delle frasi risponde `too_many_removed`, e col token non si forza: si copia il file nel contenitore
  e si lancia sul server `dotnet Limbas.Api.dll load-source macondo <file> --force`.
- **Elenco delle parole** (facoltativo; licenza e fonte dell'elenco: `data/archivio/ATTRIBUZIONE.md`):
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
- **Mai il Wikizionario italiano** (anche via Kaikki): copia un dizionario protetto (vedi `data/archivio/ATTRIBUZIONE.md`). `load-forms`
  rifiuta ogni file che lo cita, e con righe sue nel database l'API non parte, anche con `ALLOW_RESERVED_FORMS=true`;
  si tolgono con `exclude-reserved` (qui sotto).
- **Forme di proprietà riservata** (file fuori dal repository, Istituto Bellieni; non sono CC BY-SA, vedi `data/archivio/ATTRIBUZIONE.md`): si usano con il permesso dell'Istituto,
  citando sempre la fonte; senza la variabile non vanno in rete, e **lo controlla l'API**. Nel database hanno `"License" = 'riservata'` (le Wikimedia `'CC BY-SA 4.0'`,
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
    dei testi non è nel repository e non si copia sul server). Sono marcati `riservata`: `load-sayings` in produzione
    risponde `reserved_not_allowed`, con righe loro l'API non parte e `exclude-reserved` le toglie insieme alle forme.
    Finché ci sono, il sito e `/api/v1/phrases` ne dicono fonte e «proprietà riservata», mai CC BY-SA. 
  - Con il permesso: `ALLOW_RESERVED_FORMS=true` in `deploy/.env`.
  - Per contarle: `select count(*) from limbas.proposals where "License" = 'riservata' and "Status" in ('Approved','Pending');`
- **Posta**: con `SMTP_USE_TLS=true` si usa STARTTLS (porta 587); la porta 465 non è gestita. `false` manda in chiaro,
  password compresa: solo in locale.
- **Log**: i contenitori tengono al massimo 5 file da 10 MB ciascuno. È un limite di spazio, non di tempo (Docker `json-file` non fa scadere per data): l'informativa dice così.
- **Mai** `make up-social` né il profilo `social-finto`, e mai un `AUTH_MACONDO_AUTHORITY` che non sia https né `AUTH_MACONDO_BACKCHANNEL_BASE`: l'API non parte.

### Statistiche di visite e ricerche

Sono accese se non si dice altro. `METRICS_ENABLED=false` nel `.env` e `docker compose up -d` le spengono: il segnale del sito risponde lo stesso, ma non si conta niente. Non serve un altro servizio; le tabelle le crea la migration all'avvio e la copia di sicurezza le comprende. Un server con il compose copiato a mano deve avere la riga `Metrics__Enabled` nel servizio dell'API.

## Copie cifrate e fuori dal server

Spente finché non si configurano. Stanno in `~/limbas/backup.conf` (righe `NOME='valore'`, `chmod 600`, o `660` se c'è l'utente del rilascio):
valgono per il cron, per il rilascio e per `limbas-backup`.

```
BACKUP_AGE_RECIPIENT='age1…'                  # la chiave PUBBLICA: ogni file della copia diventa .age e il chiaro non resta
BACKUP_RSYNC='copie@altro-host:limbas/'       # destinazione esterna (i file che ci sono non si riscrivono)
BACKUP_RSYNC_SSH='ssh -i /etc/limbas/copie -o UserKnownHostsFile=/etc/limbas/known_hosts -o StrictHostKeyChecking=yes -o BatchMode=yes'
```

La chiave e l'host conosciuto stanno in `/etc/limbas`, leggibili dal gruppo `limbas-stack`: così la copia esce sia dal cron (utente `limbas`) sia
dal rilascio (utente `limbas-rilascio`), che le case degli altri non le legge. **[VM]**:
```bash
sudo groupadd -f limbas-stack && sudo usermod -aG limbas-stack limbas          # poi rientrare
sudo install -d -o root -g limbas-stack -m 750 /etc/limbas
sudo ssh-keygen -t ed25519 -N '' -C limbas-copie -f /etc/limbas/copie
ssh-keyscan -t ed25519 altro-host | sudo tee /etc/limbas/known_hosts           # confrontare l'impronta con quella dell'host
sudo chown root:limbas-stack /etc/limbas/* && sudo chmod 640 /etc/limbas/*
```
La chiave pubblica (`/etc/limbas/copie.pub`) va sull'altro host, punto 3.

1. **[Mac]** `brew install age && age-keygen -o ~/limbas-copie.key` — la riga `public key: age1…` va in `BACKUP_AGE_RECIPIENT`. Il file con la chiave privata
   va in un gestore di password e **mai sul server**: senza, le copie non si aprono più.
2. **[VM]** `sudo apt-get install age` (lo fa anche `02-indurisci.sh`). Con `BACKUP_AGE_RECIPIENT` impostata e `age` assente la copia si ferma, e con lei il rilascio.
3. Destinazione **in sola aggiunta** (sull'altro host, in `~/.ssh/authorized_keys` dell'utente che riceve): la chiave del server può scrivere file nuovi e non può cancellare.
   ```
   restrict,command="rrsync -wo -no-del /srv/limbas-copie" ssh-ed25519 AAAA… limbas-copie
   ```
   Con `rrsync` il percorso in `BACKUP_RSYNC` è relativo a quella cartella (`copie@altro-host:./`). La pulizia delle copie oltre i 14 giorni si fa là, con un cron di quell'host.
4. **Provare il ripristino** di una copia cifrata si fa dove sta la chiave: `BACKUP_AGE_IDENTITY=~/limbas-copie.key deploy/backup/restore-test.sh copia.dump.age`
   (contro il cluster locale il confronto delle righe dà differenze attese: conta che il ripristino arrivi in fondo).

## Aggiornare il database (immagine Alpine, senza PostGIS)

Il database gira su `postgres:16-alpine`. Un volume nato con l'immagine precedente (Debian, con PostGIS) **si converte da sé al primo avvio**
dell'immagine nuova (`deploy/postgres/comandi/limbas-migra`), prima che il server accetti connessioni: crea un database con le regole di
ordinamento ICU, ci ricarica tutto (gli indici si ricostruiscono), confronta le righe di ogni tabella dello schema `limbas` e solo allora scambia
i nomi. Il database di prima resta, intatto, come `<nome>_prima_<data>_<ora>`. Se qualcosa fallisce il server non parte e niente è cambiato.

**Primo rilascio con l'immagine nuova:**

1. **[Mac]** `limbas-backup` (copia fresca, anche sul Mac). Se riesce, `POSTGRES_USER` del `.env` è davvero l'amministratore del database
   (serve anche alla conversione); se risponde `role … does not exist`, sistemare prima quella riga (sezione «Il ruolo dell'API»).
2. Facoltativo, **[Mac]** la prova sulla copia vera: `make up` e `make ripristino-prova FILE=…` — il ripristino deve arrivare in fondo.
3. Rilasciare come al solito. **[VM]** `docker compose logs db | grep limbas-migra` → «fatto. Il database di prima resta come …».
4. Controllare il sito (punto 7) e che le righe tornino; poi, entro pochi giorni, **togliere il database di prima** (contiene dati personali):
   ```bash
   docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d postgres -Atc "select datname from pg_database where datname like '"'"'%\_prima\_%'"'"'"'
   docker compose exec -T db sh -c 'dropdb -U "$POSTGRES_USER" NOME_LETTO_SOPRA'
   ```

Un avvio dopo un arresto non pulito, o una conversione interrotta a metà, si sistemano da soli: si riparte. A conversione riuscita il volume ha il
segnaposto `limbas-convertito` e agli avvii normali non succede più niente. Un rilascio che fallisce **dopo** la conversione non riavvia da solo il
database con l'immagine di prima: rimette il resto, lascia il contenitore del database nuovo e lo scrive in `rilasci.log` («ATTENZIONE»).

**Tornare all'immagine di prima** (solo finché il database di prima c'è; ciò che è stato scritto dopo la conversione resta nel database nuovo):
**[VM]** fermare l'API, scambiare i nomi, poi il rollback per sha.
```bash
docker compose stop api
docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d postgres -v ON_ERROR_STOP=1 -c "ALTER DATABASE $POSTGRES_DB RENAME TO limbas_scartato" -c "ALTER DATABASE NOME_PRIMA RENAME TO $POSTGRES_DB"'
```
poi **[Mac]** `limbas-rilascia --deploy-only --sha <sha-precedente>`. Tornando poi all'immagine nuova, il database si riconverte (o rifà gli
indici) da sé.

Senza lo scambio, un rollback a un commit di prima della conversione **si ferma** e non cambia niente (dal Mac e dalla pipeline). Dopo lo scambio
passa da sé, perché il database in uso ha di nuovo le regole di prima; se in quel momento il database è fermo il controllo non lo può vedere:
`--dopo-scambio` (nella pipeline, la casella `dopo_scambio`) dice che i nomi sono già scambiati. Con l'utente del rilascio il controllo lo fa
`/usr/local/bin/limbas-rilascio`: se era già installato, rilanciare `01-utente-rilascio.sh`. `limbas_scartato` e le copie `_prima_` vanno tolti a mano quando non servono: contengono dati personali.

## L'utente del rilascio e il server

Gli script stanno in `scripts/vm/server/` e si lanciano **a mano**, con `sudo`, sul server. Il rilascio funziona anche senza: si accorge da sé se c'è l'utente nuovo.

```bash
scp scripts/vm/server/* deploy/backup/backup.sh limbas-vm:limbas-installa/     # [Mac]
ssh -t limbas-vm                                                              # poi, [VM]:
sudo bash limbas-installa/02-indurisci.sh            # firewall, sshd, aggiornamenti; confermare da un secondo terminale entro 5 minuti
sudo bash limbas-installa/01-utente-rilascio.sh "ssh-ed25519 AAAA… rilascio"   # utente senza sudo con un comando solo
sudo passwd limbas && sudo bash limbas-installa/03-togli-sudo-senza-password.sh limbas    # per ultimo
```

- `01` crea `limbas-rilascio` (gruppo `docker`, niente sudo, `restrict,command=` in un file di root) e condivide `~/limbas` con il gruppo `limbas-stack`.
  Prepara anche `/etc/limbas` (chiave della copia esterna) e, se le immagini su GHCR sono private, l'accesso di `limbas-rilascio`
  (copia quello di `limbas`; altrimenti `sudo -u limbas-rilascio -H docker login ghcr.io` con un token `read:packages`).
  Il suo comando (`/usr/local/bin/limbas-rilascio`) accetta solo uno sha **di `main`** e dei digest: il compose lo scarica il server da GitHub e lo
  controlla (`controlla-compose.py`: niente privilegi, cartelle del server, immagini o volumi altrui). Se cambiano `backup.sh` o quegli script, si rilancia `01`.
- **[Mac]** la chiave nuova: `ssh-keygen -t ed25519 -f ~/.ssh/limbas-rilascio -N '' -C rilascio`. **[GitHub]** Settings › Environments › production:
  `DEPLOY_SSH_KEY` = il file privato, `DEPLOY_SSH_USER` = `limbas-rilascio`. Dopo un rilascio riuscito dalla pipeline, togliere da `~limbas/.ssh/authorized_keys` la chiave di prima.
- Con l'utente nuovo la pipeline rilascia e torna indietro solo su commit di `main`. Il rilascio a mano dal Mac con `limbas-vm` (utente `limbas`) funziona come prima.

## Il ruolo dell'API (non è il superutente di PostgreSQL)

Due ruoli, con compiti diversi (`deploy/postgres/init/ruoli.psql`, eseguito da `02-ruoli.sh` alla creazione del volume):

| Ruolo | Che cos'è | Chi lo usa |
|---|---|---|
| `POSTGRES_USER` (nuove installazioni: `limbas_admin`) | superutente: crea le estensioni, fa le copie di sicurezza, apre `psql` a mano | copie di sicurezza, ripristino, tu. **Mai l'API** |
| `limbas_app` (password `LIMBAS_APP_PASSWORD`) | non superutente, proprietario dello schema `limbas` e di tutto ciò che c'è dentro; non crea ruoli né database | solo l'API (le migration partono all'avvio e hanno bisogno di creare e cambiare le tabelle) |

Una falla futura nell'API (per esempio una SQL injection) non diventa così l'esecuzione di comandi nel contenitore del database.
Le estensioni (`unaccent`, `pg_trgm`, `uuid-ossp`) e la configurazione di ricerca `limbas_it` restano dell'amministratore: l'API le usa e non le cambia.

**Una nuova installazione** non ha niente da fare: il compose chiede `LIMBAS_APP_PASSWORD` (`openssl rand -base64 32 | tr -d '=+/'`, diversa da `POSTGRES_PASSWORD`) e il ruolo nasce da solo.

### Passare un server che c'è già (passi manuali, una volta)

Fino a oggi l'API entrava con lo stesso ruolo che PostgreSQL ha creato all'avvio (`limbas_api_user`, superutente). Quel ruolo **resta** come amministratore
(PostgreSQL non permette di togliere il superutente al primo ruolo) e si aggiunge `limbas_app`. I passi si possono ripetere: sono idempotenti.
Dove si scrive: `[Mac]` sul tuo computer, `[VM]` sul server, nella cartella del compose (`~/limbas`).

1. **[Mac]** una copia di sicurezza fresca: `limbas-backup`.
2. **[VM]** nel `.env` aggiungere, **prima di aggiornare il compose**: `POSTGRES_USER=limbas_api_user` (il nome che il database ha già: senza questa riga il nuovo compose
   cercherebbe un amministratore che non esiste) e `LIMBAS_APP_PASSWORD='…'` (nuova, `openssl rand -base64 32 | tr -d '=+/\n'`). Con `limbas-config LIMBAS_APP_PASSWORD` e
   `limbas-config POSTGRES_USER limbas_api_user` dal Mac (rispondere **no** alla domanda «Applico subito?»).
3. **[Mac]** creare il ruolo e passargli lo schema, mentre il vecchio stack gira ancora (il vecchio API continua a funzionare: è ancora superutente):
   ```bash
   ssh limbas-vm 'cd limbas && P=$(grep "^LIMBAS_APP_PASSWORD=" .env | cut -d= -f2- | tr -d "'"'"'") && export LIMBAS_APP_PASSWORD="$P" && docker compose exec -T -e LIMBAS_APP_PASSWORD db sh -c '"'"'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f -'"'"'' < deploy/postgres/init/ruoli.psql
   ```
   La password non compare fra gli argomenti di nessun comando (`-e LIMBAS_APP_PASSWORD` senza valore la prende dall'ambiente, dove non la vede `ps`).
   Farlo **in un momento senza traffico**: il passaggio di proprietà prende per un istante un blocco sulle tabelle dello schema. Si vede: `ALTER SCHEMA`, `GRANT`, `DO` e nessun errore.
4. **[Mac]** rilasciare come al solito (`limbas-rilascia`): il nuovo compose fa entrare l'API come `limbas_app`.
5. Controlli **[VM]**:
   ```bash
   docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "select rolname, rolsuper from pg_roles where rolname in ('"'"'limbas_app'"'"', '"'"'$POSTGRES_USER'"'"')"'
   docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "select count(*) from pg_tables where schemaname = '"'"'limbas'"'"' and tableowner <> '"'"'limbas_app'"'"'"'      # 0
   curl -s https://TUO-DOMINIO/api/health      # {"status":"ok"}
   ```
   `limbas_app|f` e il conteggio `0`: l'API gira senza il superutente. Se l'API non parte con un errore di permesso, `docker compose logs api` dice quale: ripetere il passo 3 (non fa danni).
6. **Tornare indietro**: rimettere il compose precedente (`git show <sha-vecchio>:deploy/docker-compose.vm.yml`): usa il ruolo `limbas_api_user`, che esiste ancora ed è superutente. `limbas_app` può restare.

Dopo **ogni ripristino da copia** (`pg_restore --no-owner` rende tutto proprietà di chi ripristina) rilanciare il passo 3 (o `make ruoli` in locale): rimette lo schema all'API.
In locale, un database nato prima dei ruoli si aggiorna con `make ruoli` (oppure `make reset`, che lo cancella).

## Rilascio per sha (e tornare indietro)

Il server **non** esegue mai un tag mobile come `develop`: `deploy/docker-compose.vm.yml` usa `limbas-*:${LIMBAS_TAG}` e `LIMBAS_TAG` è lo **sha** del commit rilasciato,
scritto nel `.env` del server da `scripts/release-develop.sh` (`limbas-rilascia`) a ogni rilascio. Nessun `pull_policy: always`: un'immagine che qualcuno
ricaricasse su GHCR sotto un nome già usato non parte da sola, e ciò che gira corrisponde a un commit di questo repository (anche per l'obbligo dell'AGPL di offrire
il sorgente di ciò che è in esercizio).

- Il rilascio scrive anche il **digest** di ogni immagine (`LIMBAS_DIGEST_*` nel `.env`): vale quello, non il nome. Chi cambia `LIMBAS_TAG` a mano deve togliere quelle righe; meglio usare `--deploy-only --sha`.
- Le basi delle immagini sono fissate per digest (le aggiorna Dependabot) e le immagini si ricostruiscono comunque alla prima occasione di ogni settimana, per prendere i pacchetti di sistema aggiornati; la CI le scansiona con Trivy.
- Le immagini si costruiscono da una copia pulita del commit (`git archive`): corrispondono allo sha, non al lavoro non salvato né a file non tracciati. `--sha` diverso da HEAD si accetta solo con `--deploy-only`.
- Prima di toccare il server lo script controlla che le immagini di quello sha esistano su GHCR. Sul server prende il compose **di quello sha**, scarica le immagini e avvia con `LIMBAS_TAG=<sha>` dato a quel solo comando;
  **solo se riesce** scrive lo sha nel `.env` (con la copia `.env.bak`) e una riga in `~/limbas/rilasci.log` (data, sha, sha precedente). Se il pull o l'avvio falliscono, il `.env` resta com'era, il compose precedente si rimette
  (`docker-compose.yml.prec`) e il log dice `FALLITO`. Poi attende fino a 10 minuti che `LIMBAS_HEALTH_URL` risponda 200 (all'avvio l'API applica le migration) e, se non risponde, esce con errore.
- **Tornare a un rilascio precedente (rollback)**: `limbas-rilascia --deploy-only --sha <sha-della-riga-precedente-di-rilasci.log>`. Lo script prende da `git show <sha>:deploy/docker-compose.vm.yml` il compose e l'elenco delle immagini
  di *quel* rilascio (non quelli del tuo lavoro di oggi), controlla che le immagini ci siano ancora su GHCR e fa lo stesso aggiornamento di un rilascio. Le migration non si annullano da sole: se il rilascio sbagliato ne aveva, ripristinare prima la copia di sicurezza fatta prima del rilascio.
- Il computer che rilascia ha un token GitHub con il **solo** `write:packages` (in `scripts/.deploy.env`, permessi `600`, con una scadenza). **Il server non ne ha bisogno**: le immagini sono pubbliche
  e si scaricano senza account. Se un giorno si rendono private, sul server va un token con il **solo** `read:packages` (`docker login ghcr.io`), mai quello che scrive.
- Il tag `develop` si continua a caricare (comodo da guardare su GHCR) ma il server non lo usa.
