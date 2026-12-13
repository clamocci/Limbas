// SPDX-License-Identifier: AGPL-3.0-or-later
// «Togli»: mai un clic solo. Si apre un riquadro con cosa si toglie, il motivo (obbligatorio) e la conferma rossa.
// Solo createElement e textContent.
import { api } from './traduci';
import { mk } from './staff';
import '../styles/togli.css';

/** Una cosa da togliere: il nome per chi sceglie e le richieste da fare (stesso motivo per tutte). */
export type Scelta = { nome: string; richieste: { percorso: string; corpo?: Record<string, unknown> }[] };

let n = 0;

function messaggio(r: { status: number; data: any }) {
  if (r.status === 401) return 'Non risulti più entrato: entra in un\'altra scheda, poi premi di nuovo «Togli».';
  if (r.data?.error === 'other_languages') return 'Ha forme in lingue di cui non sei curatore: puoi togliere le tue forme, il resto lo toglie chi amministra.';
  if (r.status === 403) return 'Con questo account non la puoi togliere.';
  if (r.status === 404 || r.status === 409) return 'È già stata tolta: ricarica la pagina.';
  return 'Non sono riuscito a toglierla. Riprova fra poco.';
}

export function togli(opts: { tasto: string; domanda: string; scelte: Scelta[]; fatto: () => void }): HTMLElement {
  const nome = `togli-${++n}`;
  const box = mk('span', 'togli');
  const apri = mk('button', 'togli-apri', opts.tasto);
  apri.type = 'button';
  const chiudi = () => { box.classList.remove('aperto'); box.replaceChildren(apri); apri.focus(); };
  apri.addEventListener('click', (e) => {
    e.stopPropagation();
    let scelta = 0;
    const motivo = mk('textarea');
    motivo.rows = 2;
    motivo.maxLength = 500;
    const si = mk('button', 'togli-si', 'Togli');
    si.type = 'submit';
    si.disabled = true;
    motivo.addEventListener('input', () => { si.disabled = !motivo.value.trim(); });
    const no = mk('button', '', 'Annulla');
    no.type = 'button';
    no.addEventListener('click', chiudi);
    const errore = mk('p', 'togli-errore');
    errore.setAttribute('role', 'alert');
    errore.hidden = true;
    const form = mk('form', 'togli-box', mk('p', '', mk('b', '', opts.domanda)));
    form.setAttribute('aria-label', opts.tasto);
    if (opts.scelte.length > 1) opts.scelte.forEach((s, i) => {
      const radio = mk('input');
      radio.type = 'radio';
      radio.name = nome;
      radio.checked = i === 0;
      radio.addEventListener('change', () => { scelta = i; });
      form.append(mk('label', '', radio, s.nome));
    });
    form.append(mk('label', 'togli-motivo', 'Perché la togli (resta nel registro)', motivo), errore, mk('div', 'togli-azioni', no, si));
    form.addEventListener('submit', async (ev) => {
      ev.preventDefault();
      if (!motivo.value.trim()) return;
      si.disabled = true;
      for (const q of opts.scelte[scelta].richieste) {
        const r = await api(q.percorso, { method: 'POST', body: { ...q.corpo, reason: motivo.value.trim() } });
        if (!r.ok) {
          si.disabled = false;
          errore.textContent = messaggio(r);
          errore.hidden = false;
          return;
        }
      }
      opts.fatto();
    });
    box.classList.add('aperto');
    box.replaceChildren(form);
    motivo.focus();
  });
  box.append(apri);
  return box;
}

type Forma = { id: string; place: string | null; voices: { id: string; place: string }[] };

/** Ciò che si può togliere da una riga di forme uguali: una voce sola, la forma di un paese, o tutta la riga. Le voci se ne vanno con la loro forma. */
export function scelteForme(forme: Forma[]): Scelta[] {
  const via = (id: string, recordingId: string | null = null) => ({ percorso: `/v1/proposals/${id}/remove`, corpo: { recordingId } });
  const da = (p: string | null) => (p ? ` da ${p}` : '');
  const voci = forme.flatMap((f) => f.voices.map((v) => ({ nome: `Solo la voce da ${v.place}`, richieste: [via(f.id, v.id)] })));
  const tutte = { nome: forme.length > 1 ? 'La forma, da tutti i paesi, con le voci' : forme[0].voices.length ? 'La forma, con la voce' : 'La forma', richieste: forme.map((f) => via(f.id)) };
  const una = forme.length > 1 ? forme.map((f) => ({ nome: `Solo la forma${da(f.place)}`, richieste: [via(f.id)] })) : [];
  return [tutte, ...una, ...voci];
}
