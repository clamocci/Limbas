// SPDX-License-Identifier: AGPL-3.0-or-later
// «Segnala un problema» su una poesia, una filastrocca o un canto pubblicati (POST /v1/culture/{id}/report). Solo createElement e textContent.
import { api } from './traduci';
import { mk } from './staff';
import { ROTTE } from './cultura-contributi';
import { erroreAccesso } from './errore-accesso';

const MOTIVI: [string, string][] = [
  ['spelling', 'C\'è un errore nel testo o nella traduzione'],
  ['rights', 'Non dovrebbe essere qui: i diritti non tornano'],
  ['offensive', 'Contiene offese'],
  ['other', 'Altro'],
];

let quante = 0;

/** Il bottone e il suo modulo, dentro `dove` (anche più di uno per pagina). Se manca l'accesso lo si dice lì, e la nota resta. */
export function segnalazione(dove: HTMLElement, id: string) {
  const n = ++quante;
  const form_id = n === 1 ? 'segnala-cu' : `segnala-cu-${n}`;
  const nome = n === 1 ? 'motivo-cu' : `motivo-cu${n}`;
  const apri = mk('button', 'segnala-apri', 'Segnala un problema');
  apri.type = 'button';
  apri.setAttribute('aria-expanded', 'false');
  apri.setAttribute('aria-controls', form_id);
  const stato = mk('p', 'nota', 'Grazie: la segnalazione è arrivata ai curatori.');
  stato.setAttribute('role', 'status');
  stato.hidden = true;
  const err = mk('p', 'errore');
  err.setAttribute('role', 'alert');
  err.hidden = true;

  const radio = MOTIVI.map(([v, t], i) => {
    const r = mk('input');
    r.type = 'radio'; r.name = nome; r.value = v; r.id = `${nome}-${i}`;
    return mk('label', 'segnala-voce', r, ' ' + t);
  });
  const nota = mk('textarea');
  nota.id = n === 1 ? 'nota-cu' : `nota-cu-${n}`; nota.rows = 3; nota.maxLength = 500;
  const manda = mk('button', 'primario', 'Manda la segnalazione');
  manda.type = 'submit';
  const annulla = mk('button', 'neutro', 'Annulla');
  annulla.type = 'button';
  const gruppo = mk('div', 'segnala-gruppo', ...radio);
  gruppo.setAttribute('role', 'radiogroup');
  gruppo.setAttribute('aria-labelledby', `${form_id}-t`);
  const form = mk('form', 'segnala-cu', mk('b', '', 'Cosa non va?'), gruppo,
    mk('label', 'segnala-nota', 'Due parole, se vuoi ', nota), err, mk('div', 'bottoni', manda, annulla),
    mk('p', 'nota', 'La leggono i curatori. Chi ha inserito non sa chi ha segnalato.'));
  form.id = form_id;
  form.hidden = true;
  form.noValidate = true;
  form.querySelector('b')!.id = `${form_id}-t`;

  const chiudi = () => { form.hidden = true; apri.setAttribute('aria-expanded', 'false'); apri.focus(); };
  apri.addEventListener('click', () => { form.hidden = false; stato.hidden = true; apri.setAttribute('aria-expanded', 'true'); radio[0].querySelector('input')!.focus(); });
  annulla.addEventListener('click', chiudi);
  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    const motivo = form.querySelector<HTMLInputElement>(`input[name=${nome}]:checked`)?.value;
    err.hidden = false;
    if (!motivo) { err.textContent = 'Scegli perché segnali.'; return; }
    manda.disabled = true;
    const r = await api(ROTTE.segnala(id), { body: { reason: motivo, note: nota.value.trim() || undefined } });
    manda.disabled = false;
    const accesso = erroreAccesso(r);
    if (accesso) { err.replaceChildren(...accesso); return; }
    if (!r.ok) { err.textContent = r.status === 429 ? 'Hai mandato molte segnalazioni: riprova fra un po\'.' : 'Non sono riuscito a mandarla. Riprova fra poco.'; return; }
    err.hidden = true;
    form.hidden = true;
    form.reset();
    apri.setAttribute('aria-expanded', 'false');
    stato.hidden = false;
  });
  dove.append(apri, stato, form);
}
