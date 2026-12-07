// SPDX-License-Identifier: AGPL-3.0-or-later
// Ciò che la revisione mostra in più per «Frasi e proverbi» (mockup 9). Solo createElement e textContent.
import { $, mk, nomeLingua } from './staff';
import { tastoVoce } from './ascolta';
import { COLORE_LINGUA } from './lingue';
import { TIPO } from './frasi';

type Vicino = { id: string; unitId: string; text: string; place: string | null; language: string; meaning: string; source: string; voices: { id: string; place: string }[] };
export type DettoInCoda = {
  kind: string; meaning: string; literal: string | null; usage: string | null; source: 'heard' | 'book';
  bookTitle: string | null; bookAuthor: string | null; bookYear: string | null; bookPage: string | null;
  copy: 'free' | 'permission' | null; permission: boolean | null; suggested: Vicino[]; similar: Vicino[];
};

export const diFrasi = (progetto: string) => progetto === 'proverbi' || progetto === 'frasi';
export const MOTIVO_FONTE = { label: 'Fonte non libera', text: 'Viene da uno scritto che non si può copiare senza permesso.' };

export function occhiello(progetto: string, sezione: string, detto: DettoInCoda | null) {
  if (progetto === 'frasi') return `Frasi e proverbi · frase di tutti i giorni · ${sezione}`;
  return `Frasi e proverbi · ${(TIPO[detto?.kind ?? ''] ?? 'proverbio').toLowerCase()}`;
}

function daDove(d: DettoInCoda, paese: string | null) {
  if (d.source === 'heard') return `Sentito in famiglia o in paese${paese ? `, a ${paese}` : ''}. Niente da controllare sui diritti.`;
  const libro = [`«${d.bookTitle}»`, d.bookAuthor, d.bookYear, d.bookPage ? `pagina ${d.bookPage}` : ''].filter(Boolean).join(', ');
  const copia = d.copy === 'free' ? 'Chi l\'ha mandato dice che è libero: controlla.'
    : d.permission ? 'Il permesso scritto per questo libro è registrato.' : 'Chi l\'ha mandato dice di avere il permesso scritto: non è ancora registrato.';
  return `Letto in ${libro}. ${copia}`;
}

/** Le righe sotto il significato: parola per parola, quando si usa, da dove viene. */
export function righeDetto(box: HTMLElement, d: DettoInCoda, paese: string | null) {
  const riga = (nome: string, testo: Node | string) => mk('div', '', mk('dt', '', nome), mk('dd', '', testo));
  const righe = [];
  if (d.literal) righe.push(riga('Parola per parola', mk('span', 'ser', `«${d.literal}»`)));
  if (d.usage) righe.push(riga('Quando si usa', d.usage));
  righe.push(riga('Da dove viene', daDove(d, paese)));
  box.replaceChildren(...righe);
}

/** «Simili già nell'archivio»: quelli quasi uguali e quelli che la proposta dice essere lo stesso. */
export function simili(ul: HTMLElement, d: DettoInCoda) {
  const tutti = [...new Map([...d.suggested, ...d.similar].map((v) => [v.id, v])).values()];
  ul.replaceChildren(...tutti.map((v) => {
    const li = mk('li', '', mk('b', '', v.text), ...v.voices.map((s) => tastoVoce(s.id, s.place)));
    li.append(mk('span', '', [v.voices.length ? '' : v.place, nomeLingua(v.language), v.source === 'book' ? 'letto' : 'sentito in famiglia o in paese'].filter(Boolean).join(' · ')));
    li.style.setProperty('--c', COLORE_LINGUA[v.language] ?? '#6B655C');
    return li;
  }));
  return tutti.length > 0;
}

/**
 * L'avviso con la spunta «È lo stesso»: per un suggerimento di chi l'ha mandato (spuntata) o per un testo uguale
 * già approvato altrove (spuntata se identico). `scelta()` va aggiunta alla richiesta di approvazione.
 */
export function loStesso(box: HTMLElement, d: DettoInCoda, testo: string, paese: string | null, voce: boolean) {
  const piano = (s: string) => s.toLowerCase();
  const cosa = d.kind === 'idiom' ? 'modo di dire' : 'proverbio';
  const aggiunge = `approvando, ${paese ?? 'il paese'}${voce ? ' e la sua voce si aggiungono' : ' si aggiunge'} a quello.`;
  const spunta = (acceso: boolean, testoSpunta: string) => {
    const c = mk('input');
    c.type = 'checkbox';
    c.id = 'lo-stesso';
    c.checked = acceso;
    return mk('label', 'spunta', c, testoSpunta);
  };
  if (d.suggested.length) {
    const altro = d.suggested[0];
    box.append(mk('div', 'avviso', `Chi l'ha mandato dice che è lo stesso ${cosa} di «${altro.text}»${altro.place ? ` (${altro.place})` : ''}.`,
      spunta(true, `È lo stesso ${cosa}: lo si vedrà in «Lo stesso, altrove».`)));
    return () => ($<HTMLInputElement>('lo-stesso').checked ? {} : { separate: true });
  }
  const uguale = d.similar.find((v) => piano(v.text) === piano(testo)) ?? d.similar[0];
  if (!uguale) return () => ({});
  const identico = piano(uguale.text) === piano(testo);
  box.append(mk('div', 'avviso',
    identico ? `Stesso testo di un ${cosa} già approvato` : `Quasi uguale a «${uguale.text}», già approvato`,
    ...(uguale.place ? [' a ', mk('b', '', uguale.place)] : []), '.',
    spunta(identico, `È lo stesso ${cosa}: ${aggiunge}`)));
  return () => ($<HTMLInputElement>('lo-stesso').checked ? { join: uguale.unitId } : {});
}

/** I testi italiani che il curatore può correggere insieme al testo. */
export function riempiCorrezione(d: DettoInCoda) {
  $<HTMLTextAreaElement>('c-significato').value = d.meaning;
  $<HTMLInputElement>('c-lettera').value = d.literal ?? '';
  $<HTMLTextAreaElement>('c-uso').value = d.usage ?? '';
}
export const italianiCorretti = () => ({
  meaning: $<HTMLTextAreaElement>('c-significato').value.trim(),
  literal: $<HTMLInputElement>('c-lettera').value.trim(),
  usage: $<HTMLTextAreaElement>('c-uso').value.trim(),
});
