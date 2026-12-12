// SPDX-License-Identifier: AGPL-3.0-or-later
// Pezzi comuni di Atlante e Archivio: dati (GET /api/v1/archive e /api/v1/comuni) e piccoli componenti.
// Solo createElement e textContent: né il server né l'indirizzo passano da innerHTML.
import { api } from './traduci';
import { bottone, mk } from './staff';
import { COLORE_LINGUA, LINGUE, NOME_LINGUA } from './lingue';
import { sigla } from './sigla';
import { impostaHref } from './indirizzo-sicuro';
import { notaFonti, type Credito } from './fonte';
export { paginaParola, aggiungiParola } from './indirizzi';

export { bottone, mk, notaFonti };
export { $, linguaTag } from './staff';
export { sigla };
export { COLORE_LINGUA, LINGUE, NOME_LINGUA };

export type Forma = { text: string; language: string; place: string | null; imported: boolean; credit?: Credito | null };
/** `local`: una parola che in italiano non ha una parola uguale; `italian` è la sua forma, `means` cosa vuol dire. */
export type Parola = { italian: string; category: string; forms: Forma[]; local?: boolean; means?: string | null };
export type Comune = { name: string; province: string; language: string | null; lat: number; lon: number };
export type Dati = { parole: Parola[]; comuni: Map<string, Comune> };

export const GUASTO = 'Non riesco a caricare l\'archivio, riprova fra poco.';

export async function caricaDati(): Promise<Dati | null> {
  const [a, c] = await Promise.all([api<{ words: Parola[] }>('/v1/archive'), api<Comune[]>('/v1/comuni')]);
  if (!a.ok || !c.ok || !a.data?.words || !Array.isArray(c.data)) return null;
  // Le forme senza accenti si calcolano una volta, qui: la ricerca poi le trova già fatte.
  for (const p of a.data.words) { piega(p.italian); for (const f of p.forms) piega(f.text); }
  return { parole: a.data.words, comuni: new Map(c.data.map((x) => [x.name, x])) };
}

/** Minuscole, senza accenti e con un apostrofo solo: lo stesso confronto per ciò che si scrive e ciò che si cerca. */
const piegate = new Map<string, string>();
export function piega(s: string) {
  let r = piegate.get(s);
  if (r === undefined) piegate.set(s, (r = s.trim().replace(/’/g, '\'').normalize('NFD').replace(/\p{M}/gu, '').toLowerCase()));
  return r;
}
export const alfabetico = new Intl.Collator('it').compare;
// «always»: senza, in italiano i numeri di quattro cifre restano senza punto.
export const numero = (n: number) => n.toLocaleString('it-IT', { useGrouping: 'always' });
export const quanti = (n: number, uno: string, molti: string) => `${numero(n)} ${n === 1 ? uno : molti}`;
export const chiave = (p: Parola) => `${p.local ? 'locale\n' : ''}${p.italian}\n${p.category}`;
const ordineLingua = (code: string) => { const i = LINGUE.findIndex((l) => l.code === code); return i < 0 ? LINGUE.length : i; };
export const perLingua = (a: string, b: string) => ordineLingua(a) - ordineLingua(b);
export const colore = (code: string) => COLORE_LINGUA[code] ?? '#6B655C';
export const nomeLingua = (code: string) => NOME_LINGUA[code] ?? code;

const TRACCIATI = {
  lente: 'M11 4.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13M16 16l4.5 4.5',
  freccia: 'M5 12h14M12 5l7 7-7 7',
  indietro: 'M19 12H5M12 19l-7-7 7-7',
  giu: 'm6 9 6 6 6-6',
  x: 'M6 6l12 12M18 6 6 18',
  filtri: 'M4 7h10M18 7h2M4 17h4M12 17h8M16 5a2 2 0 1 0 0 4 2 2 0 0 0 0-4M10 15a2 2 0 1 0 0 4 2 2 0 0 0 0-4',
  mappa: 'M9 4 3 6v14l6-2 6 2 6-2V4l-6 2zM9 4v14M15 6v14',
  elenco: 'M8 6h13M8 12h13M8 18h13M3.5 6h.01M3.5 12h.01M3.5 18h.01',
};
const SVG = 'http://www.w3.org/2000/svg';

export function svg(tag: string, attributi: Record<string, string | number> = {}, ...figli: (Node | string)[]) {
  const e = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attributi)) e.setAttribute(k, String(v));
  e.append(...figli);
  return e;
}

export const icona = (nome: keyof typeof TRACCIATI, lato = 16) =>
  svg('svg', { width: lato, height: lato, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 1.8, 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' },
    svg('path', { d: TRACCIATI[nome] }));

export function pal(code: string) {
  const p = mk('span', 'pal');
  p.style.setProperty('--l', colore(code));
  p.setAttribute('aria-hidden', 'true');
  return p;
}

/** La forma in sardo, nel colore della sua lingua. */
export function forma(code: string, testo: string, grande = false) {
  const b = mk('b', grande ? 'fm g' : 'fm', testo);
  b.style.setProperty('--l', colore(code));
  b.title = nomeLingua(code);
  return b;
}

/** La forma con la sigla della sua lingua davanti (stessa riga, stessa linea di base). */
export function formaSigla(code: string, testo: string, grande = false) {
  return mk('span', 'fs', sigla(code), forma(code, testo, grande));
}

export function a(cls: string, href: string, ...figli: (Node | string)[]) {
  const x = mk('a', cls, ...figli);
  impostaHref(x, href);
  return x;
}

/** Il nome per chi ridisegna: dopo, il fuoco torna sullo stesso controllo (vedi tenendoIlFuoco). */
export function segna<T extends HTMLElement>(e: T, k: string) {
  e.dataset.k = k;
  return e;
}

export function tenendoIlFuoco(disegna: () => void) {
  const k = (document.activeElement as HTMLElement | null)?.dataset?.k;
  disegna();
  if (k && (document.activeElement as HTMLElement | null)?.dataset?.k !== k)
    [...document.querySelectorAll<HTMLElement>('[data-k]')].find((e) => e.dataset.k === k && e.offsetParent !== null)?.focus({ preventScroll: true });
}

/** Un campo di ricerca con la lente e, quando c'è qualcosa scritto, il bottone per cancellare. */
export function campoCerca(opts: { etichetta: string; segnaposto: string; valore?: string; piccolo?: boolean; scritto: (testo: string) => void }) {
  const input = mk('input');
  input.type = 'search';
  input.autocomplete = 'off';
  input.spellcheck = false;
  input.maxLength = 60;
  input.placeholder = opts.segnaposto;
  input.setAttribute('aria-label', opts.etichetta);
  input.value = opts.valore ?? '';
  const pulisci = bottone('pulisci', '', () => { imposta(''); input.focus(); opts.scritto(''); });
  pulisci.setAttribute('aria-label', 'Cancella');
  pulisci.append(icona('x', 14));
  const imposta = (v: string) => { input.value = v; pulisci.hidden = !v; };
  imposta(input.value);
  input.addEventListener('input', () => { pulisci.hidden = !input.value; opts.scritto(input.value); });
  const box = mk('div', opts.piccolo ? 'cerca piccola' : 'cerca', icona('lente', 18), input, pulisci);
  return { box, input, imposta };
}

/** «Ordina  A–Z ⌄»: l'aspetto del mockup, con sotto un select vero. */
export function tendina(etichetta: string, voci: [string, string][], valore: string, scelto: (v: string) => void, attiva = false) {
  const select = mk('select');
  select.setAttribute('aria-label', etichetta);
  segna(select, 'tendina:' + etichetta);
  for (const [v, testo] of voci) select.append(new Option(testo, v, false, v === valore));
  const scritta = mk('span', 'tv', voci.find((v) => v[0] === valore)?.[1] ?? '');
  scritta.setAttribute('aria-hidden', 'true');
  const et = mk('span', 'te', etichetta);
  et.setAttribute('aria-hidden', 'true');
  select.addEventListener('change', () => { scritta.textContent = select.selectedOptions[0].text; scelto(select.value); });
  return mk('span', attiva ? 'tend att' : 'tend', et, scritta, icona('giu', 14), select);
}

export type Etichetta = { testo: string; lingua?: string; togli: () => void };

/** I filtri attivi, uno per uno, e «Azzera i filtri». */
export function etichette(box: HTMLElement, lista: Etichetta[], azzera: () => void) {
  box.textContent = '';
  box.hidden = !lista.length;
  for (const e of lista) {
    const x = mk('span', 'tx', icona('x', 14));
    const b = segna(bottone('ch-att', '', e.togli), 'chip:' + e.testo);
    if (e.lingua) b.append(pal(e.lingua));
    b.append(e.testo, x);
    b.setAttribute('aria-label', `Togli il filtro ${e.testo}`);
    box.append(b);
  }
  if (lista.length) box.append(segna(bottone('azzera', 'Azzera i filtri', azzera), 'azzera'));
}

export type Suggerimento = { testo: string; quanto: string; fai: () => void };

export function senzaRisultati(titolo: string, perche: string, suggerimenti: Suggerimento[], azzera: () => void) {
  const sez = mk('section', 'vuoto-r', mk('h2', '', titolo), mk('p', '', perche));
  if (suggerimenti.length)
    sez.append(mk('ul', 'sugg', ...suggerimenti.map((s) => mk('li', '', bottone('togli', `Togli «${s.testo}»`, s.fai), mk('span', '', s.quanto)))));
  sez.append(bottone('azzera', 'Azzera i filtri', azzera));
  return sez;
}

/** La pastiglia scelta o no, nel foglio dei filtri e nel confronto. */
export function pastiglia(testo: string, scelta: boolean, fai: () => void, lingua?: string) {
  const b = segna(bottone(lingua ? 'chip-l' : 'chip-n', testo, fai), 'pastiglia:' + testo);
  if (lingua) { b.style.setProperty('--l', colore(lingua)); b.append(sigla(lingua)); }
  b.setAttribute('aria-pressed', String(scelta));
  return b;
}

/** La testata del foglio dei filtri sul telefono: un <dialog> dal basso (Esc, tocco sul velo o «Mostra …» lo chiudono). */
export const intestazioneFoglio = (azzera: () => void) =>
  mk('div', 'f-t', mk('h2', '', 'Filtri'), segna(bottone('azzera', 'Azzera', azzera), 'foglio-azzera'));

export const bloccoFoglio = (titolo: string, ...corpo: Node[]) => mk('div', 'f-b', mk('h3', '', titolo), ...corpo);

export function apriFoglio(dialog: HTMLDialogElement) {
  if (!dialog.dataset.pronto) {
    dialog.dataset.pronto = '1';
    dialog.addEventListener('click', (e) => { if (e.target === dialog) dialog.close(); });   // tocco sul velo
  }
  dialog.tabIndex = -1;
  dialog.showModal();
  dialog.focus();   // il fuoco sul foglio, non sul primo bottone
}

export function bottoneFiltri(box: HTMLElement, attivi: number, fai: () => void) {
  const b = segna(bottone('b-filtri', '', fai), 'filtri');
  b.append(icona('filtri', 18), 'Filtri');
  if (attivi) b.append(mk('span', 'nb', String(attivi)));
  box.textContent = '';
  box.append(b);
}
