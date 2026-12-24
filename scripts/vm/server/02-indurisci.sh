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
annulla() { ufw --force disable >/dev/null; rm -f "$CONF"; ricarica_ssh; }

case "${1:-applica}" in
  conferma)
    systemctl stop "$TIMER.timer" 2>/dev/null || { echo "Non c'era niente in attesa di conferma (il tempo è scaduto? rilancia lo script)." >&2; exit 1; }
    echo "✔ Confermato."; exit 0 ;;
  annulla) systemctl stop "$TIMER.timer" 2>/dev/null || true; annulla; echo "✔ Firewall spento e configurazione di sshd tolta."; exit 0 ;;
  applica) ;;
  *) echo "Uso: 02-indurisci.sh [conferma|annulla]" >&2; exit 2 ;;
esac

export DEBIAN_FRONTEND=noninteractive
apt-get update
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
    echo "PermitRootLogin prohibit-password"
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
