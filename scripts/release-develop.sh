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
#   scripts/release-develop.sh --sha <sha>     # forza lo sha (default: HEAD); con --deploy-only serve per tornare a uno sha già rilasciato
#   scripts/release-develop.sh --force-build   # ricostruisce tutto, niente skip
#   scripts/release-develop.sh --skip-backup   # deploy senza backup
#   scripts/release-develop.sh --dry-run       # stampa cosa farebbe per ogni immagine, senza costruire né caricare
#
# Per ogni immagine la chiave è lo sha256 (16 caratteri) degli hash git (HEAD:<percorso>) dei suoi sorgenti,
# del Dockerfile e della piattaforma. Se `src-<chiave>` esiste già su GHCR, l'immagine viene solo ritaggata.
# Con modifiche non salvate (commit) nei sorgenti di un'immagine si costruisce, il tag `src-` NON si carica e il deploy si rifiuta.
#
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$REPO_ROOT"

# --- config -----------------------------------------------------------------
# shellcheck disable=SC1091
[ -f "$SCRIPT_DIR/.deploy.env" ] && source "$SCRIPT_DIR/.deploy.env"

ANY_DIRTY=false
REGISTRY="ghcr.io"
PLATFORM="linux/amd64"   # il server è x86: l'immagine del database lo è soltanto

SKIP_TESTS=false
SKIP_BACKUP=false
BUILD_ONLY=false
DEPLOY_ONLY=false
FORCE_BUILD=false
DRY_RUN=false
SHA="$(git rev-parse HEAD)"

while [ $# -gt 0 ]; do
  case "$1" in
    --skip-tests) SKIP_TESTS=true ;;
    --skip-backup) SKIP_BACKUP=true ;;
    --build-only) BUILD_ONLY=true ;;
    --deploy-only) DEPLOY_ONLY=true ;;
    --force-build) FORCE_BUILD=true ;;
    --dry-run) DRY_RUN=true ;;
    --sha) SHA="${2:?--sha vuole un valore}"; shift ;;
    -h|--help) sed -n '2,36p' "$0"; exit 0 ;;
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
GHCR_USER="${GHCR_USER:-$OWNER}"

# sha256 su macOS (shasum) e su Linux (sha256sum)
hash256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum; else shasum -a 256; fi; }

# nome:Dockerfile:contesto:percorsi-sorgente
#   Il contesto è sempre la radice del repository. I percorsi (separati da spazio) determinano il contenuto
#   dell'immagine: se un'immagine comincia a dipendere da un altro percorso, aggiungilo qui, altrimenti le sue
#   modifiche verrebbero saltate.
IMAGES=(
  "limbas-api:backend/Limbas.Api/Dockerfile:.:backend data/seed/comuni-sardegna.tsv data/archivio/esempi-significati.tsv .dockerignore"
  "limbas-web:web/Dockerfile:.:web .dockerignore"
  "limbas-gate:deploy/gate/Dockerfile:.:deploy/gate web/public/fonts .dockerignore"
  "limbas-db:deploy/postgres/Dockerfile:.:deploy/postgres .dockerignore"
  "limbas-proxy:deploy/caddy/Dockerfile.proxy:.:deploy/caddy/Caddyfile.proxy deploy/caddy/riservato.caddy .dockerignore"
)

BRANCH="$(git rev-parse --abbrev-ref HEAD)"
[ "$BRANCH" = "develop" ] || echo "⚠  Non sei su 'develop' (sei su '$BRANCH'): rilascerai lo stato di $SHA."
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

  BUILT=0
  RETAGGED=0
  for entry in "${IMAGES[@]}"; do
    IFS=':' read -r name dockerfile context paths <<< "$entry"
    ref="${IMAGE_PREFIX}/${name}"

    # shellcheck disable=SC2086  # $paths va diviso per parole di proposito
    KEY="$({
      for p in $paths; do git rev-parse "HEAD:$p"; done
      echo "$dockerfile"
      echo "$PLATFORM"
    } | hash256 | cut -c1-16)"

    # shellcheck disable=SC2086
    DIRTY=false
    [ -n "$(git status --porcelain --untracked-files=no -- $paths)" ] && DIRTY=true
    $DIRTY && ANY_DIRTY=true

    ACTION=build
    if ! $FORCE_BUILD && ! $DIRTY && \
       docker buildx imagetools inspect "${ref}:src-${KEY}" >/dev/null 2>&1; then
      ACTION=retag
    fi

    if $DRY_RUN; then
      echo "$name key=$KEY dirty=$DIRTY -> $ACTION"
      continue
    fi

    if [ "$ACTION" = retag ]; then
      log "$name invariata, ritaggata (src-$KEY)"
      docker buildx imagetools create \
        --tag "${ref}:develop" --tag "${ref}:${SHA}" "${ref}:src-${KEY}"
      RETAGGED=$((RETAGGED + 1))
      continue
    fi

    TAGS=(--tag "${ref}:develop" --tag "${ref}:${SHA}")
    if $DIRTY; then
      echo "⚠  $name: sorgenti con modifiche non salvate in un commit, il tag src-$KEY NON viene caricato."
    else
      TAGS+=(--tag "${ref}:src-${KEY}")
    fi
    log "Build e push di $name"
    docker buildx build \
      --platform "$PLATFORM" \
      --file "$dockerfile" \
      "${TAGS[@]}" \
      --push \
      "$context"
    BUILT=$((BUILT + 1))
  done
  $DRY_RUN || echo "✔ Immagini con tag :develop e :${SHA}: $BUILT costruite, $RETAGGED invariate (ritaggate)"
fi

$DRY_RUN && exit 0

# --- 3. backup + 4. deploy --------------------------------------------------
if ! $BUILD_ONLY; then
  [ -n "${LIMBAS_SSH_HOST:-}" ] || die "LIMBAS_SSH_HOST mancante: su quale server devo rilasciare? (scripts/.deploy.env)"
  [[ "$SHA" =~ ^[0-9a-f]{40}$ ]] || die "Lo sha deve essere un commit intero (40 cifre esadecimali): $SHA"
  # Il tag dello sha deve corrispondere al codice di quel commit: con modifiche non salvate nei sorgenti non si rilascia.
  ! $ANY_DIRTY || die "Ci sono modifiche non salvate in un commit nei sorgenti delle immagini: fai il commit, poi rilascia (il server esegue l'immagine di uno sha preciso)."

  # Il server esegue le immagini di QUELLO sha: devono esserci tutte, altrimenti il deploy si fermerebbe a metà.
  log "Controllo che le immagini di ${SHA:0:12} ci siano"
  for entry in "${IMAGES[@]}"; do
    name="${entry%%:*}"
    docker buildx imagetools inspect "${IMAGE_PREFIX}/${name}:${SHA}" >/dev/null 2>&1 \
      || die "Manca ${IMAGE_PREFIX}/${name}:${SHA}: costruiscila prima (senza --deploy-only) o scegli uno sha già rilasciato."
  done

  if $SKIP_BACKUP; then
    echo "⚠  Backup saltato (--skip-backup)."
  elif [ -n "${LIMBAS_BACKUP_CMD:-}" ]; then
    log "Backup prima del deploy"
    bash -c "$LIMBAS_BACKUP_CMD" || die "Backup fallito: deploy NON avviato (--skip-backup per forzarlo)"
  else
    echo "⚠  Nessun backup: LIMBAS_BACKUP_CMD non è impostato. Le migration girano all'avvio dell'API."
  fi

  # Si copia il compose, si scrive lo sha usato nel .env del server (LIMBAS_TAG) e si aggiornano i contenitori: le migration girano
  # all'avvio dell'API. Il .env si riscrive in un file nuovo e si sostituisce, mai a pezzi. Lo sha precedente resta in rilasci.log:
  # per tornare indietro basta rimettere uno sha di quell'elenco in LIMBAS_TAG (limbas-config LIMBAS_TAG <sha>, poi limbas-riavvia).
  VMDIR="${LIMBAS_VM_DIR:-limbas}"
  log "Aggiorno il server ($LIMBAS_SSH_HOST) allo sha ${SHA:0:12}"
  scp -q deploy/docker-compose.vm.yml "$LIMBAS_SSH_HOST:$VMDIR/docker-compose.yml"
  ssh -o BatchMode=yes "$LIMBAS_SSH_HOST" "cd $VMDIR && test -f .env && umask 077 \
    && prima=\$(grep '^LIMBAS_TAG=' .env | cut -d= -f2- | tr -d \"'\") \
    && { grep -v '^LIMBAS_TAG=' .env > .env.nuovo || true; } && printf 'LIMBAS_TAG=%s\n' '$SHA' >> .env.nuovo && chmod 600 .env.nuovo && mv .env.nuovo .env \
    && printf '%s %s (prima: %s)\n' \"\$(date -u +%FT%TZ)\" '$SHA' \"\${prima:-nessuno}\" >> rilasci.log \
    && docker compose pull --quiet && docker compose up -d --remove-orphans && docker image prune -f >/dev/null \
    && docker compose ps --format 'table {{.Service}}\t{{.Status}}'" \
    || die "L'aggiornamento del server è fallito (il .env potrebbe già dire il nuovo sha: guarda rilasci.log)"
  echo "✔ Server aggiornato allo sha $SHA. Le migration si applicano all'avvio dell'API."

  if [ -n "${LIMBAS_HEALTH_URL:-}" ]; then
    log "Attendo che il sito risponda (fino a 5 minuti)"
    for _ in $(seq 1 30); do
      if [ "$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$LIMBAS_HEALTH_URL" || true)" = 200 ]; then
        echo "✔ $LIMBAS_HEALTH_URL risponde 200"; break
      fi
      sleep 10
    done
    [ "$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$LIMBAS_HEALTH_URL" || true)" = 200 ] \
      || echo "⚠  Non risponde ancora: guarda i log con limbas-log."
  fi
fi

log "Fatto"
