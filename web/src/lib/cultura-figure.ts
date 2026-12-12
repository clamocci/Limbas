// SPDX-License-Identifier: AGPL-3.0-or-later
// Le schede delle figure di una curiosità: ogni figura è una riga che si apre sul posto (`<details>`, funziona anche senza JavaScript).
// Dove la fonte non dice qualcosa la scheda lo scrive con una frase fissa: mai un dettaglio inventato, mai una riga vuota.
// Mockup: docs/Da fare/2026-12-10-cultura/mockup-sezioni/07-curiosita.html. Solo createElement e textContent.
import { mk } from './staff';
import { collegamentoEsterno, colore } from './cultura';
import { indirizzoSicuro } from './indirizzo-sicuro';
import { FONTE_TACE, citaBreve, conSpaziInsecabili, indirizzoEsternoValido } from './cultura-sezioni';
import { nomeLingua } from './staff';
import { aggiungiParola } from './indirizzi';

export type Figura = {
  name: string; summary: string; looks?: string | null; threatens?: string | null; whenWhere?: string | null;
  quote?: { text: string; page: string; imageUrl?: string | null } | null;
  words?: { word: string; language: string; unitId?: string | null }[];
};
/** Una figura nuova (con `name`) o una vecchia a coppie (con `text`): la scheda serve solo le nuove. */
export const sonoSchede = (figure: unknown[]): figure is Figura[] => figure.length > 0 && figure.every((f) => !!f && typeof (f as Figura).name === 'string');

const GIU = '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m6 9 6 6 6-6"></path></svg>';

function riga(nome: string, ...contenuto: (Node | string)[]) {
  return mk('div', '', mk('dt', '', nome), ...(contenuto.length ? [mk('dd', '', ...contenuto)] : []));
}
/** Un dato che c'è, o la frase fissa che dice che la fonte tace. */
function dato(nome: string, testo: string | null | undefined) {
  const r = riga(nome, testo?.trim() || FONTE_TACE);
  if (!testo?.trim()) r.querySelector('dd')!.className = 'manca';
  return r;
}

export function schedaFigura(f: Figura, autore: string, anno: number, indice: number, aperta = false) {
  const det = mk('details');
  det.open = aperta;
  const piu = mk('span', 'piu', mk('span', 'apri-t', 'Di più'), mk('span', 'chiudi-t', 'Chiudi'), ' ');
  piu.insertAdjacentHTML('beforeend', GIU);            // icona fissa del sito, mai dati
  det.append(mk('summary', '', mk('b', '', f.name), mk('span', 'desc', f.summary), piu));

  const dl = mk('dl', '', dato('Com\'era', f.looks), dato('Chi minacciava', f.threatens), dato('Quando, dove', f.whenWhere));
  if (f.quote?.text) {
    const piede = mk('small', '', citaBreve(autore, anno, f.quote.page));
    if (indirizzoEsternoValido(f.quote.imageUrl) && indirizzoSicuro(f.quote.imageUrl) !== null) piede.append(' · ', collegamentoEsterno('Vedi la pagina ↗', f.quote.imageUrl));
    dl.append(riga('Nella fonte', mk('blockquote', '', conSpaziInsecabili(f.quote.text)), piede));
  }
  const parole = f.words ?? [];
  if (parole.length) {
    const dd: (Node | string)[] = [];
    parole.forEach((w, i) => {
      if (i) dd.push(' · ');
      if (w.unitId) {
        const a = mk('a', '', mk('b', '', w.word));
        a.href = `/archivio/?q=${encodeURIComponent(w.word)}&lingua=${encodeURIComponent(w.language)}`;
        dd.push(a);
      } else {
        const agg = mk('a', '', 'aggiungila');
        agg.href = aggiungiParola(w.word);
        dd.push(`Manca ancora «${w.word}» in ${nomeLingua(w.language).replace(/^Sardo /, 'sardo ').toLowerCase()}: `, agg);
      }
    });
    const r = riga('Parole', ...dd);
    r.querySelector('dd')!.className = 'parole';
    dl.append(r);
  }
  det.append(mk('div', 'scheda', dl));
  const li = mk('li', '', det);
  li.id = `fig-${indice + 1}`;
  return li;
}

export function elencoSchede(figure: Figura[], lingua: string, autore: string, anno: number) {
  const ul = mk('ul', 'cu-figs');
  ul.style.setProperty('--c', colore(lingua));
  ul.append(...figure.map((f, i) => schedaFigura(f, autore, anno, i, location.hash === `#fig-${i + 1}`)));
  return ul;
}
