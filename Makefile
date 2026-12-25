# SPDX-License-Identifier: AGPL-3.0-or-later
# Cluster locale Limbas.  `make` senza argomenti mostra questo elenco.
# AMBIENTE=dev (predefinito) è il cluster vero di sviluppo; AMBIENTE=prove è l'ambiente degli E2E: altro database,
# altre cartelle dei file, altra posta, altro indirizzo (deploy/docker-compose.prove.yml). I comandi che caricano
# dati (token, parole, forme, corso, carica) agiscono su quello scelto.
AMBIENTE ?= dev
ifeq ($(AMBIENTE),prove)
COMPOSE := docker compose -f deploy/docker-compose.prove.yml
API_CT := limbas-prove-api
SITO := http://prove.limbas.localhost:8090
else ifeq ($(AMBIENTE),dev)
COMPOSE := docker compose -f deploy/docker-compose.local.yml
API_CT := limbas-api
SITO := http://limbas.localhost
else
$(error AMBIENTE deve essere dev o prove)
endif
PROVE := docker compose -f deploy/docker-compose.prove.yml

.DEFAULT_GOAL := help
.PHONY: prove-su prove-giu help up up-app up-social down stop logs ps db ruoli shell reset migrate script urls backup ripristino-prova pulisci-prove token parole forme forme-wikimedia frasario corso cultura carica e2e

help: ## Mostra i comandi disponibili
	@grep -hE '^[a-z0-9-]+:.*?## ' $(MAKEFILE_LIST) | awk 'BEGIN{FS=":.*?## "}{printf "  \033[36m%-10s\033[0m %s\n", $$1, $$2}'

up: ## Avvia l'infrastruttura (database, proxy, posta, adminer)
	$(COMPOSE) up -d
	@$(MAKE) --no-print-directory urls

up-app: ## Avvia tutto, applicazioni comprese (serve il codice)
	$(COMPOSE) --profile app up -d --build
	@$(MAKE) --no-print-directory urls

up-social: ## Come up-app, con il doppio locale di Macondo (solo prove; chiavi finte, mai in produzione)
	AUTH_MACONDO_CLIENT_ID=finto.macondo AUTH_MACONDO_CLIENT_SECRET=finto-segreto AUTH_MACONDO_AUTHORITY=http://accesso.limbas.localhost/macondo \
	$(COMPOSE) --profile app --profile social-finto up -d --build
	@$(MAKE) --no-print-directory urls
	@echo "  Accesso finto      http://accesso.limbas.localhost  (doppio di Macondo)"
	@echo ""

down: ## Ferma e rimuove i contenitori (i dati restano)
	$(COMPOSE) --profile app --profile social-finto down

stop: ## Ferma senza rimuovere
	$(COMPOSE) --profile app --profile social-finto stop

logs: ## Segue i log di tutti i servizi
	$(COMPOSE) --profile app logs -f --tail=80

ps: ## Stato dei servizi
	$(COMPOSE) --profile app ps

db: ## Apre psql sul database di sviluppo
	$(COMPOSE) exec db psql -U $${POSTGRES_USER:-limbas_admin} -d $${POSTGRES_DB:-limbas_dev}

ruoli: ## Crea o aggiorna il ruolo limbas_app dell'API su un database esistente (idempotente; per i volumi nati prima dei ruoli)
	$(COMPOSE) exec -T db sh -c 'psql -U "$$POSTGRES_USER" -d "$$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /docker-entrypoint-initdb.d/ruoli.psql'

shell: ## Shell dentro il contenitore dell'API
	$(COMPOSE) exec api /bin/sh

reset: ## ATTENZIONE: cancella database e registrazioni, poi riavvia
	$(COMPOSE) --profile app down -v
	$(COMPOSE) up -d
	@echo "Volumi azzerati. Estensioni e schema ricreati all'avvio."

migrate: ## Applica le migrazioni al database locale
	dotnet ef database update \
	  --project backend/Limbas.Infrastructure \
	  --startup-project backend/Limbas.Api

script: ## Genera lo script SQL delle migrazioni per gli altri ambienti
	dotnet ef migrations script --idempotent \
	  --project backend/Limbas.Infrastructure \
	  --startup-project backend/Limbas.Api \
	  --output deploy/migration.sql

token: ## Crea il token di caricamento di Macondo (si vede una volta sola)
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll project-token macondo | grep '^lmb_'

parole: ## Carica i lemmi dell'archivio nel database locale (FILE=data/archivio/lemmi-10000.tsv); ricaricabile
	@test -f "$(or $(FILE),data/archivio/lemmi-10000.tsv)" || { echo "File non trovato."; exit 1; }
	@docker cp "$(or $(FILE),data/archivio/lemmi-10000.tsv)" $(API_CT):/tmp/parole.tsv
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-words /tmp/parole.tsv

FORME ?= ../Limbas-riservato/sassarese-standard.tsv

forme: ## Carica le forme in sassarese dallo standard ortografico (file riservato fuori dal repository, FORME=...); ricaricabile
	@test -f "$(FORME)" || { echo "File non trovato: $(FORME)."; exit 1; }
	@docker cp "$(FORME)" $(API_CT):/tmp/forme.tsv
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-forms /tmp/forme.tsv sdc

FRASARIO ?= ../Limbas-riservato/frasario-sassarese.tsv

frasario: ## Carica i modi di dire dello standard ortografico (proprietà riservata, file fuori dal repository: solo in locale); ricaricabile
	@test -f "$(FRASARIO)" || { echo "File non trovato: $(FRASARIO) (sta fuori dal repository)."; exit 1; }
	@docker cp "$(FRASARIO)" $(API_CT):/tmp/frasario.tsv
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-sayings /tmp/frasario.tsv sdc

LINGUE_WIKIMEDIA := src sro nuorese sdc sdn algherese tabarchino

forme-wikimedia: ## Carica le forme Wikimedia (CC BY-SA 4.0) delle sette lingue (dopo 'make parole'); ricaricabile
	@for l in $(LINGUE_WIKIMEDIA); do \
	  docker cp "data/archivio/wikimedia/$$l.tsv" "$(API_CT):/tmp/wikimedia-$$l.tsv" || exit 1; \
	  printf '%-11s ' "$$l"; $(COMPOSE) exec -T -e Logging__LogLevel__Microsoft.EntityFrameworkCore=Warning api dotnet Limbas.Api.dll load-forms "/tmp/wikimedia-$$l.tsv" "$$l" || exit 1; \
	done

CORSO ?= data/corsi/lezione-1

corso: ## Carica una lezione dei corsi come schede (CORSO=data/corsi/lezione-1), dopo 'make parole'; ricaricabile
	@test -d "$(CORSO)" || { echo "Cartella non trovata: $(CORSO)."; exit 1; }
	@docker exec -u root $(API_CT) sh -c 'rm -rf /tmp/corso && mkdir /tmp/corso' && docker cp "$(CORSO)" $(API_CT):/tmp/corso/
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-course "/tmp/corso/$(notdir $(patsubst %/,%,$(CORSO)))"

CULTURA ?= data/cultura

cultura: ## Carica i contenuti di «Cultura» (CULTURA=data/cultura: cartella o file .json); ricaricabile, un elemento tolto dal file si spegne
	@test -e "$(CULTURA)" || { echo "Non trovato: $(CULTURA)."; exit 1; }
	@docker exec -u root $(API_CT) sh -c 'rm -rf /tmp/cultura && mkdir /tmp/cultura' && docker cp "$(CULTURA)" $(API_CT):/tmp/cultura/
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-culture "/tmp/cultura/$(notdir $(patsubst %/,%,$(CULTURA)))"

SORGENTE := $(or $(FILE),data/demo/macondo-source.json)

carica: ## Carica le frasi di prova:  TOKEN=lmb_... make carica  [FILE=...]; FORCE=1 forza, dal contenitore e senza token
ifdef FORCE
	@docker cp "$(SORGENTE)" $(API_CT):/tmp/sorgente.json
	@$(COMPOSE) exec -T api dotnet Limbas.Api.dll load-source macondo /tmp/sorgente.json --force
else
	@test -n "$(TOKEN)" || { echo "Manca TOKEN: prima 'make token'."; exit 1; }
	@printf 'Authorization: Bearer %s\n' "$(TOKEN)" | curl -sS --fail-with-body -X PUT \
	  "$(SITO)/api/v1/projects/macondo/source" \
	  -H @- -H "Content-Type: application/json" \
	  --data-binary @$(SORGENTE) -w "\nHTTP %{http_code}\n"
endif

prove-su: ## Ambiente degli E2E: lo ricrea da zero, con i suoi volumi (mai limbas_dev)
	@test "$(AMBIENTE)" = dev || { echo "prove-su si lancia senza AMBIENTE."; exit 1; }
	$(PROVE) down --volumes --remove-orphans
	$(PROVE) up -d --build

prove-giu: ## Ferma l'ambiente degli E2E e ne butta i dati
	$(PROVE) down --volumes --remove-orphans

e2e: ## Prove nel browser (Playwright) sull'ambiente delle prove, ricreato da zero dal global-setup: il cluster vero non si tocca
	cd e2e && npm ci && npx playwright install chromium webkit && npx playwright test

backup: ## Copia del database locale (BACKUP_DIR, predefinito ./backups); produzione: deploy/PRODUZIONE.md
	deploy/backup/backup.sh

ripristino-prova: ## Prova di ripristino di una copia:  FILE=backups/limbas-....dump
	@test -n "$(FILE)" || { echo "Manca FILE: la copia da provare."; exit 1; }
	deploy/backup/restore-test.sh "$(FILE)"

pulisci-prove: ## Toglie gli account di prova (@esempio.it) e ciò che ne dipende, dopo una copia (PROVA=1: conta soltanto). Leggere deploy/pulizia/pulisci-prove.sql
	deploy/pulizia/pulisci-prove.sh

urls:
	@echo ""
	@echo "  Sito pubblico      http://limbas.localhost"
	@echo "  API                http://api.limbas.localhost"
	@echo "  Database           http://db.limbas.localhost   (adminer)"
	@echo "  Posta in uscita    http://mail.limbas.localhost (mailpit)"
	@echo "  Postgres diretto   localhost:$${DB_PORT:-15433}"
	@echo ""
