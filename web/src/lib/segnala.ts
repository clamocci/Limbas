// SPDX-License-Identifier: AGPL-3.0-or-later
// La segnalazione di una forma o di una voce (components/Segnala.astro): pagina di una parola e di un modo di dire.
import { api } from './traduci';
import { $ } from './staff';
import { erroreAccesso } from './errore-accesso';

export type Bersaglio = { proposalId: string; recordingId: string | null; nome: string };

export function bersagliDi(forme: { id: string; text: string; languageName: string; place: string | null; voices: { id: string; place: string }[] }[]): Bersaglio[] {
  return forme.flatMap((f) => {
    const forma = `«${f.text}» · ${f.languageName}`;
    return [
      { proposalId: f.id, recordingId: null, nome: forma + (f.place ? ` · ${f.place}` : '') },
      ...f.voices.map((s) => ({ proposalId: f.id, recordingId: s.id, nome: `Voce da ${s.place} · ${forma}` })),
    ];
  });
}

/** `prima` può fermare l'apertura (chi non è entrato). */
export function segnalazioni(bersagli: () => Bersaglio[], prima: () => boolean = () => true) {
  const errore = (testo: string) => {
    $('err-segnala').textContent = testo;
    $('err-segnala').hidden = !testo;
  };
  function chiudi() {
    $('segnala').hidden = true;
    $('segnalata').hidden = true;
    $('segnala-apri').setAttribute('aria-expanded', 'false');
  }
  function apri(indice = 0) {
    if (!prima()) return;
    const select = $<HTMLSelectElement>('sg-cosa');
    $<HTMLFormElement>('segnala').reset();
    select.textContent = '';
    bersagli().forEach((b, i) => select.add(new Option(b.nome, String(i))));
    select.value = String(Math.max(0, indice));
    errore('');
    $('segnalata').hidden = true;
    $('segnala').hidden = false;
    $('segnala-apri').setAttribute('aria-expanded', 'true');
    $('segnala-t').focus({ preventScroll: true });
    $('segnala').scrollIntoView({ block: 'start' });
  }
  $('segnala-apri').addEventListener('click', () => apri());
  $('sg-annulla').addEventListener('click', () => { chiudi(); $('segnala-apri').focus(); });
  $('segnala').addEventListener('submit', async (e) => {
    e.preventDefault();
    const b = bersagli()[Number($<HTMLSelectElement>('sg-cosa').value)];
    const reason = document.querySelector<HTMLInputElement>('input[name=motivo]:checked')?.value;
    if (!b || !reason) return errore('Scegli che cosa segnali e perché.');
    const r = await api('/v1/reports', { body: { proposalId: b.proposalId, recordingId: b.recordingId, reason, note: $<HTMLTextAreaElement>('sg-nota').value.trim() || null } });
    const accesso = erroreAccesso(r);
    if (accesso) { errore(' '); $('err-segnala').replaceChildren(...accesso); return; }
    if (!r.ok) return errore(r.status === 429 ? 'Hai mandato molte segnalazioni: riprova fra un po\'.' : 'Non sono riuscito a mandarla. Riprova fra poco.');
    chiudi();
    $('segnalata').hidden = false;
    $('segnalata').focus();
  });
  return { chiudi, apri };
}
