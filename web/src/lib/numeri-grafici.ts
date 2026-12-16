// SPDX-License-Identifier: AGPL-3.0-or-later
// I mattoni della scheda «Numeri» (mockup-v2/b3.html): colonne, colonne impilate o a coppie con la linea, barra unica, elenchi, tabelle.
// Tutto con createElement e textContent, niente librerie di grafici: un nome o un testo non passa mai da innerHTML.
import { mk } from './staff';
import { num } from './numeri-formati.ts';
import type { Parte } from './numeri-testi.ts';

export const INCHIOSTRO = 'rgba(28,26,23,.78)';
export const TERRA = '#A9522C';
export const PETROLIO = '#2E6B66';

const pct = (v: number) => `${Math.max(0, Math.min(100, v)).toFixed(2)}%`;

/** Il testo di una frase con i pezzi in verde o in ocra. */
export function frase(parti: Parte[]): (Node | string)[] {
  return parti.map((p) => (typeof p === 'string' ? p : 'su' in p ? mk('span', 'nz-su', p.su) : mk('span', 'nz-giu', p.giu)));
}

/** Una domanda: a sinistra il numero, la domanda, la risposta e il suo perché; a destra il corpo. */
export function dominio(n: number, id: string, domanda: string, risposta: (Node | string)[], sotto: (Node | string)[], corpo: Node[], primo: boolean): HTMLElement {
  const r = mk('p', 'nz-r', ...risposta);
  r.setAttribute('role', 'heading');
  r.setAttribute('aria-level', '2');
  const sez = mk('section', primo ? 'nz-dom nz-primo' : 'nz-dom',
    mk('div', 'nz-chi',
      mk('p', 'nz-k', mk('b', '', String(n)), domanda),
      r,
      ...(sotto.length ? [mk('p', 'nz-s', ...sotto)] : [])),
    mk('div', '', ...corpo));
  sez.id = id;
  return sez;
}
export const nota = (testo: (Node | string)[] | string, cls = '') => mk('p', `nz-nota ${cls}`.trim(), ...(typeof testo === 'string' ? [testo] : testo));
export const blocco = (...kids: Node[]) => mk('div', 'nz-blocco', ...kids);
export const h3 = (t: string) => mk('div', 'nz-h3', t);

/** Un'etichetta d'asse a sinistra e una a destra. */
export const assi = (sx: string, dx: string) => mk('div', 'nz-assi', mk('span', '', sx), mk('span', '', dx));
/** Un'etichetta sotto ogni colonna. */
export function assiColonne(etichette: string[]): HTMLElement {
  const a = mk('div', 'nz-assi nz-sett');
  for (const e of etichette) a.append(mk('span', '', e));
  return a;
}

/** Il numero grosso con la sua riga: «412» «al giorno, in media». */
export const grande = (n: string, resto: string) => [mk('span', 'nz-big nz-num', n), resto];

/** Le colonne semplici di «Quante persone vengono»: la più alta in terra e la media tratteggiata. */
/** `oggiAMeta`: l'ultima colonna è il giorno in corso e si disegna chiara. */
export function colonneSemplici(valori: number[], media: number, titoli: string[], oggiAMeta = false): HTMLElement {
  const max = Math.max(1, ...valori);
  const col = mk('div', 'nz-colonne');
  const alto = valori.indexOf(Math.max(...valori));
  valori.forEach((v, i) => {
    const c = mk('i', i === alto && v > 0 ? 'nz-top' : '');
    c.style.height = pct((v / max) * 100);
    if (oggiAMeta && i === valori.length - 1) c.classList.add('nz-parziale');
    c.title = titoli[i] ?? '';
    col.append(c);
  });
  const m = mk('div', 'nz-media', mk('span', '', `media ${num(Math.round(media))}`));
  m.style.bottom = pct((media / max) * 100);
  col.append(m);
  return col;
}

export type Pezzo = { v: number; c: string };
/** Colonne impilate: ogni colonna è un elenco di pezzi dal basso in alto. L'altezza è il valore sul massimo, con un dieci per cento d'aria. */
export function colonneImpilate(colonne: { pezzi: Pezzo[]; titolo: string }[]): HTMLElement {
  const max = Math.max(1, ...colonne.map((c) => c.pezzi.reduce((s, p) => s + p.v, 0))) * 1.1;
  const col = mk('div', 'nz-col');
  for (const c of colonne) {
    const s = mk('span', '', ...c.pezzi.map((p) => { const i = mk('i'); i.style.height = pct((p.v / max) * 100); i.style.background = p.c; return i; }));
    s.title = c.titolo;
    col.append(s);
  }
  return mk('div', 'nz-gr', col);
}

/** Colonne a coppie (inviati e approvati) con, sopra, la linea della coda: valori a fine colonna, con il primo e l'ultimo scritti. */
export function colonneCoppie(colonne: { a: number; b: number; titolo: string }[], linea: number[], colori: [string, string], conLinea = true): HTMLElement {
  const max = Math.max(1, ...colonne.flatMap((c) => [c.a, c.b])) * 1.15;
  const col = mk('div', 'nz-col nz-cp');
  for (const c of colonne) {
    const mkI = (v: number, colore: string) => { const i = mk('i'); i.style.height = pct((v / max) * 100); i.style.background = colore; return i; };
    const pezzi = c.b === -1 ? [mkI(c.a, colori[0])] : [mkI(c.a, colori[0]), mkI(c.b, colori[1])];
    const s = mk('span', '', ...pezzi);
    s.title = c.titolo;
    col.append(s);
  }
  const gr = mk('div', 'nz-gr', col);
  if (conLinea && linea.length > 0) {
    const mn = Math.min(...linea), mx = Math.max(...linea);
    const dove = (v: number) => (mx === mn ? 70 : 52.7 + ((v - mn) / (mx - mn)) * 36.4);   // più o meno nella metà alta, come nel mockup
    const n = linea.length;
    const x = (i: number) => ((i + 0.5) / n) * 100;
    const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    s.setAttribute('class', 'nz-linea');
    s.setAttribute('viewBox', '0 0 100 100');
    s.setAttribute('preserveAspectRatio', 'none');
    s.setAttribute('aria-hidden', 'true');
    const p = document.createElementNS('http://www.w3.org/2000/svg', 'polyline');
    p.setAttribute('points', linea.map((v, i) => `${x(i).toFixed(2)},${(100 - dove(v)).toFixed(2)}`).join(' '));
    p.setAttribute('fill', 'none');
    p.setAttribute('stroke', '#1C1A17');
    p.setAttribute('stroke-width', '1.5');
    p.setAttribute('vector-effect', 'non-scaling-stroke');
    s.append(p);
    col.append(s);
    linea.forEach((v, i) => {
      const pt = mk('b', 'nz-pt');
      pt.style.left = pct(x(i));
      pt.style.bottom = pct(dove(v));
      col.append(pt);
      if (i === 0 || i === n - 1) {
        const pl = mk('b', 'nz-pl', num(v));
        pl.style.left = pct(x(i));
        pl.style.top = pct(100 - dove(v));
        col.append(pl);
      }
    });
  }
  return gr;
}

/** La legenda sopra un grafico: un quadratino (o un trattino per la linea) e il nome. */
export function legenda(voci: { nome: string; c: string; linea?: boolean }[]): HTMLElement {
  return mk('ul', 'nz-legg', ...voci.map((v) => { const li = mk('li', v.linea ? 'nz-ln' : '', v.nome); li.style.setProperty('--c', v.c); return li; }));
}

/** La barra unica con la legenda sotto. */
export function barraUnica(voci: { nome: string; c: string; quota: number; testo: string }[], due = false): Node[] {
  const una = mk('div', 'nz-una', ...voci.map((v) => { const i = mk('i'); i.style.width = `${v.quota}%`; i.style.background = v.c; i.title = `${v.nome}: ${v.testo}`; return i; }));
  const leg = mk('ul', due ? 'nz-leg nz-l2' : 'nz-leg', ...voci.map((v) => { const li = mk('li', '', v.nome, mk('b', '', v.testo)); li.style.setProperty('--c', v.c); return li; }));
  return [una, leg];
}

/** Un elenco corto: nome (anche in grassetto), una riga piccola facoltativa e un valore a destra. */
export function elenco(righe: { nome: Node | string; sotto?: Node | string; valore: string; grassetto?: boolean }[]): HTMLElement {
  return mk('ul', 'nz-el', ...righe.map((r) => mk('li', '',
    mk('span', 'nz-t', r.grassetto ? mk('b', '', r.nome) : r.nome, ...(r.sotto ? [mk('small', '', r.sotto)] : [])),
    mk('span', 'nz-q nz-num', r.valore))));
}

/** L'elenco con la barretta (le più aperte di un tipo). */
export function elencoBarre(righe: { nome: string; sotto?: string; n: number; grassetto?: boolean }[]): HTMLElement {
  const max = Math.max(1, ...righe.map((r) => r.n));
  return mk('ul', 'nz-el nz-bb', ...righe.map((r) => {
    const i = mk('i');
    i.style.width = pct((r.n / max) * 100);
    return mk('li', '',
      mk('span', 'nz-t', r.grassetto ? mk('b', '', r.nome) : r.nome, ...(r.sotto ? [mk('small', '', r.sotto)] : [])),
      mk('span', 'nz-m', i), mk('span', 'nz-q nz-num', num(r.n)));
  }));
}

/** Barre orizzontali con un valore scritto a destra. `acc` colora in terra una barra. */
export function barreOrizzontali(righe: { nome: string; sotto?: Node | string; quota: number; valore: string; acc?: boolean }[]): HTMLElement {
  return mk('ul', 'nz-bo', ...righe.map((r) => {
    const i = mk('i', r.acc ? 'nz-acc' : '');
    i.style.width = pct(r.quota);
    return mk('li', '', mk('span', 'nz-t', r.nome, ...(r.sotto ? [mk('small', '', r.sotto)] : [])), mk('span', 'nz-b', i), mk('span', 'nz-q', r.valore));
  }));
}

/** Tre o quattro cifre grosse in fila. */
export function cifre(voci: [string, string][], senzaMargine = false): HTMLElement {
  const c = mk('div', 'nz-cifre', ...voci.map(([n, e]) => mk('div', '', mk('b', 'nz-num', n), e)));
  if (senzaMargine) c.style.marginTop = '0';
  return c;
}

/** Una tabella piatta: testa e righe di testo; la prima colonna può portare una riga piccola. L'ultima riga può essere il totale. */
export function tabella(testa: string[], righe: { celle: (Node | string)[]; sotto?: string; totale?: boolean }[]): HTMLElement {
  const t = mk('table', 'nz-tab');
  t.append(mk('thead', '', mk('tr', '', ...testa.map((h) => mk('th', '', h)))));
  t.append(mk('tbody', '', ...righe.map((r) => {
    const [primo, ...altre] = r.celle;
    return mk('tr', r.totale ? 'nz-tot' : '', mk('td', '', primo!, ...(r.sotto ? [mk('small', '', r.sotto)] : [])), ...altre.map((c) => mk('td', '', c)));
  })));
  return t;
}

export function ancora(cls: string, testo: string, href: string): HTMLAnchorElement {
  const a = mk('a', cls, testo);
  a.href = href;
  return a;
}
