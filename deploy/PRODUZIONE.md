# Messa in rete

> **Dove andare:** per mettere Limbas online sulla VM di Macondo (soluzione temporanea, `https://limbas.example`) leggere la sezione
> «Sulla VM di Macondo (temporanea)» qui sotto. Il resto del file descrive la messa in rete su un server proprio (compose `prod`) e vale
> anche per la VM nuova, con le differenze dette alla fine della sezione.

## Sulla VM di Macondo (temporanea)

Come è fatto: Coolify scarica da GHCR (le costruisce e le carica `scripts/release-develop.sh` dal tuo Mac) e avvia cinque contenitori da `deploy/docker-compose.coolify.yml` (database, API, sito, **gate** e **proxy**).
Il certificato lo fa Traefik di Coolify; Caddy (il `proxy`) ascolta solo in HTTP dentro la rete e non pubblica porte. **Tutto il sito sta dietro
una pagina «Entra»** (nome utente e password, il servizio `gate`) riservata alle persone che scegli tu: non è l'account di Limbas, quello
resta quello con username e password. Solo tre cose sono aperte senza accesso: `PUT /api/v1/projects/<progetto>/source` (ha il suo token),
`GET /api/v1/catalogs/…` e `GET /api/health`. Ogni risposta dice `noindex` e `robots.txt` vieta tutto.
Ogni contenitore ha un tetto di memoria e di CPU, così Limbas non toglie risorse a Macondo. **Il compose e le variabili di Macondo non si toccano mai.**

Dove si scrive: `[Mac]` sul tuo computer, `[VM]` collegato alla VM (ssh), `[Coolify]` nell'interfaccia web.
Dove un nome dipende da Coolify, c'è il comando per trovarlo; qui si chiama `$API`, `$DB`, `$GATE`:

```bash
# [VM] i nomi dei contenitori (Coolify li genera, con un identificativo lungo dopo il nome del servizio)
docker ps --format '{{.Names}}' | grep -E '^(db|api|web|gate|proxy)-'
API=$(docker ps --format '{{.Names}}' | grep '^api-' | head -1);   DB=$(docker ps --format '{{.Names}}' | grep '^db-' | head -1)
GATE=$(docker ps --format '{{.Names}}' | grep '^gate-' | head -1)
```
Se la VM ospita altri servizi con un nome che inizia per `api-` (Macondo): l'identificativo della risorsa Limbas (la parte dopo il trattino) è quello che
compare nell'indirizzo della risorsa in Coolify; usarlo nel `grep` (`grep '^api-<identificativo>'`) e controllare con `docker ps` che ce ne sia uno solo.

### 0. Controlli prima di cominciare ([VM], solo lettura)

```bash
free -h                      # RAM libera: ne servono ~1,8 GB per Limbas (la costruzione delle immagini non avviene sulla VM)
df -h /                      # disco: almeno 10 GB liberi
docker ps --format '{{.Names}}' | wc -l
docker network ls
docker network inspect coolify --format '{{range .IPAM.Config}}{{.Subnet}}{{end}}'     # la rete di Coolify: oggi 10.0.2.0/24
docker network ls -q | xargs docker network inspect --format '{{range .IPAM.Config}}{{.Subnet}} {{end}}' | tr ' ' '\n' | sort -u
```
Si vede: la sottorete di `coolify` e l'elenco di quelle usate. La sottorete di Limbas (`LIMBAS_SUBNET`, proposta `10.213.80.0/24`) **non deve comparire in quell'elenco**:
se compare, sceglierne un'altra (`10.213.81.0/24`, …). Se la RAM libera è sotto 2 GB, non cominciare.

### 1. DNS ([Aruba], già fatto)

Record A `limbas` → `<IP-della-VM>`, nessun IPv6. Controllo: `dig +short limbas.example` deve dire `<IP-della-VM>` (può servire un'ora). Se non risponde ancora:
aspettare, il certificato non si può ottenere prima.

### 2. La posta (Resend)

Limbas manda per email il link con cui i curatori entrano. Si usa **Resend**, come Macondo, ma con un **account proprio**: Limbas ha così la sua quota di invii e un suo problema non
tocca la reputazione di Macondo. L'indirizzo che spedisce sta su un **sottodominio**: `limbas.example`.

1. **[Resend]** crea l'account (indirizzo tuo). Domains › Add Domain › `limbas.example`, regione **EU (Ireland)**.
2. Resend mostra i record DNS da aggiungere (di solito un TXT per la firma DKIM e, per l'invio, un MX e un TXT SPF sul nome `send.limbas`). **[Aruba]** aggiungerli **esattamente come
   mostrati**: nel campo «host» si scrive solo la parte prima di `macondoapp.eu` (ad esempio `resend._domainkey.limbas` e `send.limbas`). Poi in Resend «Verify DNS Records».
   Si vede: lo stato del dominio diventa **Verified** (con Aruba può servire un'ora o più: finché non lo è, non si invia). Se Resend dice che il dominio è già in uso su un altro account,
   usare un altro sottodominio (per esempio `posta.macondoapp.eu`).
3. **[Resend]** API Keys › Create API Key: nome `limbas`, permesso **Sending access**, dominio `limbas.example`. La chiave si vede **una volta sola**: copiarla in un gestore di password.
4. Le variabili di Coolify (punto 5):

| Variabile | Valore |
|---|---|
| `SMTP_HOST` | `smtp.resend.com` |
| `SMTP_PORT` / `SMTP_USE_TLS` | `587` / `true` |
| `SMTP_USER` | `resend` (la parola, non un nome) |
| `SMTP_PASSWORD` | la chiave del punto 3 |
| `SMTP_FROM` | `Limbas <accesso@limbas.example>` |

5. **Prova [Mac]**, con la chiave che non resta nella cronologia del terminale:
```bash
read -s KEY          # incolla la chiave e premi Invio: non si vede niente
curl --ssl-reqd --url 'smtp://smtp.resend.com:587' --user "resend:$KEY" --mail-from accesso@limbas.example --mail-rcpt TU@ESEMPIO.IT \
  -T <(printf 'From: Limbas <accesso@limbas.example>\nTo: TU@ESEMPIO.IT\nSubject: prova\n\nprova\n')
unset KEY
```
Si vede: nessun errore e l'email nella posta in arrivo (controlla anche lo spam). Se `Authentication failed`: la chiave è sbagliata; se `domain is not verified`: la verifica del punto 2 non è finita.
`ADMIN_EMAIL` è un indirizzo **personale** e diverso dal mittente. Il piano gratuito di Resend ha un tetto di invii al giorno e al mese: per Limbas bastano (un messaggio per accesso), ma va controllato nel piano scelto.

### 3. Chiave di sola lettura su GitHub e in Coolify

1. **[Coolify]** Keys & Tokens › Private Keys › Add › «Generate new ED25519»; nome `limbas-deploy`; salvare. Copiare la **chiave pubblica** mostrata.
2. **[GitHub]** repository `clamocci/Limbas` › Settings › Deploy keys › Add deploy key: titolo `coolify-vm-macondo`, incollare la chiave pubblica, **lasciare vuota** «Allow write access», Add key.
3. Il codice deve essere su GitHub, ramo `develop`: **[Mac]** `cd ~/repos/Limbas && git push origin develop` (già fatto). Coolify legge da lì il file `deploy/docker-compose.coolify.yml`.

Si vede: la chiave compare nell'elenco delle Deploy keys. Se poi Coolify dice `Permission denied (publickey)`: la chiave incollata non è quella giusta, o è stata aggiunta a un altro repository.

### 4. La risorsa in Coolify

**[Coolify]** Projects › (nuovo progetto `Limbas`, ambiente `production`) › New Resource › **Private Repository (with Deploy Key)** ›
server `localhost` › chiave `limbas-deploy` › Repository `git@github.com:clamocci/Limbas.git` › Branch `develop` › Build Pack **Docker Compose** ›
Base Directory `/` › Docker Compose Location `/deploy/docker-compose.coolify.yml` › Continue.
Poi, nella pagina della risorsa:
- **Domains** del servizio **`proxy`**: `https://limbas.example:80` (il `:80` dice a Traefik la porta del contenitore). Gli altri servizi **senza dominio**.
- Lasciare **spento** «Connect to Predefined Network»: il compose collega già il `proxy` alla rete `coolify`. Se più avanti Traefik risponde `Bad Gateway`
  o `no available server`, accenderlo e rifare il Deploy (poi controllare che `CADDY_TRUSTED_PROXIES` sia ancora la rete di Traefik).
- Se Coolify segnala che la rete esterna `coolify` non si trova: `docker network ls | grep coolify` sulla VM e mettere il nome vero in `COOLIFY_NETWORK`.

### 5. Le variabili ([Coolify], Environment Variables, una per una)

L'elenco commentato è in `deploy/.env.coolify.example` (non si copia sul server). Da inserire:

| Variabile | Valore |
|---|---|
| `LIMBAS_DOMAIN` | `limbas.example` |
| `LIMBAS_IMAGES` | `ghcr.io/` + il tuo nome GitHub in minuscolo (dove `scripts/release-develop.sh` carica le immagini) |
| `LIMBAS_TAG` | `develop` |
| `LIMBAS_SUBNET` | `10.213.80.0/24` (o quella scelta al punto 0) |
| `CADDY_TRUSTED_PROXIES` | la sottorete di `coolify` del punto 0 (`10.0.2.0/24`) |
| `POSTGRES_PASSWORD` | `openssl rand -base64 32` |
| `GATE_SECRET` | `openssl rand -base64 32` (firma i cookie dell'accesso; cambiarlo fa uscire tutti) |
| `ADMIN_EMAIL` | il tuo indirizzo personale |
| `SMTP_HOST`, `SMTP_USER`, `SMTP_PASSWORD` | `smtp.resend.com`, `resend`, la chiave API di Resend (punto 2) |
| `SMTP_FROM` | `Limbas <accesso@limbas.example>` |
| `SMTP_PORT` / `SMTP_USE_TLS` | `587` / `true` |
| `VOICES_PUBLISH` / `ALLOW_RESERVED_FORMS` | `false` / `false` |

I segreti si generano sul tuo computer (`openssl rand -base64 32`) e si incollano: **non si scrivono in nessun file del repository né in chat**.
Le altre variabili (database, `AUTH_*`, limiti) hanno già un valore adatto. Se si dimentica una variabile obbligatoria, il Deploy si ferma con
«Manca NOME_DELLA_VARIABILE»: aggiungerla e rifare il Deploy.

### 5 bis. Le immagini, dal Mac (una volta, poi a ogni rilascio)

Le immagini **non si costruiscono sulla VM** (picchi di memoria che Macondo non deve sentire): le costruisci sul Mac e le carichi su GHCR con `scripts/release-develop.sh`, come per Macondo.

1. **[Mac]** `cp scripts/.deploy.env.example scripts/.deploy.env` (copiare, non rinominare) e compilarlo: **ogni valore fra apici singoli** (un token di Coolify contiene `|`). Il file non si versiona e va tenuto riservato (`chmod 600`). Servono:
   - `GHCR_TOKEN`: GitHub › Settings › Developer settings › Personal access tokens, con il solo permesso `write:packages`;
   - `COOLIFY_WEBHOOK_URL`: **[Coolify]** la risorsa Limbas › Webhooks › «Deploy Webhook» (il link che finisce con `/api/v1/deploy?uuid=…`);
   - `COOLIFY_WEBHOOK_TOKEN`: **[Coolify]** Keys & Tokens › API tokens › nuovo, con il permesso di deploy;
   - facoltativi: `LIMBAS_BACKUP_CMD`, `LIMBAS_HEALTH_URL` (`https://limbas.example/api/health`).
2. **[Mac]** la prima volta soltanto le immagini, senza deploy: `scripts/release-develop.sh --build-only` (con i test: aggiungere `--skip-tests` per saltarli).
   Si vede: cinque immagini `limbas-api`, `-web`, `-gate`, `-db`, `-proxy` sotto il tuo nome su GitHub › Packages. Sul Mac (ARM) la costruzione per x86 è lenta: 15–30 minuti la prima volta.
3. **[GitHub]** ogni pacchetto › Package settings › Change visibility › **Public**. Il codice è open source e le immagini contengono solo codice e l'elenco dei comuni: così la VM le scarica senza credenziali.
   (Se preferisci tenerle private: **[VM]** `docker login ghcr.io -u NOME` con un token di sola lettura `read:packages`, una volta.)

### 6. Deploy

**[Coolify]** Deploy, e guardare il log. La prima volta scarica le cinque immagini (circa 1 GB) e non costruisce niente.
Si vede: in fondo «Deployment finished» e i cinque contenitori `Up`. Se si ferma con `pull access denied` / `manifest unknown`: l'immagine non c'è o il pacchetto non è pubblico (punto 5 bis);
con un errore di `compose` (rete, sottorete): sottorete già usata → cambiare `LIMBAS_SUBNET`; con «Manca …»: variabile mancante.

### 7. Controlli

```bash
# [VM]
docker ps --format '{{.Names}}\t{{.Status}}' | grep -E '^(db|api|web|gate|proxy)-'     # cinque contenitori Up (db e gate «healthy»)
# [Mac]
curl -s https://limbas.example/api/health                      # {"status":"ok"}  (senza accesso: è una delle tre eccezioni)
curl -sI https://limbas.example/ | head -5                     # 303 e «location: /_accesso/entra?next=%2F»
curl -s https://limbas.example/robots.txt                      # User-agent: *  Disallow: /
curl -s -o /dev/null -w '%{http_code}\n' https://limbas.example/api/v1/home      # 401
curl -vI https://limbas.example/ 2>&1 | grep -iE 'issuer|subject:'               # certificato Let's Encrypt per limbas.example
```
Dal browser: `https://limbas.example/` porta alla pagina «Entra» (stile del sito, nome utente e password).
Se no: `404 page not found` o certificato «TRAEFIK DEFAULT CERT» = Traefik non ha ancora il dominio (controllare il punto 4 e aspettare un minuto);
`Bad Gateway` = vedi il punto 4 (rete); `502` dal proxy = `docker logs $(docker ps --format '{{.Names}}' | grep '^proxy-')`; `{"status":"ok"}` assente = guardare `docker logs $API`
(la migration del database parte da sola, per circa un minuto riprova se il database non c'è ancora).

### 8. Gli utenti dell'accesso ([VM])

Le persone che possono aprire il sito. La password si digita (due volte, senza che si veda) oppure si lascia generare e si legge una volta sola:
```bash
docker exec -it -u node $GATE node utenti.mjs aggiungi maria            # chiede la password due volte
docker exec    -u node $GATE node utenti.mjs aggiungi giovanni --genera # la stampa una volta sola: passarla alla persona
docker exec    -u node $GATE node utenti.mjs elenca                     # nome, ruolo (pieno o lettura), data
docker exec -it -u node $GATE node utenti.mjs cambia maria              # le sessioni aperte di Maria finiscono
docker exec    -u node $GATE node utenti.mjs aggiungi ospite --genera --solo-lettura   # un utente che può solo guardare
docker exec    -u node $GATE node utenti.mjs ruolo ospite pieno         # oppure lettura: vale entro un secondo, senza far uscire chi è dentro
docker exec    -u node $GATE node utenti.mjs togli maria                # perde la sessione entro un secondo
```
**Sempre `-u node`**: il file degli utenti è di quell'utente, e senza il gate non lo legge. Nomi in minuscolo (lettere, cifre, `.`, `-`, `_`).
**Due ruoli.** `pieno` (il predefinito, anche per gli utenti creati prima che esistesse il ruolo) è l'accesso di sempre: chi entra può poi aprire `/entra/`,
avere un account Limbas e proporre. `lettura` è per chi deve solo guardare (una password da dare a molti, per esempio): il proxy risponde `403 {"error":"read_only"}` a ogni
richiesta che non sia GET, HEAD o OPTIONS e a ogni `/api/v1/auth/…` (anche in GET: `…/macondo/start` avvia un accesso) tranne l'elenco dei provider; le pagine, le ricerche e i cataloghi si leggono
come prima, e in cima al sito compare una fascia che dice «sola lettura», senza «Contribuisci» né «Entra». Il ruolo si legge dal file a ogni verifica, mai dal cookie: `ruolo` lo cambia subito per le sessioni già aperte,
`togli` e `cambia` le chiudono. **Limite**: una password condivisa si cambia per tutti (`cambia ospite` fa uscire tutti quelli che la usavano, e va ridata a ciascuno): per questo l'utente in sola lettura
vale per un gruppo che si fida, non per il pubblico. Il blocco è del proxy, la fascia è solo cortesia (un cookie `limbas_lettura`, non segreto).
Dopo un aggiornamento che porta questa funzione vanno ricostruiti e riavviati **gate, proxy e web** (punti 5 bis e 14): finché il proxy è quello vecchio, il ruolo non blocca niente.
Si vede: «Utente aggiunto: maria». Provare da una finestra privata: `https://limbas.example/` › nome e password › si entra nel sito. Cinque errori in dieci minuti
fermano quell'indirizzo per un po' (anche con la password giusta): riprovare dopo. Gli utenti stanno nel volume `limbas_gate_dati` e sono nelle copie di sicurezza.

### 9. Primo ingresso e curatori

Entrati dall'accesso, aprire `https://limbas.example/entra/`, scegliere «Password dimenticata?», scrivere `ADMIN_EMAIL`, aprire il link che arriva (vale 30 minuti, una volta sola; arriva a quell'indirizzo,
da `accesso@limbas.example`) e scegliere la password: l'amministratore nasce senza (l'account c'è già, confermato). Poi entrare con l'email e quella password. Poi **Amministrazione** › nominare i curatori delle lingue. I curatori e i collaboratori si registrano da «Entra» › «Registrati» (email, username, password; l'email si conferma una volta sola),
**ma devono anche avere un utente dell'accesso** (punto 8), altrimenti non aprono il sito.
Se il link non arriva: spam; poi `docker logs $API | grep -i smtp`.

### 10. Il token di Macondo

```bash
docker exec $API dotnet Limbas.Api.dll project-token macondo | grep '^lmb_'      # [VM] si vede una volta sola: salvarlo in un gestore di password
```
Rifarlo invalida il precedente.

### 11. Caricare i dati ([VM], dentro il contenitore dell'API)

Il database nasce **vuoto**. Mai una copia di `limbas_dev` (account di prova e forme riservate). Prima portare i file sulla VM (`[Mac]`, solo queste cartelle):
```bash
cd ~/repos/Limbas && rsync -av data/cultura data/archivio/wikimedia UTENTE@VM:~/limbas-dati/
```
- **Cultura** (sicuro, indipendente dal resto):
  ```bash
  docker exec -u root $API sh -c 'rm -rf /tmp/cultura && mkdir /tmp/cultura' && docker cp ~/limbas-dati/cultura $API:/tmp/cultura/
  docker exec $API dotnet Limbas.Api.dll load-culture /tmp/cultura/cultura
  ```
- **Frasi di Macondo**: dal Mac, dopo il punto 12 (`manda.mjs`, con il token del punto 10).
- **Elenco delle parole italiane e forme Wikimedia**: **NON ancora.** L'elenco (`data/archivio/lemmi-10000.tsv`) viene da Morph-it!, e **la sua licenza non è chiarita**
  (vedi `PRODUZIONE.md`, «Elenco delle parole»); le forme Wikimedia si agganciano a quell'elenco. Dubbio: mettere online un elenco di cui non si ha la licenza.
  Finché non è risolto, queste due righe restano da non eseguire:
  ```bash
  # SOLO dopo aver chiarito la licenza di Morph-it!
  docker cp ~/limbas-dati/../lemmi-10000.tsv $API:/tmp/parole.tsv && docker exec $API dotnet Limbas.Api.dll load-words /tmp/parole.tsv
  for l in src sro nuorese sdc sdn algherese tabarchino; do
    docker cp ~/limbas-dati/wikimedia/$l.tsv $API:/tmp/wikimedia-$l.tsv && docker exec $API dotnet Limbas.Api.dll load-forms /tmp/wikimedia-$l.tsv $l
  done
  ```
  (per `lemmi-10000.tsv` copiare prima anche quel file: `rsync -av data/archivio/lemmi-10000.tsv UTENTE@VM:~/limbas-dati/`).
- **Forme e frasario del sassarese** (Istituto Bellieni, permesso ricevuto l'11/12/2026, citando la fonte): con `ALLOW_RESERVED_FORMS=true` in Coolify, copiare `data/archivio/sassarese-standard.tsv` e il frasario (sta fuori dal repository, `../Limbas-riservato/`) in `~/limbas-dati/` e caricarli con `load-forms <file> sdc` e `load-sayings <file> sdc`. Senza la variabile l'API li rifiuta (`reserved_not_allowed`).
Si vede: `load-culture` stampa i conteggi; la pagina `/cultura/` (da dentro l'accesso) li mostra.

### 12. Collegare Macondo ([Mac])

Le frasi vanno e vengono tra Macondo e Limbas con `scripts/limbas/manda.mjs` e `prendi.mjs` (nel repository Macondo). Passano per le due eccezioni dell'accesso
(`PUT …/source` e `GET /catalogs/…`), quindi non servono cookie.
```bash
export LIMBAS_URL=https://limbas.example/api
cd ~/repos/Macondo
LIMBAS_TOKEN='lmb_…' node scripts/limbas/manda.mjs --prova      # numeri e dieci frasi, non manda niente
LIMBAS_TOKEN='lmb_…' node scripts/limbas/manda.mjs              # poi, se i numeri tornano
node scripts/limbas/prendi.mjs --prova
```
**Attività notturna** (`~/Library/LaunchAgents/eu.macondoapp.limbas-frasi.plist`): oggi lavora sul Limbas locale con il token in `~/.config/limbas/token`.
Per puntarla sulla VM: (1) salvare il token locale (`cp ~/.config/limbas/token ~/.config/limbas/token.locale`) e scrivere in `~/.config/limbas/token` quello del punto 10;
(2) nel plist, in `EnvironmentVariables`, impostare `LIMBAS_URL` a `https://limbas.example/api` (aggiungere la chiave se manca); (3) ricaricarla:
`launchctl bootout gui/$(id -u) ~/Library/LaunchAgents/eu.macondoapp.limbas-frasi.plist && launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/eu.macondoapp.limbas-frasi.plist`.
Per tornare al Limbas locale: ripristinare il token (`mv ~/.config/limbas/token.locale ~/.config/limbas/token`) e togliere `LIMBAS_URL` dal plist. Si vede: al giro
successivo `~/Library/Logs` (o il log scelto nel plist) dice che ha mandato le frasi; una risposta `Limbas non risponde` o `401` = URL o token sbagliati.

### 13. Copia di sicurezza notturna ([VM])

```bash
# una volta: la cartella e il crontab
sudo mkdir -p /var/backups/limbas && sudo chown $USER /var/backups/limbas && chmod 700 /var/backups/limbas
git clone git@github.com:clamocci/Limbas.git ~/limbas-scripts    # solo per avere lo script (usare la stessa deploy key o una chiave tua); oppure: scp deploy/backup/backup-coolify.sh
crontab -e   # aggiungere la riga:
15 3 * * * cd ~/limbas-scripts && LIMBAS_UUID=<identificativo> BACKUP_DIR=/var/backups/limbas BACKUP_RSYNC=utente@altro-host:/percorso/ deploy/backup/backup-coolify.sh >> /var/log/limbas-backup.log 2>&1
```
`LIMBAS_UUID` è la parte dopo il trattino nei nomi dei contenitori (punto 7). Lo script copia database, voci, immagini e utenti dell'accesso, ne controlla la lettura e tiene 14 giorni.
**La copia fuori dalla VM** (`BACKUP_RSYNC`, o `scp` dal Mac: `rsync -av UTENTE@VM:/var/backups/limbas/ ~/Backup/limbas/`) è ciò che salva da un disco perso: fare almeno questa, a mano, una volta alla settimana.
Prova subito: `LIMBAS_UUID=… BACKUP_DIR=/var/backups/limbas ~/limbas-scripts/deploy/backup/backup-coolify.sh` deve finire con quattro file `limbas-….*`. Se dice «ne trovo 0/2»: il nome non
corrisponde: `docker ps` e correggere `LIMBAS_UUID`. Il ripristino è quello della sezione «Ripristino vero» più sotto, con `docker exec` al posto di `docker compose exec`.

### 14. Aggiornare

Prima **[Mac]** `git push origin develop`, poi `scripts/release-develop.sh`: prova il codice, costruisce solo le immagini cambiate, le carica, fa il backup (se hai messo `LIMBAS_BACKUP_CMD`) e avvia il deploy su Coolify. Con `--deploy-only` rifà solo backup e deploy; `--skip-tests` salta i test; `--dry-run` mostra cosa farebbe. In alternativa, a mano: copia (punto 13) e **[Coolify]** Redeploy. Le migration si applicano da sole all'avvio. Il Redeploy **non** porta variabili o volumi
nuovi del compose: se un aggiornamento ne aggiunge, il messaggio di commit lo dice e vanno aggiunti a mano in Coolify (come per Macondo). Si vede: la pagina «Entra» e `/api/health` tornano `ok`.

### 15. Passare alla VM nuova

1. Sulla VM vecchia: copia fresca (punto 13) e portarla sul Mac (`rsync`).
2. Sulla VM nuova: o la stessa procedura con Coolify (punti 3–7), o `docker-compose.prod.yml` con la sezione più sotto; con il database vuoto avviato, **ripristino**
   (sezione «Ripristino vero») dei quattro file, compreso `limbas-….-accesso.tar` dentro `/dati` del gate (`docker exec -i -u node $GATE tar -C /dati -xf - < limbas-….-accesso.tar`):
   gli utenti dell'accesso si ritrovano, e con lo **stesso `GATE_SECRET`** le sessioni restano valide.
3. Controllare sulla VM nuova (stessi controlli del punto 7, con `curl --resolve limbas.example:443:IP_NUOVO …`).
4. **Cambiare il DNS** (record A `limbas` → IP nuovo, su Aruba), aspettare, rifare i controlli; poi aggiornare `LIMBAS_URL` se cambia l'indirizzo, e **solo dopo** spegnere la VM vecchia (punto 16).

### 16. Spegnere tutto

**[Coolify]** la risorsa Limbas › Stop (i dati restano nei volumi). Per toglierla davvero: copia fresca (punto 13), poi Delete e, se si vuole liberare il disco, «Delete volumes».
Sulla VM: `docker volume ls | grep limbas` per controllare cosa resta. Togliere il record A di `limbas` su Aruba, il cron di backup (`crontab -e`), la deploy key su GitHub e quella in Coolify.
Se si spegne solo per un po': basta Stop, e Start per riprendere.

### Cosa non va, in breve

| Sintomo | Causa probabile |
|---|---|
| Tutti vedono «Entra» ma nessuno entra | utente non creato (punto 8) o `-u node` dimenticato: `docker exec -u node $GATE node utenti.mjs elenca` |
| «Troppi tentativi» | cinque errori in dieci minuti da quell'indirizzo: aspettare |
| Dopo il Redeploy tutti devono rientrare | `GATE_SECRET` cambiato |
| I limiti di accesso per IP scattano su tutti insieme | l'IP del visitatore non arriva: `CADDY_TRUSTED_PROXIES` non è la rete di Traefik |
| Il sito è lento o l'API si riavvia | `docker stats --no-stream` e `docker inspect -f '{{.State.OOMKilled}}' $API`: se `true`, alzare `API_MEM_LIMIT` (con la RAM libera della VM sotto controllo) |

---

## Su un server proprio (compose `prod`)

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
docker compose -f deploy/docker-compose.prod.yml exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /docker-entrypoint-initdb.d/ruoli.psql'   # lo schema torna al ruolo dell'API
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

- **Modulo «Scrivici» della pagina Contatti (`/contatti/`)**: i messaggi partono per email verso `CONTACT_EMAIL` (`Contact__Recipient`, predefinito `contatti@limbas.app`),
  con il Reply-To di chi scrive; niente si salva nel database. **L'indirizzo di destinazione deve avere una casella che riceve**: oggi il dominio
  `limbas.app` non ha posta in arrivo (serve un inoltro o un record MX), e finché non c'è i messaggi non arrivano. Limite: 5 messaggi l'ora per IP
  (`RateLimits__ContactPerHour`). Dietro l'accesso riservato il modulo funziona per chi è entrato con la scrittura; il ruolo «lettura» del gate blocca ogni POST.

- **Modulo «Diventa curatore» (`/contribuisci/curatore/`)**: stessa posta del modulo Contatti (stesso `CONTACT_EMAIL`, Reply-To di chi si candida, nessun dato nel database, niente allegati); la email dice anche se l'indirizzo ha già un account o è già curatore. Limite: 10 richieste l'ora per IP (`RateLimits__CuratorApplicationPerHour`). `GET /v1/public/languages-needing-curators` è pubblico (solo i codici delle lingue senza curatori attivi); l'unica cache è l'intestazione `Cache-Control: public, max-age=60` (browser e proxy), il server legge ogni volta dal database.
  **Tetto sulla posta dei moduli**: Contatti e candidature condividono un conto orario proprio, 100 messaggi l'ora in tutto (`RateLimits__FormMailPerHour`), separato da quello dell'accesso (registrazione e «password dimenticata», 200 l'ora, `RateLimits__MailPerHour`): chi riempie i moduli non può togliere posta a chi deve entrare. Oltre il tetto il modulo risponde 429. Nell'oggetto della email nome e cognome non portano mai caratteri di controllo né di formato Unicode.

- **Sicurezza dell'IP dei visitatori**: l'API si fida dell'IP dichiarato solo da Caddy (`Proxy__TrustedNetworks` è la rete
  fissa del compose, `172.28.0.0/24`). Se quella rete si scontra con un'altra del server, cambiarla in entrambi i punti
  del compose.
- **Cookie**: in produzione hanno `Secure` (l'ambiente è `Production`). Provare l'accesso solo via `https://`.
- **Limite di accessi**: per indirizzo IP, 20 richieste l'ora alle rotte che mandano un'email (registrazione, conferma, password dimenticata e nuova password) e 30 l'ora
  agli accessi con password (e al cambio di password dal profilo). Si cambiano con `RateLimits__AuthPerHour` e `RateLimits__LoginPerHour` (per esempio `"100"`)
  fra le variabili dell'API nel compose, se un'associazione o una scuola accede da un'unica connessione. In più, ogni account si ferma 15 minuti dopo 10 password
  sbagliate in 15 minuti (non cancella niente; scade da solo o con «Password dimenticata?»).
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
- **Forme di proprietà riservata** (`data/archivio/sassarese-standard.tsv`, Istituto Bellieni): con il permesso scritto (ricevuto) si possono usare; senza la variabile non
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
  - Il permesso c'è (11/12/2026): `ALLOW_RESERVED_FORMS=true` in `deploy/.env` e in Coolify.
  - Per contarle: `select count(*) from limbas.proposals where "License" = 'riservata' and "Status" in ('Approved','Pending');`
- **Posta**: con `SMTP_USE_TLS=true` si usa STARTTLS (porta 587); la porta 465 non è gestita. `false` manda in chiaro,
  password compresa: solo in locale.
- **Log**: i contenitori tengono al massimo 5 file da 10 MB ciascuno.
- **Mai** `make up-social` né il profilo `social-finto`, e mai un `AUTH_MACONDO_AUTHORITY` che non sia https né `AUTH_MACONDO_BACKCHANNEL_BASE`: l'API non parte.
- **Manca ancora** (L5, lo decidi tu): i testi veri di informativa (`/privacy/`) e regole di grafia (`/regole-sassarese/`),
  ora bozze con i punti `[DA COMPLETARE]`; il parere sulla licenza CC0 (A2).

## Il ruolo dell'API (non è il superutente di PostgreSQL)

Due ruoli, con compiti diversi (`deploy/postgres/init/ruoli.psql`, eseguito da `02-ruoli.sh` alla creazione del volume):

| Ruolo | Che cos'è | Chi lo usa |
|---|---|---|
| `POSTGRES_USER` (nuove installazioni: `limbas_admin`) | superutente: crea le estensioni, fa le copie di sicurezza, apre `psql` a mano | copie di sicurezza, ripristino, tu. **Mai l'API** |
| `limbas_app` (password `LIMBAS_APP_PASSWORD`) | non superutente, proprietario dello schema `limbas` e di tutto ciò che c'è dentro; non crea ruoli né database | solo l'API (le migration partono all'avvio e hanno bisogno di creare e cambiare le tabelle) |

Una falla futura nell'API (per esempio una SQL injection) non diventa così l'esecuzione di comandi nel contenitore del database.
Le estensioni (`postgis`, `unaccent`, `pg_trgm`, `uuid-ossp`) e la configurazione di ricerca `limbas_it` restano dell'amministratore: l'API le usa e non le cambia.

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
   ssh limbas-vm 'cd limbas && P=$(grep "^LIMBAS_APP_PASSWORD=" .env | cut -d= -f2- | tr -d "'"'"'") && docker compose exec -T -e LIMBAS_APP_PASSWORD="$P" db sh -c '"'"'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f -'"'"'' < deploy/postgres/init/ruoli.psql
   ```
   Si vede: `ALTER SCHEMA`, `GRANT`, `DO` e nessun errore.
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

- Lo script rifiuta di rilasciare con modifiche non salvate in un commit nei sorgenti delle immagini, e controlla che le cinque immagini di quello sha esistano su GHCR prima di toccare il server.
- Ogni rilascio aggiunge una riga a `~/limbas/rilasci.log` sul server: data, sha, sha precedente.
- **Tornare a un rilascio precedente**: `limbas-rilascia --deploy-only --sha <sha-della-riga-precedente>` (se le sue immagini sono ancora su GHCR), oppure `limbas-config LIMBAS_TAG <sha>` e
  `limbas-riavvia`. Le migration non si annullano da sole: se il rilascio sbagliato ne aveva, ripristinare prima la copia di sicurezza fatta prima del rilascio.
- Il computer che rilascia ha un token GitHub con il **solo** `write:packages` (in `scripts/.deploy.env`, permessi `600`, con una scadenza). **Il server non ne ha bisogno**: le immagini sono pubbliche
  e si scaricano senza account. Se un giorno si rendono private, sul server va un token con il **solo** `read:packages` (`docker login ghcr.io`), mai quello che scrive.
- Il tag `develop` si continua a caricare (comodo da guardare su GHCR) ma il server non lo usa.
