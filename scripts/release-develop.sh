#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
#
# release-develop.sh — rilascia Limbas dal proprio computer, senza GitHub Actions.
# Fa quattro cose, in quest'ordine:
#   1. (opz.) test            -> dotnet test del backend + test del servizio dell'accesso
#   2. build e push immagini  -> ghcr.io/<proprietario>/limbas-{api,web,gate,db,proxy}:{<sha>,develop,src-<chiave>}
#      (le immagini il cui sorgente non è cambiato NON si ricostruiscono: si ritaggano su GHCR)
#   3. (opz.) backup          -> il comando che metti in LIMBAS_BACKUP_CMD; se fallisce il deploy non parte
#      (le migration girano all'avvio dell'API)
#   4. deploy                 -> sul server (SSH): copia il compose, SCRIVE LO SHA RILASCIATO nel .env (LIMBAS_TAG), `docker compose pull && up -d`
#      Il server esegue sempre l'immagine di uno sha preciso, mai un tag mobile; gli sha rilasciati restano in ~/limbas/rilasci.log.
#
# Questo file è pubblico: NON contiene indirizzi, utenti, token né segreti. Tutto ciò che è tuo sta in
# scripts/.deploy.env (non versionato, vedi scripts/.deploy.env.example) o nelle variabili d'ambiente:
#   GHCR_OWNER            proprietario delle immagini su GHCR, minuscolo (se manca: il proprietario di `origin`)
#   GHCR_USER             nome per il login a GHCR (se manca: GHCR_OWNER); conta il token, non il nome
#   GHCR_TOKEN            token GitHub con il solo permesso `write:packages`, SOLO su questo computer (sul server, se serve, un token `read:packages`)
#   LIMBAS_SSH_HOST       voce di ~/.ssh/config del server
#   LIMBAS_VM_DIR         (opz.) cartella sul server (predefinita: limbas, nella casa dell'utente)
#   LIMBAS_BACKUP_CMD     (opz.) comando che fa il backup prima del deploy, da lanciare su questo computer
#   LIMBAS_HEALTH_URL     (opz.) indirizzo dello stato di salute (…/api/health): dopo il deploy si aspetta che risponda 200
#
# Uso:
#   scripts/release-develop.sh                 # test + build e push + backup + deploy (dello sha di HEAD)
#   scripts/release-develop.sh --skip-tests    # salta i test
#   scripts/release-develop.sh --build-only    # solo build e push, senza deploy
#   scripts/release-develop.sh --deploy-only   # solo backup e deploy (le immagini dello sha devono essere già su GHCR)
#   scripts/release-develop.sh --deploy-only --sha <sha>   # rollback: rimette uno sha già rilasciato (compose e immagini di quello sha)
#   scripts/release-develop.sh --deploy-only --sha <sha> --dopo-scambio
#                                              # rollback a prima della conversione del database, a nomi GIÀ scambiati (deploy/PRODUZIONE.md)
#   scripts/release-develop.sh --force-build   # ricostruisce tutto, niente skip
#   scripts/release-develop.sh --skip-backup   # deploy senza backup
#   scripts/release-develop.sh --dry-run       # stampa cosa farebbe per ogni immagine, senza costruire né caricare
#
# Per ogni immagine la chiave è lo sha256 (16 caratteri) degli hash git (HEAD:<percorso>) dei suoi sorgenti,
# del Dockerfile (con i digest delle basi), della piattaforma e della settimana dell'anno. Se `src-<chiave>` esiste già su GHCR, l'immagine
# viene solo ritaggata; alla settimana nuova si ricostruisce, così prende i pacchetti di sistema aggiornati.
# Al server va anche il digest di ogni immagine (LIMBAS_DIGEST_*): ciò che gira non cambia se un tag viene riscritto.
# Se sul server c'è l'utente del rilascio (scripts/vm/server), si parla solo il suo comando: il compose lo prende lui da GitHub, da `main`.
# Le immagini si costruiscono da una copia pulita del commit (git archive): corrispondono allo sha, mai al lavoro non salvato.
#
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$REPO_ROOT"

# --- config -----------------------------------------------------------------
# shellcheck disable=SC1091
[ -f "$SCRIPT_DIR/.deploy.env" ] && source "$SCRIPT_DIR/.deploy.env"

REGISTRY="ghcr.io"
PLATFORM="linux/amd64"   # il server è x86: l'immagine del database lo è soltanto

SKIP_TESTS=false
SKIP_BACKUP=false
BUILD_ONLY=false
DEPLOY_ONLY=false
FORCE_BUILD=false
DRY_RUN=false
DOPO_SCAMBIO=false
SHA="$(git rev-parse HEAD)"

while [ $# -gt 0 ]; do
  case "$1" in
    --skip-tests) SKIP_TESTS=true ;;
    --skip-backup) SKIP_BACKUP=true ;;
    --build-only) BUILD_ONLY=true ;;
    --deploy-only) DEPLOY_ONLY=true ;;
    --force-build) FORCE_BUILD=true ;;
    --dry-run) DRY_RUN=true ;;
    --dopo-scambio) DOPO_SCAMBIO=true ;;
    --sha) SHA="${2:?--sha vuole un valore}"; shift ;;
    -h|--help) sed -n '2,43p' "$0"; exit 0 ;;
    *) echo "Opzione sconosciuta: $1" >&2; exit 2 ;;
  esac
  shift
done

log() { printf '\n\033[1;36m=== %s ===\033[0m\n' "$*"; }
die() { printf '\033[1;31mERRORE: %s\033[0m\n' "$*" >&2; exit 1; }

# Proprietario delle immagini: GHCR vuole il minuscolo. Se non è scritto, è quello del repository `origin`.
OWNER="${GHCR_OWNER:-}"
if [ -z "$OWNER" ]; then
  OWNER="$(git remote get-url origin 2>/dev/null | sed -E 's#^.*[:/]([^/]+)/[^/]+$#\1#' || true)"
fi
OWNER="$(printf '%s' "$OWNER" | tr '[:upper:]' '[:lower:]')"
[ -n "$OWNER" ] || die "GHCR_OWNER mancante e non si ricava da 'origin' (impostalo in scripts/.deploy.env)"
IMAGE_PREFIX="${REGISTRY}/${OWNER}"
SHA="$(git rev-parse --verify "${SHA}^{commit}" 2>/dev/null)" || die "Commit sconosciuto: $SHA"
# Si costruisce (e si prova) sempre HEAD: un altro sha si può solo rilasciare, se le sue immagini ci sono già (--deploy-only: è il rollback).
if ! $DEPLOY_ONLY && [ "$SHA" != "$(git rev-parse HEAD)" ]; then
  die "--sha diverso da HEAD vale solo con --deploy-only (tornare a un rilascio già fatto). Per costruire un altro commit, fai il checkout."
fi
GHCR_USER="${GHCR_USER:-$OWNER}"

# sha256 su macOS (shasum) e su Linux (sha256sum)
hash256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum; else shasum -a 256; fi; }

# nome:Dockerfile:contesto:percorsi-sorgente
#   Il contesto è sempre la radice del repository. I percorsi (separati da spazio) determinano il contenuto
#   dell'immagine: se un'immagine comincia a dipendere da un altro percorso, aggiungilo qui, altrimenti le sue
#   modifiche verrebbero saltate.
IMAGES=(
  "limbas-api:backend/Limbas.Api/Dockerfile:.:backend data/seed/comuni-sardegna.tsv data/archivio/esempi-significati.tsv .dockerignore"
  "limbas-web:web/Dockerfile:.:web deploy/caddy/build .dockerignore"
  "limbas-gate:deploy/gate/Dockerfile:.:deploy/gate web/public/fonts .dockerignore"
  "limbas-db:deploy/postgres/Dockerfile:.:deploy/postgres .dockerignore"
  "limbas-proxy:deploy/caddy/Dockerfile.proxy:.:deploy/caddy/Dockerfile.proxy deploy/caddy/build deploy/caddy/Caddyfile.proxy deploy/caddy/riservato.caddy .dockerignore"
)

BRANCH="$(git rev-parse --abbrev-ref HEAD)"
[ "$BRANCH" = "develop" ] || echo "⚠  Non sei su 'develop' (sei su '$BRANCH'): rilascerai lo stato di $SHA."
if ! $DEPLOY_ONLY && [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  echo "⚠  Ci sono modifiche non salvate in un commit: le immagini si costruiscono dal commit ${SHA:0:12}, non dal tuo lavoro, e i test girano sul lavoro."
fi

# --- 1. test ----------------------------------------------------------------
if ! $DEPLOY_ONLY && ! $SKIP_TESTS && ! $DRY_RUN; then
  log "Test del servizio dell'accesso"
  node --test deploy/gate/test/*.test.mjs
  log "Test del backend"
  dotnet test backend/Limbas.slnx --nologo -v q
fi

# --- 2. build e push --------------------------------------------------------
if ! $DEPLOY_ONLY; then
  $DRY_RUN || [ -n "${GHCR_TOKEN:-}" ] || \
    die "GHCR_TOKEN mancante (token con write:packages; impostalo in scripts/.deploy.env)"

  if ! $DRY_RUN; then
    log "Login a $REGISTRY come $GHCR_USER"
    printf '%s' "$GHCR_TOKEN" | docker login "$REGISTRY" -u "$GHCR_USER" --password-stdin
  fi

  CTX=
  BUILT=0
  RETAGGED=0
  for entry in "${IMAGES[@]}"; do
    IFS=':' read -r name dockerfile context paths <<< "$entry"
    ref="${IMAGE_PREFIX}/${name}"

    # shellcheck disable=SC2086  # $paths va diviso per parole di proposito
    KEY="$({
      for p in $paths; do git rev-parse "${SHA}:$p"; done
      echo "$dockerfile"
      git rev-parse "${SHA}:$dockerfile"
      date -u +%G-%V
      echo "$PLATFORM"
    } | hash256 | cut -c1-16)"

    ACTION=build
    if ! $FORCE_BUILD && \
       docker buildx imagetools inspect "${ref}:src-${KEY}" >/dev/null 2>&1; then
      ACTION=retag
    fi

    if $DRY_RUN; then
      echo "$name key=$KEY -> $ACTION"
      continue
    fi

    if [ "$ACTION" = retag ]; then
      log "$name invariata, ritaggata (src-$KEY)"
      docker buildx imagetools create \
        --tag "${ref}:develop" --tag "${ref}:${SHA}" "${ref}:src-${KEY}"
      RETAGGED=$((RETAGGED + 1))
      continue
    fi

    TAGS=(--tag "${ref}:develop" --tag "${ref}:${SHA}" --tag "${ref}:src-${KEY}")
    # Si costruisce da una copia pulita del commit (git archive): l'immagine corrisponde allo sha, non al lavoro in corso né a file non tracciati.
    if [ -z "$CTX" ]; then
      CTX="$(mktemp -d)"; trap 'rm -rf "$CTX"' EXIT
      git archive "$SHA" | tar -x -C "$CTX"
    fi
    log "Build e push di $name"
    docker buildx build \
      --pull \
      --platform "$PLATFORM" \
      --file "$CTX/$dockerfile" \
      "${TAGS[@]}" \
      --push \
      "$CTX/$context"
    BUILT=$((BUILT + 1))
  done
  $DRY_RUN || echo "✔ Immagini con tag :develop e :${SHA}: $BUILT costruite, $RETAGGED invariate (ritaggate)"
fi

$DRY_RUN && exit 0

# --- 3. backup + 4. deploy --------------------------------------------------
if ! $BUILD_ONLY; then
  [ -n "${LIMBAS_SSH_HOST:-}" ] || die "LIMBAS_SSH_HOST mancante: su quale server devo rilasciare? (scripts/.deploy.env)"
  [[ "$SHA" =~ ^[0-9a-f]{40}$ ]] || die "Lo sha deve essere un commit intero (40 cifre esadecimali): $SHA"

  # Compose e immagini sono quelli di QUELLO sha (così il rollback torna davvero a come era), non quelli del lavoro in corso.
  COMPOSE_SHA="$(git show "${SHA}:deploy/docker-compose.vm.yml")" || die "Il commit ${SHA:0:12} non ha deploy/docker-compose.vm.yml"
  NOMI=()
  while IFS= read -r n; do NOMI+=("$n"); done < <(printf '%s\n' "$COMPOSE_SHA" | grep -oE 'limbas-[a-z]+:\$\{LIMBAS_TAG' | sed -E 's/:.*//' | sort -u)
  [ "${#NOMI[@]}" -gt 0 ] || die "Nel compose di ${SHA:0:12} non trovo le immagini di Limbas"
  # Il server esegue le immagini di QUELLO sha: devono esserci tutte, altrimenti il deploy si fermerebbe a metà.
  log "Controllo che le immagini di ${SHA:0:12} ci siano"
  for name in "${NOMI[@]}"; do
    docker buildx imagetools inspect "${IMAGE_PREFIX}/${name}:${SHA}" >/dev/null 2>&1 \
      || die "Manca ${IMAGE_PREFIX}/${name}:${SHA}: costruiscila prima (senza --deploy-only) o scegli uno sha già rilasciato."
  done

  # I digest delle immagini di quello sha.
  DIGEST=()
  for name in "${NOMI[@]}"; do
    d="$(docker buildx imagetools inspect --format '{{.Manifest.Digest}}' "${IMAGE_PREFIX}/${name}:${SHA}" 2>/dev/null)" || d=
    [[ "$d" =~ ^sha256:[0-9a-f]{64}$ ]] || die "Non riesco a leggere il digest di ${IMAGE_PREFIX}/${name}:${SHA}"
    DIGEST+=("${name#limbas-}=$d")
  done

  # Si entra con l'utente del rilascio? Allora sul server c'è un comando solo, che fa tutto da sé (controlli compresi).
  UTENTE_RILASCIO=false
  [ "$(ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" limbas-rilascio ping 2>/dev/null || true)" != "limbas-rilascio 1" ] || UTENTE_RILASCIO=true

  # Un commit di prima della conversione del database (senza limbas-migra) con il database convertito non parte: ci si ferma prima di toccare
  # qualunque cosa. Dopo lo scambio dei nomi il database torna con le regole di prima e si passa; se è fermo serve --dopo-scambio.
  if ! $UTENTE_RILASCIO && ! $DOPO_SCAMBIO && ! git cat-file -e "${SHA}:deploy/postgres/comandi/limbas-migra" 2>/dev/null; then
    ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" bash -s -- "${LIMBAS_VM_DIR:-limbas}" <<'CONTROLLO' || die "Il commit ${SHA:0:12} è di prima della conversione del database e l'immagine di allora non può usare quello di adesso: niente è cambiato. Prima scambiare i nomi (deploy/PRODUZIONE.md, «Aggiornare il database», «Tornare all'immagine di prima») e ripetere. Se i nomi sono già scambiati e il database è fermo, aggiungere --dopo-scambio."
cd "$1" || exit 1
regole="$(docker compose exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "select datlocprovider from pg_database where datname = current_database()"' </dev/null 2>/dev/null)"
case "$regole" in
  c) exit 0 ;;    # le regole di prima: mai convertito, o nomi già scambiati
  i) exit 1 ;;
esac
# Il database non risponde: passa solo se il volume non è mai stato convertito (per esempio una conversione fallita).
[ "$(docker compose run --rm --no-deps -T --entrypoint sh db -c 'if [ -e "$PGDATA/limbas-scambiato" ] || [ -e "$PGDATA/limbas-convertito" ]; then echo si; else echo no; fi' </dev/null 2>/dev/null)" = no ]
CONTROLLO
  fi

  if $SKIP_BACKUP; then
    echo "⚠  Backup saltato (--skip-backup)."
  elif [ -n "${LIMBAS_BACKUP_CMD:-}" ]; then
    log "Backup prima del deploy"
    bash -c "$LIMBAS_BACKUP_CMD" || die "Backup fallito: deploy NON avviato (--skip-backup per forzarlo)"
  else
    echo "⚠  Nessun backup: LIMBAS_BACKUP_CMD non è impostato. Le migration girano all'avvio dell'API."
  fi

  RITORNO="Se il database è stato convertito (docker compose logs db | grep limbas-migra), per tornare all'immagine di prima vanno scambiati i nomi: deploy/PRODUZIONE.md, «Aggiornare il database»."

  if $UTENTE_RILASCIO; then
    log "Aggiorno il server ($LIMBAS_SSH_HOST) allo sha ${SHA:0:12} (comando del rilascio)"
    EXTRA=()
    ! $DOPO_SCAMBIO || EXTRA=(dopo-scambio)
    ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" limbas-rilascio rilascia "$SHA" "${DIGEST[@]}" ${EXTRA[@]+"${EXTRA[@]}"} \
      || die "L'aggiornamento del server è fallito (guarda rilasci.log sul server). $RITORNO"
  else
  # Sul server: compose nuovo (il vecchio resta in docker-compose.yml.prec), pull e avvio con LIMBAS_TAG dato a quel solo comando,
  # e SOLO se riescono si scrive lo sha nel .env (copia in .env.bak) e nel log. Se qualcosa fallisce il .env resta com'era,
  # il compose precedente si rimette e il log dice «FALLITO». Per tornare indietro: --deploy-only --sha <sha del log>.
  VMDIR="${LIMBAS_VM_DIR:-limbas}"
  log "Aggiorno il server ($LIMBAS_SSH_HOST) allo sha ${SHA:0:12}"
  printf '%s\n' "$COMPOSE_SHA" | ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" "cat > '$VMDIR/docker-compose.yml.nuovo'" \
    || die "Non riesco a copiare il compose sul server"
  ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" bash -s -- "$VMDIR" "$SHA" "${DIGEST[@]}" <<'REMOTO' || die "L'aggiornamento del server è fallito: il .env è rimasto com'era (guarda rilasci.log sul server). $RITORNO"
set -u
cd "$1" || exit 1
SHA="$2"; shift 2
# Cartella condivisa con l'utente del rilascio: i file restano scrivibili dal gruppo.
MODO=600; umask 077
[ -z "$(find . -maxdepth 0 -group limbas-stack 2>/dev/null)" ] || { MODO=660; umask 007; }
test -r .env || { echo ".env non leggibile in $PWD"; exit 1; }
prima="$(grep '^LIMBAS_TAG=' .env | cut -d= -f2- | tr -d "'")"
ora() { date -u +%FT%TZ; }
fallito() {
  echo "$(ora) $SHA FALLITO: $1 (prima: ${prima:-nessuno})" >> rilasci.log
  # Il database è già stato convertito da questo rilascio (o da uno prima)?
  convertito=
  if docker compose run --rm --no-deps -T --entrypoint sh db -c 'test -e "$PGDATA/limbas-scambiato" || test -e "$PGDATA/limbas-convertito"' </dev/null >/dev/null 2>&1; then convertito=1; fi
  unset LIMBAS_TAG ${!LIMBAS_DIGEST_@}
  if cp docker-compose.yml.prec docker-compose.yml 2>/dev/null; then
    if [ -n "$convertito" ] && ! docker compose run --rm --no-deps -T --entrypoint test db -x /usr/local/bin/limbas-migra </dev/null >/dev/null 2>&1; then
      # shellcheck disable=SC2046  # i nomi dei servizi si passano uno per uno
      docker compose up -d --no-deps $(docker compose config --services </dev/null | grep -vx db) >/dev/null 2>&1 || true
      echo "ATTENZIONE: il database è già convertito e la versione di prima non lo conosce: il suo contenitore resta quello nuovo, il resto torna indietro. NON lanciare «docker compose up -d» a mano: rilascia di nuovo, oppure torna indietro scambiando i nomi (deploy/PRODUZIONE.md, «Aggiornare il database»)." | tee -a rilasci.log >&2
    else
      docker compose up -d >/dev/null 2>&1 || true
    fi
  fi
  echo "FALLITO: $1" >&2; exit 1
}
cp docker-compose.yml docker-compose.yml.prec 2>/dev/null || true
mv docker-compose.yml.nuovo docker-compose.yml
export LIMBAS_TAG="$SHA"
righe=("LIMBAS_TAG=$SHA")
for d in "$@"; do
  nome="LIMBAS_DIGEST_$(printf '%s' "${d%%=*}" | tr '[:lower:]' '[:upper:]')"
  export "$nome=@${d#*=}"
  righe+=("$nome=@${d#*=}")
done
docker compose pull --quiet || fallito "pull"
docker compose up -d --remove-orphans || fallito "up"
# Il .env: le righe di prima meno quelle del rilascio, più quelle nuove.
grep -vE '^LIMBAS_(TAG|DIGEST_[A-Z]+)=' .env > .env.nuovo; rc=$?
[ "$rc" -le 1 ] || { rm -f .env.nuovo; fallito "lettura del .env"; }
attese="$(grep -vcE '^LIMBAS_(TAG|DIGEST_[A-Z]+)=' .env)"
printf '%s\n' "${righe[@]}" >> .env.nuovo
trovate="$(grep -c '' .env.nuovo)"
{ [ -s .env.nuovo ] && [ "$trovate" -eq $((attese + ${#righe[@]})) ]; } || { rm -f .env.nuovo; fallito ".env nuovo incoerente ($trovate righe, attese $((attese + ${#righe[@]})))"; }
chmod "$MODO" .env.nuovo
cp .env .env.bak
mv .env.nuovo .env
echo "$(ora) $SHA ok (prima: ${prima:-nessuno})" >> rilasci.log
docker image prune -f >/dev/null
docker compose ps --format 'table {{.Service}}\t{{.Status}}'
REMOTO
  fi
  echo "✔ Server aggiornato allo sha $SHA. Le migration si applicano all'avvio dell'API."

  if [ -n "${LIMBAS_HEALTH_URL:-}" ]; then
    log "Attendo che il sito risponda (fino a 10 minuti: all'avvio l'API applica le migration)"
    OK=false
    for _ in $(seq 1 60); do
      if [ "$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$LIMBAS_HEALTH_URL" || true)" = 200 ]; then
        echo "✔ $LIMBAS_HEALTH_URL risponde 200"; OK=true; break
      fi
      sleep 10
    done
    $OK || die "$LIMBAS_HEALTH_URL non risponde 200 dopo 10 minuti: guarda i log con limbas-log. Per tornare indietro: --deploy-only --sha <sha precedente> (rilasci.log sul server). $RITORNO"
  fi
fi

log "Fatto"
