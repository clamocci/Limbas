# Comandi per il server di Limbas

Si installano sul Mac con `scripts/vm/installa-comandi.sh` (collegamenti in `~/.local/bin`). Servono la voce `limbas-vm` in `~/.ssh/config`
e, per il rilascio, `LIMBAS_SSH_HOST='limbas-vm'` in `scripts/.deploy.env`. Il rilascio scrive lo sha rilasciato in `LIMBAS_TAG` del `.env` sul server (`~/limbas/rilasci.log` li elenca). Sulla VM vivono due file in `~/limbas`: `docker-compose.yml`
(da `deploy/docker-compose.vm.yml`) e `.env` (modello: `deploy/.env.vm.example`).

| Comando | Cosa fa |
|---|---|
| `limbas-connetti-vm` | apre una sessione SSH sulla VM |
| `limbas-prepara` | una volta sola: copia compose e script sulla VM e crea `.env` con le password generate lì |
| `limbas-config` | mostra le variabili (segreti mascherati); `limbas-config NOME` chiede il valore nascosto; `limbas-config NOME "valore"` lo scrive |
| `limbas-riavvia` | applica le modifiche del `.env` (`limbas-riavvia api` riavvia solo l'API) |
| `limbas-rilascia` | test, immagini su GHCR, copia di sicurezza, aggiornamento della VM (opzioni di `release-develop.sh`) |
| `limbas-stato` | contenitori, memoria, disco, risposta del sito |
| `limbas-log [servizio] [righe]` | log in diretta (predefinito: api) |
| `limbas-backup` | copia database, voci, immagini e utenti dell'accesso, e le porta in `~/Backup/limbas`; toglie le copie di 14 giorni, sul server e sul Mac |

## Sul server

`server/` contiene gli script da lanciare a mano sul server con `sudo` (utente del rilascio con un comando solo, firewall e sshd, `sudo` con password):
istruzioni in `deploy/PRODUZIONE.md`, «L'utente del rilascio e il server». I comandi qui sopra funzionano con e senza.
