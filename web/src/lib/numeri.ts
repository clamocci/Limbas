// SPDX-License-Identifier: AGPL-3.0-or-later
// Pezzi comuni della scheda «Numeri» (Amministrazione) e di «I tuoi numeri» (area del curatore): periodo, durate, cifre, grafici in SVG.
// Mockup approvato: docs/Da fare/2026-12-12-metriche/mockup/ (04, 07, 07b, 07c). Contratto: contratto-fase0.md.
// Solo createElement/createElementNS e textContent: i nomi delle persone non passano mai da innerHTML.
import { COLORE_LINGUA } from './lingue';
import { mk } from './staff';

// ---- periodo -----------------------------------------------------------------------------------------------------------
export type Periodo = '7g' | '30g' | '12m';
export const PERIODI: [Periodo, string][] = [['7g', '7 giorni'], ['30g', '30 giorni'], ['12m', '12 mesi']];
export const periodoValido = (v: string | null): v is Periodo => v === '7g' || v === '30g' || v === '12m';

const ROMA = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Rome', year: 'numeric', month: '2-digit', day: '2-digit' });
/** Il giorno di oggi a Roma, «2026-12-12». */
export const oggiRoma = () => ROMA.format(new Date());
const giornoUtc = (ymd: string) => { const [y, m, d] = ymd.split('-').map(Number); return Date.UTC(y, m - 1, d); };
const comeYmd = (ms: number) => new Date(ms).toISOString().slice(0, 10);
const GIORNO_MS = 86_400_000;

/** Gli estremi (compresi) di un periodo che finisce oggi, in giorni di Roma. */
export function intervallo(p: Periodo, oggi = oggiRoma()): { from: string; to: string } {
  if (p === '12m') { const [y, m, d] = oggi.split('-').map(Number); return { from: comeYmd(Date.UTC(y - 1, m - 1, d) + GIORNO_MS), to: oggi }; }
  return { from: comeYmd(giornoUtc(oggi) - ((p === '7g' ? 7 : 30) - 1) * GIORNO_MS), to: oggi };
}
/** Il mese di oggi a Roma, «2026-12». */
export const meseRoma = (oggi = oggiRoma()) => oggi.slice(0, 7);
export const domandaPeriodo = (p: Periodo) => { const i = intervallo(p); return `?from=${i.from}&to=${i.to}`; };
const NOME_PERIODO: Record<Periodo, string> = { '7g': 'sui 7 giorni prima', '30g': 'sui 30 giorni prima', '12m': 'sui 12 mesi prima' };
export const nomeConfronto = (p: Periodo) => NOME_PERIODO[p];
export const ultimi = (p: Periodo) => (p === '7g' ? 'ultimi 7 giorni' : p === '30g' ? 'ultimi 30 giorni' : 'ultimi 12 mesi');

// ---- tipi dei dati (contratto-fase0.md) ----------------------------------------------------------------------------------
export type Counted = { value: number; previous: number; changePercent: number | null };
export type Measure = { value: number | null; previous: number | null };
export type PeriodoRisposta = { from: string; to: string; days: number; previousFrom: string; previousTo: string };
export type Settimana = { start: string; decisions: number };

// ---- formati -----------------------------------------------------------------------------------------------------------------
const NUMERO = new Intl.NumberFormat('it-IT', { useGrouping: 'always' });   // «6.210», come nei mockup
export const num = (n: number) => NUMERO.format(n);
/** «11 ore», «3 giorni»: le durate arrivano in secondi interi. */
export function durata(sec: number | null | undefined): string {
  if (sec === null || sec === undefined) return '—';
  if (sec < 60) return 'meno di un minuto';
  if (sec < 3600) { const m = Math.round(sec / 60); return m === 1 ? '1 minuto' : `${m} minuti`; }
  if (sec < 86_400) { const o = Math.max(1, Math.round(sec / 3600)); return o === 1 ? '1 ora' : `${o} ore`; }
  const g = Math.max(1, Math.round(sec / 86_400));
  return g === 1 ? '1 giorno' : `${g} giorni`;
}
/** «1,7%» */
export const percento = (n: number) => `${new Intl.NumberFormat('it-IT', { maximumFractionDigits: 1 }).format(n)}%`;
const MESI = ['gen', 'feb', 'mar', 'apr', 'mag', 'giu', 'lug', 'ago', 'set', 'ott', 'nov', 'dic'];
const MESI_LUNGHI = ['gennaio', 'febbraio', 'marzo', 'aprile', 'maggio', 'giugno', 'luglio', 'agosto', 'settembre', 'ottobre', 'novembre', 'dicembre'];
/** «21 set» da un giorno «2026-09-21». */
export const giornoCorto = (ymd: string) => { const [, m, d] = ymd.split('-').map(Number); return `${d} ${MESI[m - 1]}`; };
/** «ottobre» da un mese «2026-10». */
export const meseLungo = (ym: string) => MESI_LUNGHI[Number(ym.split('-')[1]) - 1];
export const meseBreve = (ym: string) => MESI[Number(ym.split('-')[1]) - 1];
/** «dicembre 2025» (per i titoli dei grafici, dove l'anno serve). */
export const meseConAnno = (ym: string) => `${meseLungo(ym)} ${ym.split('-')[0]}`;
/**
 * Le etichette dell'asse dei mesi: «dic», «gen»… e l'anno solo dove serve — sul primo mese, a gennaio e sull'ultimo se ricomincia
 * lo stesso nome (13 mesi: «dic 2025» … «dic 2026», mai due «dic» uguali).
 */
export function etichetteMesi(mesi: string[]): string[] {
  const anni = new Set(mesi.map((m) => m.split('-')[0]));
  return mesi.map((m, i) => {
    const conAnno = anni.size > 1 && (i === 0 || m.endsWith('-01') || (i === mesi.length - 1 && meseBreve(m) === meseBreve(mesi[0])));
    return conAnno ? `${meseBreve(m)} ${m.split('-')[0]}` : meseBreve(m);
  });
}
const ROMA_GIORNO_ORA = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Rome', year: 'numeric', month: '2-digit', day: '2-digit' });
const ORA = new Intl.DateTimeFormat('it-IT', { timeZone: 'Europe/Rome', hour: '2-digit', minute: '2-digit' });
/** «oggi», «ieri» o «4 dic» (giorni di Roma). */
export function quandoCorto(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = ROMA_GIORNO_ORA.format(new Date(iso));
  const dist = Math.round((giornoUtc(oggiRoma()) - giornoUtc(d)) / GIORNO_MS);
  return dist <= 0 ? 'oggi' : dist === 1 ? 'ieri' : giornoCorto(d);
}
/** «oggi, alle 10:42», «ieri, alle 10:42» o «il 4 dic, alle 10:42». */
export function quandoConOra(iso: string): string {
  const q = quandoCorto(iso);
  return `${q === 'oggi' || q === 'ieri' ? q : `il ${q}`}, alle ${ORA.format(new Date(iso))}`;
}
/** «il 3 dic» (per le frasi: «corretta il 3 dic»). */
export const ilGiorno = (iso: string) => `il ${giornoCorto(ROMA_GIORNO_ORA.format(new Date(iso)))}`;
export const dal = (iso: string) => giornoCorto(ROMA_GIORNO_ORA.format(new Date(iso)));
export const coloreLingua = (code: string) => COLORE_LINGUA[code] ?? '#6B655C';
/** Il primo nome di «Maria Esempio». */
export const primoNome = (nome: string) => nome.split(/\s+/)[0] ?? nome;
export const maiuscola = (t: string) => t.charAt(0).toUpperCase() + t.slice(1);
/** Le etichette che il server dà a chi non ha un nome da mostrare (stesse parole di `ReviewerReport`): non sono nomi, e non si accorciano. */
export const ETICHETTA_LASCIATO = 'una persona che ha lasciato lo staff';
export const ETICHETTA_SENZA_NOME = 'una persona senza nome';
export const haUnNome = (p: { displayName: string; left: boolean }) => !p.left && p.displayName !== ETICHETTA_LASCIATO && p.displayName !== ETICHETTA_SENZA_NOME;
/** Il nome com'è scritto a schermo, con la maiuscola anche per le etichette («Una persona senza nome»). */
export const nomeVisibile = (nome: string) => maiuscola(nome);

// ---- mattoni ---------------------------------------------------------------------------------------------------------------------
const SVG = 'http://www.w3.org/2000/svg';
export function svg<K extends keyof SVGElementTagNameMap>(tag: K, attrs: Record<string, string | number> = {}, ...kids: (Node | string)[]) {
  const e = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, String(v));
  e.append(...kids);
  return e;
}
export function iconaSpunta(ok: boolean) {
  const s = svg('svg', { width: 16, height: 16, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 2.2, 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' },
    svg('path', { d: ok ? 'M20 6 9 17l-5-5' : 'M18 6 6 18M6 6l12 12' }));
  return s;
}
export function iconaInfo() {
  return svg('svg', { width: 16, height: 16, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 2, 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' },
    svg('circle', { cx: 12, cy: 12, r: 10 }), svg('path', { d: 'M12 16v-4M12 8h.01' }));
}

/** Il pallino e il nome di una lingua (come «● Sassarese» del mockup). */
export function lingua(code: string, nome: string, extra?: string) {
  const l = mk('span', 'lg', mk('i'), extra ? `${nome} · ${extra}` : nome);
  l.style.setProperty('--c', coloreLingua(code));
  return l;
}

/** Una sezione: titolo con filetto e una nota a destra. Il corpo si riempie dopo. */
export function sezione(id: string, titolo: string, nota?: string, livello: 'h2' | 'h3' = 'h2') {
  const sec = mk('section', 'ad-sez');
  sec.id = id;
  sec.setAttribute('aria-labelledby', `${id}-t`);
  const h = mk(livello, '', titolo);
  h.id = `${id}-t`;
  sec.append(mk('div', 'ad-sez-t', h, ...(nota ? [mk('span', '', nota)] : [])));
  return sec;
}

/**
 * Una tabella fatta di righe a griglia: i ruoli ARIA rendono lette le intestazioni di colonna anche se le celle sono `div`/`span`.
 * Sul telefono l'intestazione sparisce (`display: none`) e ogni cella porta la sua etichetta (`i.tel`).
 */
export function griglia(aria: string, testa: HTMLElement, righe: HTMLElement[]): HTMLElement {
  const t = mk('div', 'nm-griglia', testa, ...righe);
  t.setAttribute('role', 'table');
  t.setAttribute('aria-label', aria);
  testa.setAttribute('role', 'row');
  for (const c of Array.from(testa.children)) c.setAttribute('role', 'columnheader');
  for (const r of righe) {
    r.setAttribute('role', 'row');
    for (const c of Array.from(r.children)) c.setAttribute('role', 'cell');
  }
  return t;
}

/** Una cifra grande: etichetta, numero, riga sotto (testo o nodi). */
export function cifra(etichetta: string, numero: string | Node, sotto: (Node | string)[] | string) {
  return mk('div', 'nm-cifra', mk('span', 'e', etichetta), mk('span', 'n', numero), mk('span', 'v', ...(Array.isArray(sotto) ? sotto : [sotto])));
}
export const fila = (cifre: HTMLElement[], tre = false) => mk('div', tre ? 'nm-cifre tre' : 'nm-cifre', ...cifre);

/** «↑ 12% sui 30 giorni prima»: verde se sale, terra se scende. Niente confronto se manca il periodo prima. */
export function variazione(c: { changePercent: number | null; previous: number }, p: Periodo): (Node | string)[] {
  if (c.changePercent === null || c.previous === 0) return [`nessun confronto: nel periodo prima non c'era niente`];
  const su = c.changePercent >= 0;
  const n = Math.round(Math.abs(c.changePercent));
  if (n === 0) return [`uguale ${nomeConfronto(p).replace(/^sui /, 'ai ')}`];
  return [mk('span', su ? 'su' : 'giu', `${su ? '↑' : '↓'} ${n}%`), ` ${nomeConfronto(p)}`];
}

/** La riga piatta «Contiamo dal …» o l'avviso, senza riquadri. */
export const riga = (testo: string) => mk('p', 'nm-vuoto', testo);
export const sotto = (testo: string) => mk('p', 'nm-sotto', testo);

// ---- grafici (SVG a mano, mai librerie) ----------------------------------------------------------------------------------
export type Barra = { titolo: string; parti: { v: number; c: string }[]; etichetta?: string };

/** Il passo «tondo» che sta in al più quattro intervalli. */
export function scala(max: number): { passo: number; n: number } {
  const m = Math.max(1, max);
  for (const base of [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000, 20000, 25000, 50000, 100000]) {
    const n = Math.ceil(m / base);
    if (n <= 4) return { passo: base, n };
  }
  const passo = Math.ceil(m / 4);
  return { passo, n: 4 };
}

/** Barre (anche impilate) con asse a sinistra e etichette sotto. `legenda`: pallini e nomi. `basso`: l'altezza ridotta del mockup. */
export function graficoBarre(o: { aria: string; barre: Barra[]; legenda: [string, string][]; ogni?: number }): HTMLElement {
  const tot = (b: Barra) => b.parti.reduce((s, p) => s + p.v, 0);
  const { passo, n } = scala(Math.max(0, ...o.barre.map(tot)));
  const cima = passo * n;
  const box = mk('div', '');
  box.style.marginTop = '14px';
  const leg = mk('div', 'nm-leg');
  for (const [nome, c] of o.legenda) { const i = mk('i'); i.style.setProperty('--c', c); leg.append(mk('span', '', i, nome)); }
  box.append(leg);

  const graf = mk('div', 'nm-graf basso');
  graf.setAttribute('role', 'img');
  graf.setAttribute('aria-label', `${o.aria}. ${o.barre.map((b) => b.titolo).join('; ')}.`);
  for (let k = 0; k <= n; k++) {
    const y = mk('span', 'y', num(k * passo));
    y.style.bottom = `${(k / n) * 100}%`;
    graf.append(y);
  }
  const s = svg('svg', { viewBox: '0 0 1000 100', preserveAspectRatio: 'none', 'aria-hidden': 'true' });
  for (let k = 1; k <= n; k++) {
    const y = (100 - (k / n) * 100).toFixed(2);
    s.append(svg('line', { x1: 0, x2: 1000, y1: y, y2: y, stroke: '#E4DED4', 'stroke-width': 1, 'vector-effect': 'non-scaling-stroke' }));
  }
  const slot = 1000 / o.barre.length;
  const larga = slot * 0.62;
  o.barre.forEach((b, i) => {
    const g = svg('g', {}, svg('title', {}, b.titolo));
    let base = 100;
    for (const p of b.parti) {
      if (p.v <= 0) continue;
      const h = (p.v / cima) * 100;
      base -= h;
      g.append(svg('rect', { x: (i * slot + slot * 0.19).toFixed(1), y: base.toFixed(2), width: larga.toFixed(1), height: h.toFixed(2), fill: p.c }));
    }
    s.append(g);
  });
  graf.append(s);
  box.append(graf);

  const x = mk('div', 'nm-x centro');
  x.setAttribute('aria-hidden', 'true');
  const ogni = o.ogni ?? 1;
  o.barre.forEach((b, i) => {
    if (!b.etichetta || i % ogni !== 0) return;
    const t = mk('span', '', b.etichetta);
    t.style.left = `${(((i + 0.5) / o.barre.length) * 100).toFixed(2)}%`;
    x.append(t);
  });
  box.append(x);
  return box;
}

/** Le settimane (lunedì) di una persona o dello staff: l'ultima è quella in corso, più chiara. */
export function graficoSettimane(aria: string, settimane: Settimana[], legenda: string): HTMLElement {
  const barre: Barra[] = settimane.map((w, i, tutte) => {
    const inCorso = i === tutte.length - 1;
    return { titolo: `Settimana dal ${giornoCorto(w.start)}: ${w.decisions === 1 ? '1 decisione' : `${w.decisions} decisioni`}${inCorso ? ' (in corso)' : ''}`, parti: [{ v: w.decisions, c: inCorso ? '#E7C9B6' : '#A9522C' }], etichetta: giornoCorto(w.start) };
  });
  return graficoBarre({ aria, barre, ogni: 2, legenda: [[legenda, '#A9522C'], ['Settimana in corso', '#E7C9B6']] });
}

/** Le barrette di una riga: ciascuna persona sulla sua scala, l'ultima (settimana in corso) più chiara. */
export function barrette(aria: string, settimane: Settimana[]): HTMLElement {
  const max = Math.max(1, ...settimane.map((w) => w.decisions));
  const box = mk('div', 'nr-spark');
  box.setAttribute('role', 'img');
  box.setAttribute('aria-label', `${aria}, dalla più vecchia alla più recente: ${settimane.map((w) => w.decisions).join(', ')}`);
  settimane.forEach((w, i) => {
    const b = mk('i', w.decisions === 0 ? 'zero' : i === settimane.length - 1 ? 'ora' : '');
    if (w.decisions > 0) b.style.setProperty('--h', `${Math.round((w.decisions / max) * 100)}%`);
    b.title = `Settimana dal ${giornoCorto(w.start)}: ${w.decisions}`;
    box.append(b);
  });
  return box;
}

// ---- barra del periodo -------------------------------------------------------------------------------------------------------------
/** Il periodo a destra; a sinistra, se c'è, l'indice della pagina. */
export function barraPeriodo(attuale: Periodo, scelto: (p: Periodo) => void, sinistra?: Node): HTMLElement {
  const g = mk('div', 'nm-periodo');
  g.setAttribute('role', 'group');
  g.setAttribute('aria-label', 'Periodo');
  for (const [p, nome] of PERIODI) {
    const b = mk('button', '', nome);
    b.type = 'button';
    b.setAttribute('aria-pressed', String(p === attuale));
    b.addEventListener('click', () => scelto(p));
    g.append(b);
  }
  return mk('div', 'nm-barra', sinistra ?? mk('span'), g);
}

/** Quanto si è letto: ok, o il codice di errore del server. */
export type Letto<T> = { ok: true; dati: T } | { ok: false; stato: number; errore: string | null };
