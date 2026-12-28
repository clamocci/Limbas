#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Sul server, con sudo: l'utente di amministrazione torna a chiedere la password per sudo (via le righe NOPASSWD). Ripetibile.
#   sudo passwd limbas                                   # prima: una password lunga, nel gestore di password
#   sudo bash 03-togli-sudo-senza-password.sh limbas     # SI ANNULLA DA SOLO dopo 5 minuti se non confermi
#   (in un SECONDO terminale)  sudo -k; sudo true        # deve chiedere la password e accettarla
#   sudo bash 03-togli-sudo-senza-password.sh conferma
# Da lanciare solo dopo che il rilascio usa l'utente limbas-rilascio (l'utente di prima non ne ha più bisogno).
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Serve sudo." >&2; exit 1; }
TIMER=limbas-sudo-annulla
COPIA=/root/sudoers-prima-di-limbas           # com'era la prima volta: non si riscrive mai
ULTIMA=/root/sudoers-prima-dell-ultima-volta   # com'era prima dell'ultimo lancio: la usa l'annullamento

if [ "${1:-}" = conferma ]; then
  systemctl stop "$TIMER.timer" 2>/dev/null || { echo "Niente in attesa (tempo scaduto? rilancia lo script)." >&2; exit 1; }
  echo "✔ Confermato. La copia originale resta in $COPIA."; exit 0
fi
if [ "${1:-}" = annulla ]; then
  cp -a "$ULTIMA/." /etc/sudoers.d/; echo "✔ sudoers rimesso com'era."; exit 0
fi

U="${1:-${SUDO_USER:-limbas}}"
id "$U" >/dev/null
[ "$(passwd -S "$U" | awk '{print $2}')" = P ] || { echo "$U non ha una password: resterebbe senza sudo. Prima: sudo passwd $U" >&2; exit 1; }
usermod -aG sudo "$U"

[ -e "$COPIA" ] || cp -a /etc/sudoers.d "$COPIA"
# Con un annullamento in attesa i file sono già modificati: vale la copia di allora.
systemctl is-active --quiet "$TIMER.timer" || { rm -rf "$ULTIMA"; cp -a /etc/sudoers.d "$ULTIMA"; }
systemctl stop "$TIMER.timer" 2>/dev/null || true
systemctl reset-failed "$TIMER.timer" "$TIMER.service" 2>/dev/null || true
systemd-run --unit="$TIMER" --on-active=300 /bin/bash "$(readlink -f "$0")" annulla >/dev/null

for f in /etc/sudoers.d/*; do
  [ -f "$f" ] || continue
  sed -i -E "s/^([[:space:]]*${U}[[:space:]].*NOPASSWD.*)$/# tolto da Limbas: \1/" "$f"
done
visudo -c >/dev/null || { cp -a "$ULTIMA/." /etc/sudoers.d/; echo "sudoers non valido: rimesso com'era." >&2; exit 1; }
if grep -q NOPASSWD <<< "$(sudo -l -U "$U")"; then
  echo "⚠  Restano regole NOPASSWD per $U (per gruppo o in /etc/sudoers): «sudo -l -U $U»."
fi
echo "Ora, in un secondo terminale come $U:   sudo -k; sudo true"
echo "Se accetta la password:  sudo bash $0 conferma"
echo "Altrimenti aspetta 5 minuti: torna come prima."
