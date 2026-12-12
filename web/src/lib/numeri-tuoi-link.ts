// SPDX-License-Identifier: AGPL-3.0-or-later
// Mostra la voce «I tuoi numeri» nella barra della Revisione solo se la pagina ha qualcosa da dire (statistiche accese, persona curatore).
import { api } from './traduci';
import { domandaPeriodo } from './numeri';

export async function mostraVoceNumeri(voce: HTMLElement | null): Promise<void> {
  if (!voce) return;
  const r = await api('/v1/review/me/numbers' + domandaPeriodo('7g'));
  if (r.ok) voce.hidden = false;
}
