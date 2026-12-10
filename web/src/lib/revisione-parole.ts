// SPDX-License-Identifier: AGPL-3.0-or-later
// La revisione di una parola aggiunta da una persona («Aggiungi una parola»): cosa vuol dire, l'occhiello, l'unione a una parola che
// c'è già e le correzioni a parola italiana e significato. Solo createElement e textContent.
import { api } from './traduci';
import { mk, bottone } from './staff';
import { descriviCategoria, pezziEsempio } from './categorie';

export type Trovata = { text: string; meanings: { id: string; category: string; example: string | null }[] };

export const occhielloParola = (locale: boolean) => (locale ? 'Parola nuova · senza italiano' : 'Parola italiana nuova');
export const testoUnisci = (locale: boolean) => (locale ? 'In italiano c\'è: scegli la parola' : 'C\'è già: uniscila a un\'altra parola');

/** «Cosa vuol dire», come le righe di un modo di dire (dt/dd). Vuoto se la proposta non lo dice. */
export function righeSignificato(dl: HTMLElement, significato: string | null | undefined) {
  dl.replaceChildren();
  dl.hidden = !significato;
  if (significato) dl.append(mk('div', '', mk('dt', '', 'Cosa vuol dire'), mk('dd', '', significato)));
}

/** Le correzioni a parola italiana e significato, solo se sono cambiate rispetto a com'erano. */
export function correzioniParola(italiano: string, cosa: string, prima: { italiano: string; cosa: string }) {
  const out: Record<string, string> = {};
  if (italiano.trim() && italiano.trim() !== prima.italiano) out.italian = italiano.trim();
  if (cosa.trim() && cosa.trim() !== prima.cosa) out.meaning = cosa.trim();
  return out;
}

/**
 * «Uniscila a un'altra parola»: si cerca la parola italiana che c'è (solo quelle accese), si sceglie il significato e la forma passa lì.
 * La parola nuova resta spenta: la riaccende solo una forma approvata.
 */
export function pannelloUnisci(box: HTMLElement, opts: { proposta: string; testo: string; locale: boolean; annulla: () => void; unita: () => void }) {
  box.textContent = '';
  let scelto = '';
  const titolo = mk('span', 'etichetta', `Unisci «${opts.testo}» a una parola italiana che c'è già`);
  titolo.id = `${box.id}-t`;
  const campo = mk('input', 'campo-motivo');
  campo.type = 'search';
  campo.autocomplete = 'off';
  campo.maxLength = 80;
  campo.setAttribute('aria-labelledby', titolo.id);
  const elenco = mk('div', 'scelta-tipo');
  elenco.setAttribute('role', 'radiogroup');
  elenco.setAttribute('aria-label', 'Parole italiane');
  const errore = mk('div', 'errore');
  errore.setAttribute('role', 'alert');
  errore.hidden = true;
  const ok = bottone('btn btn-pieno', 'Unisci', async () => {
    ok.disabled = true;
    errore.hidden = true;
    const r = await api(`/v1/proposals/${opts.proposta}/move`, { body: { unitId: scelto } });
    if (r.ok) { opts.unita(); return; }
    const codice = (r.data as any)?.error;
    errore.textContent = codice === 'duplicate_variant' ? 'Su quella parola questa forma c\'è già, con lo stesso paese.'
      : codice === 'own_proposal' ? 'È una tua proposta: la unisce un altro curatore.'
      : codice === 'not_movable' ? 'Nel frattempo è cambiata: ricarica la pagina.' : 'Non sono riuscito a unirla. Riprova.';
    errore.hidden = false;
    ok.disabled = !scelto;
  });
  ok.disabled = true;

  let turno = 0;
  let attesa = 0;
  const disegna = (parole: Trovata[]) => {
    elenco.replaceChildren();
    scelto = '';
    ok.disabled = true;
    for (const p of parole) for (const s of p.meanings) {
      const radio = mk('input');
      radio.type = 'radio';
      radio.name = `${box.id}-parola`;
      radio.value = s.id;
      const testo = mk('span', '', mk('b', '', p.text));
      if (s.example) testo.append(mk('span', 'es-it', ...pezziEsempio(s.example)));
      testo.append(mk('span', 'cat', descriviCategoria(s.category)));
      const riga = mk('label', '', radio, mk('span', 'dot'), testo);
      radio.addEventListener('change', () => {
        scelto = s.id;
        ok.disabled = false;
        for (const l of elenco.children) l.classList.toggle('on', l === riga);
      });
      elenco.append(riga);
    }
    if (!parole.length && campo.value.trim().length >= 2) elenco.append(mk('p', 'piccolo', 'Nessuna parola italiana che comincia così.'));
  };
  campo.addEventListener('input', () => {
    clearTimeout(attesa);
    const mio = ++turno;
    const testo = campo.value.trim();
    if (testo.length < 2) { disegna([]); return; }
    attesa = window.setTimeout(async () => {
      const r = await api<{ words: Trovata[] }>('/v1/words/suggest?q=' + encodeURIComponent(testo));
      if (mio === turno) disegna(r.ok ? r.data.words ?? [] : []);
    }, 250);
  });

  box.append(titolo, campo, elenco, errore, mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', opts.annulla), ok));
  box.hidden = false;
  box.scrollIntoView({ block: 'nearest' });
  campo.focus({ preventScroll: true });
}
