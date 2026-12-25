#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Sul server (Debian/Ubuntu), con sudo: firewall, sshd, aggiornamenti, pulizia. Ripetibile.
#   sudo bash 02-indurisci.sh            applica; firewall e sshd si ANNULLANO DA SOLI dopo 5 minuti se non confermi
#   sudo bash 02-indurisci.sh conferma   dopo aver provato, da un SECONDO terminale, che si entra ancora
#   sudo bash 02-indurisci.sh annulla    torna indietro subito
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Serve sudo." >&2; exit 1; }
CONF=/etc/ssh/sshd_config.d/00-limbas.conf
TIMER=limbas-annulla

ricarica_ssh() { systemctl reload ssh 2>/dev/null || systemctl reload sshd; }
# Se il firewall era già acceso prima dell'ultimo «applica», l'annullamento non lo spegne.
ACCESO=/root/.limbas-ufw-era-acceso
annulla() { [ -e "$ACCESO" ] || ufw --force disable >/dev/null; rm -f "$CONF"; ricarica_ssh; }

case "${1:-applica}" in
  conferma)
    systemctl stop "$TIMER.timer" 2>/dev/null || { echo "Non c'era niente in attesa di conferma (il tempo è scaduto? rilancia lo script)." >&2; exit 1; }
    echo "✔ Confermato."; exit 0 ;;
  annulla) systemctl stop "$TIMER.timer" 2>/dev/null || true; annulla; echo "✔ Configurazione di sshd tolta; firewall come prima."; exit 0 ;;
  applica) ;;
  *) echo "Uso: 02-indurisci.sh [conferma|annulla]" >&2; exit 2 ;;
esac

export DEBIAN_FRONTEND=noninteractive
apt-get update
# Docker non si aggiorna qui: riavvierebbe i contenitori (si trattiene solo per la durata dello script; needrestart solo elenca).
trattenuti=()
for p in docker-ce docker-ce-cli containerd.io docker.io containerd runc docker-compose-plugin docker-buildx-plugin; do
  [ "$(dpkg-query -W -f='${db:Status-Status}' "$p" 2>/dev/null)" = installed ] || continue
  grep -qx "$p" <<< "$(apt-mark showhold)" || trattenuti+=("$p")
done
rilascia_docker() { [ "${#trattenuti[@]}" -eq 0 ] || apt-mark unhold "${trattenuti[@]}" >/dev/null; }
trap rilascia_docker EXIT
[ "${#trattenuti[@]}" -eq 0 ] || apt-mark hold "${trattenuti[@]}" >/dev/null
export NEEDRESTART_MODE=l
apt-get -y upgrade
apt-get -y install ufw unattended-upgrades age rsync curl python3
printf 'APT::Periodic::Update-Package-Lists "1";\nAPT::Periodic::Unattended-Upgrade "1";\n' > /etc/apt/apt.conf.d/20auto-upgrades

# Ciò che resta dei passaggi vecchi, e le immagini che nessun contenitore usa da più di un mese.
casa="$(getent passwd "${SUDO_USER:-limbas}" | cut -d: -f6)"
rm -f "$casa/limbas/.env.prima-ruoli"
command -v docker >/dev/null && docker image prune -af --filter "until=720h" >/dev/null || true

# Le porte di ssh vere, lette da sshd: non si chiude mai la porta da cui si sta entrando.
porte="$(sshd -T | awk '$1=="port"{print $2}')"
[ -n "$porte" ] || { echo "Non riesco a leggere la porta di sshd: non tocco il firewall." >&2; exit 1; }

# Lo stato di prima del firewall; con un annullamento già in attesa vale quello registrato allora.
if ! systemctl is-active --quiet "$TIMER.timer"; then
  if grep -q '^Status: active' <<< "$(LC_ALL=C ufw status)"; then touch "$ACCESO"; else rm -f "$ACCESO"; fi
fi
systemctl stop "$TIMER.timer" 2>/dev/null || true
systemctl reset-failed "$TIMER.timer" "$TIMER.service" 2>/dev/null || true
systemd-run --unit="$TIMER" --on-active=300 /bin/bash "$(readlink -f "$0")" annulla >/dev/null

ufw default deny incoming >/dev/null
ufw default allow outgoing >/dev/null
for p in $porte; do ufw allow "$p/tcp" >/dev/null; done
ufw allow 80/tcp >/dev/null
ufw allow 443/tcp >/dev/null
ufw --force enable
# Nota: le porte pubblicate da Docker passano comunque (solo 80 e 443 di `tls`).

# Root si limita solo se oggi entra anche con la password («yes»): un divieto più stretto già in vigore non va allentato.
root_oggi="$(sshd -T | awk '$1=="permitrootlogin"{print $2}')"
if grep -qs '^PermitRootLogin ' "$CONF"; then root_oggi=yes; fi     # la riga l'avevamo scritta noi: resta
{
  echo "# Scritto da scripts/vm/server/02-indurisci.sh"
  echo "X11Forwarding no"
  echo "AllowTcpForwarding no"
  echo "AllowAgentForwarding no"
  echo "AllowStreamLocalForwarding no"
  echo "PermitTunnel no"
  echo "MaxAuthTries 4"
  # Le password si spengono solo se chi lancia lo script ha già una chiave: altrimenti resterebbe fuori.
  if [ -s "$casa/.ssh/authorized_keys" ]; then
    echo "PasswordAuthentication no"
    echo "KbdInteractiveAuthentication no"
    [ "$root_oggi" != yes ] || echo "PermitRootLogin prohibit-password"
  fi
} > "$CONF"
[ -s "$casa/.ssh/authorized_keys" ] || echo "⚠  Nessuna chiave in $casa/.ssh/authorized_keys: le password restano accese."
sshd -t || { rm -f "$CONF"; echo "La configurazione di sshd non passa il controllo: tolta." >&2; exit 1; }
ricarica_ssh

echo
echo "ADESSO, senza chiudere questa sessione: apri un altro terminale ed entra sul server."
echo "Se entri:     sudo bash $0 conferma"
echo "Se non entri: aspetta 5 minuti, firewall e sshd tornano come prima."
[ ! -f /var/run/reboot-required ] || echo "⚠  Serve un riavvio (kernel aggiornato): dopo la conferma, sudo reboot."
