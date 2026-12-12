// SPDX-License-Identifier: AGPL-3.0-or-later
// Sotto le forme di una parola: «Dove si dice» (una piccola mappa con un punto per forma) e «Nelle frasi e nei proverbi» (i modi di dire
// che la contengono). Mockup: docs/Da fare/2026-12-09-revisione-ui (schermata 3). Senza dati la sezione non compare.
// I punti seguono la regola dell'Atlante: il paese della forma se c'è, altrimenti il paese di riferimento della lingua (lib/lingue.ts);
// i confini sono quelli dell'Atlante (lib/sardegna-path.ts), non se ne tiene una copia.
// Solo createElement e textContent.
import { api } from './traduci';
import { COLORE_LINGUA, NOME_LINGUA, RIFERIMENTO_LINGUA } from './lingue';
import { SARDEGNA_PATH } from './sardegna-path';
import { projectSardegna } from './sardegna-projection';
import { infoFonte, rigaFonteUnaOPermesso, fonteBreve, NUMERI, type Credito } from './fonte';
import { sigla } from './sigla';
import { indirizzoDetto, TIPO } from './frasi';

type Forma = { text: string; language: string; place: string | null };
type Comune = { name: string; lat: number; lon: number };
type Trovato = { id: string; kind: 'proverb' | 'idiom'; text: string; meaning: string; language: string; languageName: string; place: string | null; credit?: Credito | null };

const SVG = 'http://www.w3.org/2000/svg';
const MAX_DETTI = 5;

function mk<K extends keyof HTMLElementTagNameMap>(tag: K, cls = '', testo = '') {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (testo) e.textContent = testo;
  return e;
}
function sv<K extends keyof SVGElementTagNameMap>(tag: K, attr: Record<string, string>, testo = '') {
  const e = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attr)) e.setAttribute(k, v);
  if (testo) e.textContent = testo;
  return e;
}

type Punto = { lingua: string; luogo: string; forme: string[]; rif: boolean; x: number; y: number };

/** Un punto per paese e lingua: le forme dello stesso posto stanno sotto lo stesso nome. */
function punti(forme: Forma[], comuni: Map<string, Comune>): Punto[] {
  const mappa = new Map<string, Punto>();
  for (const f of forme) {
    const proprio = f.place ? comuni.get(f.place) : undefined;
    const c = proprio ?? comuni.get(RIFERIMENTO_LINGUA[f.language]);
    if (!c) continue;
    const chiave = `${f.language}\n${c.name}`;
    const p = mappa.get(chiave) ?? { lingua: f.language, luogo: c.name, forme: [], rif: !proprio, ...projectSardegna(c.lon, c.lat) };
    if (!p.forme.includes(f.text)) p.forme.push(f.text);
    mappa.set(chiave, p);
  }
  return [...mappa.values()];
}

/** I nomi accanto ai punti: a sinistra se il punto sta nella metà ovest, a destra se sta a est; si scostano se si toccano. */
function mappa(p: Punto[], parola: string) {
  const svg = sv('svg', { viewBox: '-90 -10 540 684', role: 'img', 'aria-label': `Dove si dice «${parola}»` });
  svg.append(sv('path', { class: 'dove-isola', d: SARDEGNA_PATH }));
  const lati = p.map((x) => ({ x, sx: x.x < 180 }));
  for (const lato of [true, false]) {
    let ultima = -1e9;
    for (const l of lati.filter((q) => q.sx === lato).sort((a, b) => a.x.y - b.x.y)) {
      const y = Math.max(l.x.y, ultima + 40);
      ultima = y;
      const c = COLORE_LINGUA[l.x.lingua] ?? '#6B655C';
      const g = sv('g', { style: `--c:${c}` });
      g.append(sv('circle', { class: 'dove-alone', cx: String(l.x.x), cy: String(l.x.y), r: '16' }), sv('circle', { class: 'dove-punto', cx: String(l.x.x), cy: String(l.x.y), r: '7' }));
      const t = sv('text', { class: 'dove-et', 'data-px': String(l.x.x), x: String(l.x.x + (lato ? -20 : 20)), y: String(y + 9), 'text-anchor': lato ? 'end' : 'start', fill: c }, l.x.forme.join(' / '));
      const titolo = sv('title', {}, `${l.x.forme.join(' / ')}, ${NOME_LINGUA[l.x.lingua] ?? l.x.lingua}, ${l.x.luogo}${l.x.rif ? ' (paese di riferimento)' : ''}`);
      g.append(t, titolo);
      svg.append(g);
    }
  }
  return svg;
}

function disegnaDove(sez: HTMLElement, forme: Forma[], comuni: Map<string, Comune>, parola: string) {
  const p = punti(forme, comuni);
  if (!p.length) return;
  const box = sez.querySelector<HTMLElement>('[data-dove-mappa]')!;
  box.replaceChildren(mappa(p, parola));
  const rif = p.filter((x) => x.rif).length;
  const nota = sez.querySelector<HTMLElement>('[data-dove-nota]')!;
  nota.replaceChildren(rif === p.length
    ? 'La fonte non dice il paese: i punti sono i paesi di riferimento delle lingue, come nell\'Atlante. '
    : rif ? 'Dove la forma non dice il paese, il punto è il paese di riferimento della lingua, come nell\'Atlante. ' : '');
  const a = mk('a', '', 'Apri l\'Atlante →');
  a.href = '/atlante/';
  nota.append(a, mk('br'), mk('span', 'attr-dove', 'Confini e comuni: ISTAT (via openpolis), CC BY 4.0'));
  sez.hidden = false;
  const svg = box.querySelector('svg')!;
  // Finché la sezione non si vede non c'è niente da misurare: si riprova al prossimo disegno.
  let prove = 0;
  const quando = () => { if (svg.getBoundingClientRect().width > 0) tienidentro(svg); else if (prove++ < 60) requestAnimationFrame(quando); };
  quando();
}

const VB_SINISTRA = -90, VB_DESTRA = 450;
/** Le etichette lunghe («mandigare / pappare») non devono uscire dal bordo: si portano dall'altra parte del punto, e se non basta si rimpiccioliscono. */
function tienidentro(svg: SVGSVGElement) {
  for (const t of svg.querySelectorAll<SVGTextElement>('.dove-et')) {
    const px = Number(t.dataset.px);
    const fuori = () => { const b = t.getBBox(); return b.x < VB_SINISTRA + 4 || b.x + b.width > VB_DESTRA - 4; };
    if (!fuori()) continue;
    const verso = t.getAttribute('text-anchor') === 'end' ? 'start' : 'end';
    t.setAttribute('text-anchor', verso);
    t.setAttribute('x', String(px + (verso === 'end' ? -20 : 20)));
    if (!fuori()) continue;
    // Né a destra né a sinistra: la scala per stare nello spazio che c'è dal lato più largo.
    const lato = px - 20 - (VB_SINISTRA + 4) > VB_DESTRA - 4 - (px + 20) ? 'end' : 'start';
    t.setAttribute('text-anchor', lato);
    t.setAttribute('x', String(px + (lato === 'end' ? -20 : 20)));
    const spazio = lato === 'end' ? px - 20 - (VB_SINISTRA + 4) : VB_DESTRA - 4 - (px + 20);
    const larg = t.getBBox().width;
    if (larg > spazio) t.style.fontSize = `${Math.floor(38 * spazio / larg)}px`;
  }
}

function rigaDetto(d: Trovato) {
  const li = mk('li');
  const a = mk('a', 'dd-testo');
  a.href = indirizzoDetto(d.id);
  a.append(mk('span', 'dd-tipo', TIPO[d.kind] ?? d.kind), mk('b', '', d.text), mk('i', '', `«${d.meaning}»`));
  // La fonte a licenza riservata sta su ogni riga in forma breve, come nell'elenco di Frasi e proverbi.
  if (d.credit?.license === 'riservata') a.append(mk('span', 'fonte-breve', fonteBreve(d.credit)));
  const dx = mk('span', 'dd-dx');
  const lng = mk('span', 'lng');
  lng.style.setProperty('--l', COLORE_LINGUA[d.language] ?? '#6B655C');
  lng.append(mk('span', 'pal'), d.languageName, ' ', sigla(d.language));
  dx.append(lng);
  if (d.credit) dx.append(infoFonte(d.credit, { senzaPaese: !d.place, etichetta: `Da dove viene «${d.text}»` }));
  li.append(a, dx);
  return li;
}

function disegnaDetti(sez: HTMLElement, trovati: Trovato[], parola: string) {
  if (!trovati.length) return;
  const scelti = trovati.slice(0, MAX_DETTI);
  sez.querySelector<HTMLElement>('[data-detti-elenco]')!.replaceChildren(...scelti.map(rigaDetto));
  const una = rigaFonteUnaOPermesso(scelti.map((d) => ({ credit: d.credit, place: d.place })), {
    intro: scelti.length === 1 ? 'Fonte: ' : `Fonte dei ${NUMERI[scelti.length] || scelti.length}: `, aiuto: 'La i di ogni riga dice la pagina.',
  });
  const box = sez.querySelector<HTMLElement>('[data-detti-fonte]')!;
  box.replaceChildren(...(una ? [una] : []));
  const tutte = sez.querySelector<HTMLAnchorElement>('[data-detti-tutte]')!;
  tutte.textContent = `Tutte le frasi con «${parola}» →`;
  tutte.href = '/frasi/?q=' + encodeURIComponent(parola);
  sez.hidden = false;
}

/** Riempie le due sezioni sotto le forme; ognuna compare solo se ha dati. */
export async function sezioniSotto(radice: HTMLElement, parola: string, forme: Forma[]) {
  const dove = radice.querySelector<HTMLElement>('[data-dove]')!;
  const detti = radice.querySelector<HTMLElement>('[data-detti]')!;
  const [c, r] = await Promise.all([
    forme.length ? api<(Comune & { name: string })[]>('/v1/comuni') : null,
    api<{ sayings?: Trovato[] }>('/v1/search?q=' + encodeURIComponent(parola)),
  ]);
  if (c?.ok) disegnaDove(dove, forme, new Map(c.data.map((x) => [x.name, x])), parola);
  if (r.ok) disegnaDetti(detti, r.data.sayings ?? [], parola);
  radice.hidden = dove.hidden && detti.hidden;
}
