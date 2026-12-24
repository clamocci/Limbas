#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Sul server, con sudo: crea l'utente del rilascio (senza sudo, con un comando solo) e condivide con lui la cartella dello stack.
#   sudo bash 01-utente-rilascio.sh "ssh-ed25519 AAAA… rilascio"   [--stack limbas] [--repo proprietario/nome]
# Ripetibile. Non tocca gli accessi che ci sono: l'utente di oggi continua a funzionare. Va lanciato con accanto `limbas-rilascio`,
# `controlla-compose.py` e `backup.sh` (tutta la cartella scripts/vm/server più deploy/backup/backup.sh: vedi PRODUZIONE.md).
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Serve sudo." >&2; exit 1; }
QUI="$(cd "$(dirname "$0")" && pwd)"

CHIAVE="${1:?Uso: 01-utente-rilascio.sh \"<chiave pubblica>\" [--stack utente] [--repo proprietario/nome]}"; shift
STACK="${SUDO_USER:-limbas}"; REPO=clamocci/Limbas
while [ $# -gt 0 ]; do
  case "$1" in --stack) STACK="$2"; shift ;; --repo) REPO="$2"; shift ;; *) echo "Opzione sconosciuta: $1" >&2; exit 2 ;; esac
  shift
done
[[ "$CHIAVE" =~ ^(ssh-ed25519|ssh-rsa|ecdsa-sha2-nistp256)\ [A-Za-z0-9+/=]+(\ [^\"\\]*)?$ ]] || { echo "Non sembra una chiave pubblica SSH." >&2; exit 2; }
[[ "$REPO" =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] || { echo "Repository non valido." >&2; exit 2; }
casa="$(getent passwd "$STACK" | cut -d: -f6)"
DIR="$casa/limbas"
[ -f "$DIR/.env" ] && [ -f "$DIR/docker-compose.yml" ] || { echo "In $DIR non c'è lo stack (.env e docker-compose.yml). Usa --stack." >&2; exit 1; }
IMMAGINI="$(grep '^LIMBAS_IMAGES=' "$DIR/.env" | cut -d= -f2- | sed "s/[[:space:]]*#.*//; s/'//g")"
[[ "$IMMAGINI" =~ ^ghcr\.io/[a-z0-9_.-]+$ ]] || { echo "LIMBAS_IMAGES nel .env non è ghcr.io/proprietario: $IMMAGINI" >&2; exit 1; }
for f in limbas-rilascio controlla-compose.py backup.sh; do [ -f "$QUI/$f" ] || { echo "Manca $QUI/$f" >&2; exit 1; }; done
command -v curl >/dev/null && command -v python3 >/dev/null || { echo "Servono curl e python3." >&2; exit 1; }

groupadd -f limbas-stack
id limbas-rilascio >/dev/null 2>&1 || useradd --create-home --shell /bin/bash --comment "Rilascio di Limbas" limbas-rilascio
usermod -aG docker,limbas-stack limbas-rilascio
usermod -aG limbas-stack "$STACK"

# La cartella dello stack: del gruppo, con i file nuovi che restano nel gruppo. Nessun altro la legge.
chmod o+x "$casa"
chgrp -R limbas-stack "$DIR"
find "$DIR" -type d -exec chmod 2770 {} +
find "$DIR" -type f -exec chmod g+rw,o-rwx {} +

install -d -o root -g root -m 755 /usr/local/lib/limbas
install -o root -g root -m 755 "$QUI/limbas-rilascio" /usr/local/bin/limbas-rilascio
install -o root -g root -m 644 "$QUI/controlla-compose.py" "$QUI/backup.sh" /usr/local/lib/limbas/
printf 'REPO=%q\nDIR=%q\nIMMAGINI=%q\n' "$REPO" "$DIR" "$IMMAGINI" > /etc/limbas-rilascio.conf
chmod 644 /etc/limbas-rilascio.conf

# La chiave sta in file di root: l'utente del rilascio non può aggiungerne altre né togliere il comando fisso.
casa_r="$(getent passwd limbas-rilascio | cut -d: -f6)"
# Anche la casa è di root (chi la possiede potrebbe spostare .ssh); a Docker serve solo la sua cartella.
install -d -o root -g root -m 755 "$casa_r"
install -d -o limbas-rilascio -g limbas-rilascio -m 700 "$casa_r/.docker"
install -d -o root -g root -m 755 "$casa_r/.ssh"
printf 'restrict,command="/usr/local/bin/limbas-rilascio" %s\n' "$CHIAVE" > "$casa_r/.ssh/authorized_keys"
chown root:root "$casa_r/.ssh/authorized_keys"; chmod 644 "$casa_r/.ssh/authorized_keys"

# La chiave e l'host conosciuto della copia esterna (BACKUP_RSYNC_SSH): in un posto che leggono entrambi gli utenti. La chiave resta di root,
# leggibile dal gruppo: ssh accetta così una chiave che non è di chi la usa.
install -d -o root -g limbas-stack -m 750 /etc/limbas
for f in /etc/limbas/*; do
  [ -f "$f" ] || continue
  chown root:limbas-stack "$f"; chmod 640 "$f"
done

# Se le immagini su GHCR sono private, il nuovo utente deve avere il suo accesso: si copia quello dell'utente dello stack, se c'è.
if [ ! -e "$casa_r/.docker/config.json" ] && grep -qs 'ghcr\.io' "$casa/.docker/config.json"; then
  install -o limbas-rilascio -g limbas-rilascio -m 600 "$casa/.docker/config.json" "$casa_r/.docker/config.json"
  echo "  Copiato l'accesso a ghcr.io di $STACK."
fi

echo "✔ Utente limbas-rilascio pronto. $STACK deve rientrare (nuova sessione) per avere il gruppo limbas-stack."
echo "  Immagini private su ghcr.io senza accesso copiato:  sudo -u limbas-rilascio -H docker login ghcr.io   (token read:packages)"
echo "  Prova dal tuo computer:  ssh -i <chiave privata> limbas-rilascio@<server> limbas-rilascio ping   → limbas-rilascio 1"
