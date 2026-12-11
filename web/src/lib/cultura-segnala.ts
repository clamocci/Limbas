// SPDX-License-Identifier: AGPL-3.0-or-later
// «Segnala un problema» su una poesia, una filastrocca o un canto pubblicati (POST /v1/culture/{id}/report). Solo createElement e textContent.
import { api } from './traduci';
import { mk } from './staff';
import { ROTTE } from './cultura-contributi';

const MOTIVI: [string, string][] = [
  ['spelling', 'C\'è un errore nel testo o nella traduzione'],
  ['rights', 'Non dovrebbe essere qui: i diritti non tornano'],
  ['offensive', 'Contiene offese'],
  ['other', 'Altro'],
];

/** Il bottone e il suo modulo, dentro `dove`. Chi non è entrato è mandato ad accedere e poi torna qui. */
export function segnalazione(dove: HTMLElement, id: string) {
  const apri = mk('button', 'segnala-apri', 'Segnala un problema');
  apri.type = 'button';
  apri.setAttribute('aria-expanded', 'false');
  apri.setAttribute('aria-controls', 'segnala-cu');
  const stato = mk('p', 'nota', 'Grazie: la segnalazione è arrivata ai curatori.');
  stato.setAttribute('role', 'status');
  stato.hidden = true;
  const err = mk('p', 'errore');
  err.setAttribute('role', 'alert');
  err.hidden = true;

  const radio = MOTIVI.map(([v, t], i) => {
    const r = mk('input');
    r.type = 'radio'; r.name = 'motivo-cu'; r.value = v; r.id = `motivo-cu-${i}`;
    return mk('label', 'segnala-voce', r, ' ' + t);
  });
  const nota = mk('textarea');
  nota.id = 'nota-cu'; nota.rows = 3; nota.maxLength = 500;
  const manda = mk('button', 'primario', 'Manda la segnalazione');
  manda.type = 'submit';
  const annulla = mk('button', 'neutro', 'Annulla');
  annulla.type = 'button';
  const gruppo = mk('div', 'segnala-gruppo', ...radio);
  gruppo.setAttribute('role', 'radiogroup');
  gruppo.setAttribute('aria-labelledby', 'segnala-cu-t');
  const form = mk('form', 'segnala-cu', mk('b', '', 'Cosa non va?'), gruppo,
    mk('label', 'segnala-nota', 'Due parole, se vuoi ', nota), err, mk('div', 'bottoni', manda, annulla),
    mk('p', 'nota', 'La leggono i curatori. Chi ha inserito non sa chi ha segnalato.'));
  form.id = 'segnala-cu';
  form.hidden = true;
  form.noValidate = true;
  form.querySelector('b')!.id = 'segnala-cu-t';

  const chiudi = () => { form.hidden = true; apri.setAttribute('aria-expanded', 'false'); apri.focus(); };
  apri.addEventListener('click', () => { form.hidden = false; stato.hidden = true; apri.setAttribute('aria-expanded', 'true'); radio[0].querySelector('input')!.focus(); });
  annulla.addEventListener('click', chiudi);
  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    const motivo = form.querySelector<HTMLInputElement>('input[name=motivo-cu]:checked')?.value;
    err.hidden = false;
    if (!motivo) { err.textContent = 'Scegli perché segnali.'; return; }
    manda.disabled = true;
    const r = await api(ROTTE.segnala(id), { body: { reason: motivo, note: nota.value.trim() || undefined } });
    manda.disabled = false;
    if (r.status === 401 || r.data?.error === 'profile_incomplete') {
      location.href = '/entra/?next=' + encodeURIComponent(location.pathname + location.search);
      return;
    }
    if (!r.ok) { err.textContent = r.status === 429 ? 'Hai mandato molte segnalazioni: riprova fra un po\'.' : 'Non sono riuscito a mandarla. Riprova fra poco.'; return; }
    err.hidden = true;
    form.hidden = true;
    form.reset();
    apri.setAttribute('aria-expanded', 'false');
    stato.hidden = false;
  });
  dove.append(apri, stato, form);
}
