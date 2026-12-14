// SPDX-License-Identifier: AGPL-3.0-or-later
// Sezioni «Panoramica» e «Provenienza» della scheda Numeri, e i pezzi comuni delle letture nuove (contratto-fasi1-2.md, §5).
// Mockup approvati: 01, 01b e 05. Solo totali, solo createElement e textContent. Una parte senza dati non si mostra.
import { mk } from './staff';
import { api } from './traduci';
import {
  cifra, fila, giornoCorto, griglia, iconaInfo, iconaSpunta, intervallo, meseLungo, num, oggiRoma, percento, riga, scala, sezione, sotto, svg, variazione,
  type Counted, type Letto, type Periodo, type PeriodoRisposta,
} from './numeri';

// ---- letture ------------------------------------------------------------------------------------------------------------
/** Come comincia ogni risposta nuova. */
export type Intestazione = { enabled: boolean; countingSince: string | null; period: PeriodoRisposta };

export async function leggiNumeri<T>(percorso: string): Promise<Letto<T>> {
  const r = await api<T>(percorso);
  if (!r.ok) return { ok: false, stato: r.status, errore: (r.data as { error?: string } | null)?.error ?? null };
  // Un 200 che non è la risposta attesa (una pagina, un corpo vuoto) è un guasto, non «niente».
  return (r.data as Partial<Intestazione> | null)?.period ? { ok: true, dati: r.data } : { ok: false, stato: 0, errore: null };
}

const giorni = (da: string, a: string) => Math.round((Date.parse(a) - Date.parse(da)) / 86_400_000);
/** Meno di sette giorni di conteggio: niente andamento né confronti (mockup 01b). */
export const pochiDati = (i: Intestazione, oggi = oggiRoma()) => i.countingSince === null || giorni(i.countingSince, oggi) < 7;
export const giorniContati = (i: Intestazione, oggi = oggiRoma()) => (i.countingSince === null ? 0 : giorni(i.countingSince, oggi) + 1);
export const giornoLungo = (ymd: string) => `${Number(ymd.split('-')[2])} ${meseLungo(ymd.slice(0, 7))}`;

// ---- mattoni ------------------------------------------------------------------------------------------------------------
export type Voce = { nome: Node | string; sotto?: Node | string; quota: number; valore: string; classe?: string; colore?: string };

/** L'elenco breve con la barretta (`ul.nm-lista`). */
export function lista(voci: Voce[]): HTMLElement {
  return mk('ul', 'nm-lista', ...voci.map((v) => {
    const i = mk('i');
    i.style.width = `${Math.max(0, Math.min(100, v.quota))}%`;
    if (v.colore) i.style.setProperty('--c', v.colore);
    const t = mk('span', 't', v.nome, ...(v.sotto ? [mk('small', '', v.sotto)] : []));
    const b = mk('span', 'b', i);
    b.setAttribute('aria-hidden', 'true');
    return mk('li', v.classe ?? '', t, b, mk('span', 'q nm-num', v.valore));
  }));
}
/** La quota di ciascuna rispetto alla più grande. */
export const suMassimo = (n: number, voci: { count: number }[]) => (100 * n) / Math.max(1, ...voci.map((v) => v.count));

export function blocco(id: string, titolo: string, nota: string | undefined, ...corpo: Node[]) {
  const s = sezione(id, titolo, nota, 'h3');
  s.append(...corpo);
  return s;
}
export function lineaInfo(classe: 'nm-inizio' | 'nm-soglia', ...testo: (Node | string)[]) {
  return mk('p', classe, iconaInfo(), mk('span', '', ...testo));
}
function ancora(classe: string, testo: string, href: string) {
  const a = mk('a', classe, testo);
  a.href = href;
  return a;
}

// ---- visite --------------------------------------------------------------------------------------------------------------
export type Giorno = { day: string; visits: number; visitors: number; restarted: boolean };
export type Visite = Intestazione & {
  visits: Counted;
  visitorsPerDay: { average: number; max: number; maxDay: string | null };
  searches: Counted;
  searchesNotFoundShare: number;
  cardsOpened: Counted;
  submitted: Counted;
  approved: number;
  daily: Giorno[];
  pages: { page: string; count: number }[];
  sources: { source: string; count: number; share: number }[];
  campaigns: { name: string; count: number }[];
  devices: { device: string; count: number; share: number }[];
  browserLanguages: { language: string; count: number; share: number }[];
  shares: { type: string; count: number }[];
};

const PAGINE: Record<string, string> = {
  home: 'Home', parole: 'Traduci le parole', parola: 'Scheda di una parola', 'parole-aggiungi': 'Aggiungi una parola', frasi: 'Frasi e proverbi',
  frase: 'Scheda di una frase', modo: 'Scheda di un modo di dire', 'frasi-aggiungi': 'Aggiungi un proverbio', atlante: 'Atlante', archivio: 'Parole',
  cultura: 'Cultura', 'cultura-sezione': 'Cultura: le raccolte', 'cultura-pezzo': 'Cultura: un testo', 'cultura-autore': 'Cultura: un autore',
  'cultura-aggiungi': 'Aggiungi in Cultura', contribuisci: 'Contribuisci', traduci: 'Traduci Macondo', revisione: 'Revisione', 'chi-siamo': 'Chi siamo',
  contatti: 'Contatti', 'dati-aperti': 'Dati aperti', entra: 'Entra o registrati', profilo: 'Profilo', privacy: 'Privacy', invito: 'Invito',
  regole: 'Regole del sassarese', '404': 'Pagina non trovata', altro: 'Altre pagine',
};

/** Le provenienze come nel mockup: Wikipedia, scuole e il resto stanno in «Altri siti». */
const PROVENIENZE: { nome: string; sotto?: string; di: string[] }[] = [
  { nome: 'Diretto', sotto: 'indirizzo scritto, salvato o da un\'app che non lo dice', di: ['diretto'] },
  { nome: 'WhatsApp e campagne', sotto: 'link con ?da=', di: ['campagna'] },
  { nome: 'Motori di ricerca', sotto: 'Google, Bing, DuckDuckGo…', di: ['ricerca'] },
  { nome: 'Social', sotto: 'Facebook, Instagram…', di: ['social'] },
  { nome: 'Macondo', di: ['macondo'] },
  { nome: 'Altri siti', sotto: 'Wikipedia, siti di scuole e altro', di: ['wikipedia', 'scuola', 'altro'] },
];
export function provenienze(sources: Visite['sources']) {
  return PROVENIENZE.map((p) => {
    const sue = sources.filter((s) => p.di.includes(s.source));
    return { ...p, count: sue.reduce((n, s) => n + s.count, 0), share: Math.round(sue.reduce((n, s) => n + s.share, 0) * 10) / 10 };
  }).filter((p) => p.count > 0);
}
function listaProvenienze(v: Visite, conCampagne: boolean): HTMLElement {
  const gruppi = provenienze(v.sources);
  const max = Math.max(1, ...gruppi.map((g) => g.count));
  const voci: Voce[] = [];
  for (const g of gruppi) {
    voci.push({ nome: g.nome, sotto: g.sotto, quota: (100 * g.count) / max, valore: percento(g.share) });
    if (conCampagne && g.di.includes('campagna'))
      for (const c of v.campaigns) voci.push({ classe: 'sub', nome: c.name === 'altra' ? 'altre campagne' : c.name, quota: (100 * c.count) / max, valore: num(c.count) });
  }
  return lista(voci);
}
const listaPagine = (v: Visite, quante: number) => lista(v.pages.slice(0, quante).map((p) => ({ nome: PAGINE[p.page] ?? p.page, quota: suMassimo(p.count, v.pages), valore: num(p.count) })));

/** Visite e visitatori per giorno: due barre una dentro l'altra, un punto nei giorni di un rilascio. */
function andamento(v: Visite): Node[] {
  const giorno = v.daily;
  const { passo, n } = scala(Math.max(0, ...giorno.map((g) => g.visits)));
  const cima = passo * n;
  const titolo = mk('h3', '', 'Visite per giorno');
  const leg = mk('div', 'nm-leg');
  for (const [nome, c, punto] of [['Visite', '#E7C9B6'], ['Visitatori del giorno', '#A9522C'], ['Giorno di un rilascio', '#2E6B66', 'punto']]) {
    const i = mk('i', punto ?? '');
    i.style.setProperty('--c', c!);
    leg.append(mk('span', '', i, nome!));
  }
  const graf = mk('div', 'nm-graf');
  graf.setAttribute('role', 'img');
  graf.setAttribute('aria-label', `Visite e visitatori per giorno, dal ${giornoCorto(v.period.from)} al ${giornoCorto(v.period.to)}`);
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
  const slot = 1000 / Math.max(1, giorno.length);
  const rilasci = mk('div', 'nm-ril');
  rilasci.setAttribute('aria-hidden', 'true');
  const x = mk('div', 'nm-x');
  x.setAttribute('aria-hidden', 'true');
  const ogni = Math.max(1, Math.ceil(giorno.length / 5));
  giorno.forEach((g, i) => {
    const gruppo = svg('g', {}, svg('title', {}, `${giornoCorto(g.day)}: ${num(g.visits)} visite, ${num(g.visitors)} visitatori${g.restarted ? ' (giorno di un rilascio)' : ''}`));
    for (const [valore, colore] of [[g.visits, '#E7C9B6'], [g.visitors, '#A9522C']] as const) {
      const h = (valore / cima) * 100;
      gruppo.append(svg('rect', { x: (i * slot + slot * 0.15).toFixed(2), y: (100 - h).toFixed(2), width: (slot * 0.7).toFixed(2), height: h.toFixed(2), fill: colore }));
    }
    s.append(gruppo);
    const centro = `${(((i + 0.5) / giorno.length) * 100).toFixed(2)}%`;
    if (g.restarted) { const p = mk('span', 'ril'); p.style.left = centro; rilasci.append(p); }
    // Le etichette ogni tanto, e l'ultima: quella prima dell'ultima si salta se le starebbe addosso.
    const ultimo = i === giorno.length - 1;
    if (ultimo || (i % ogni === 0 && giorno.length - 1 - i > ogni / 2)) { const t = mk('span', '', giornoCorto(g.day)); t.style.left = centro; x.append(t); }
  });
  graf.append(s, rilasci);
  return [mk('div', 'nm-graf-t', titolo, leg), graf, x,
    sotto('I visitatori si contano giorno per giorno: la stessa persona domani è un\'altra. Per settimane e mesi si mostra la media. Nei giorni di un rilascio possono risultare un po\' di più.')];
}

function scaricaCsv(p: Periodo) {
  const i = intervallo(p);
  return ancora('nm-tutto', 'Scarica i numeri (CSV)', `/api/v1/admin/metrics.csv?from=${i.from}&to=${i.to}`);
}

export function disegnaPanoramica(corpo: HTMLElement, v: Visite, p: Periodo): void {
  if (!v.enabled) corpo.append(mk('p', 'nm-nota-spenta', 'Il conteggio è spento: si vede solo quello che è stato contato prima.'));
  if (v.countingSince === null) { corpo.append(riga('Non c\'è ancora niente: da qui in poi i numeri crescono giorno per giorno.')); return; }
  const pochi = pochiDati(v);
  if (pochi) corpo.append(lineaInfo('nm-inizio', 'Contiamo dal ', mk('b', '', giornoLungo(v.countingSince)), ': da qui in poi i numeri crescono giorno per giorno. Andamento e confronti compaiono dopo i primi sette giorni.'));

  const n = giorniContati(v);
  const massimo = v.visitorsPerDay.maxDay ? ` · massimo ${num(v.visitorsPerDay.max)} il ${giornoCorto(v.visitorsPerDay.maxDay)}` : '';
  const breve = (c: Counted, coda: string): (Node | string)[] => (c.changePercent === null || c.previous === 0 ? [coda] : [variazione(c, p)[0]!, ` · ${coda}`]);
  const senzaEsito = v.searches.value > 0 ? `${percento(v.searchesNotFoundShare)} senza risultato` : 'nessuna ricerca';
  const approvati = `${num(v.approved)} ${v.approved === 1 ? 'approvato' : 'approvati'}`;
  corpo.append(fila([
    cifra('Visite', num(v.visits.value), pochi ? [`in ${n === 1 ? '1 giorno' : `${n} giorni`}`] : variazione(v.visits, p)),
    cifra('Visitatori al giorno', num(Math.round(v.visitorsPerDay.average)), [pochi ? 'media' : `media${massimo}`]),
    cifra('Ricerche', num(v.searches.value), pochi ? [senzaEsito] : breve(v.searches, senzaEsito)),
    cifra('Contributi inviati', num(v.submitted.value), pochi ? [approvati] : breve(v.submitted, approvati)),
  ]));
  if (!pochi) corpo.append(...andamento(v));

  const due = mk('div', 'nm-due');
  if (v.pages.length) due.append(blocco('panoramica-pagine', 'Pagine più viste', undefined, listaPagine(v, 6), ancora('nm-tutto', 'Che cosa si consulta →', '#consultazione')));
  if (provenienze(v.sources).length) due.append(blocco('panoramica-provenienza', 'Da dove arrivano', undefined, listaProvenienze(v, false), ancora('nm-tutto', 'Provenienza e dispositivi →', '#provenienza')));
  if (due.childElementCount) corpo.append(due);
  corpo.append(scaricaCsv(p));
}

// ---- provenienza ---------------------------------------------------------------------------------------------------------
export type Tecnica = Intestazione & {
  rejected429: { policy: string; count: number }[];
  routes: { route: string; requests: number; errors4xx: number; errors5xx: number; slow: number }[];
};

const DISPOSITIVI: Record<string, [string, string]> = { telefono: ['Telefono', '#A9522C'], computer: ['Computer', '#2E6B66'], tablet: ['Tablet', '#C9BFAF'] };
const LINGUE_BROWSER: Record<string, string> = { it: 'Italiano', en: 'Inglese', de: 'Tedesco', fr: 'Francese', es: 'Spagnolo', pt: 'Portoghese', ca: 'Catalano', altro: 'Altre' };
const CONDIVISIONI: Record<string, string> = { immagine: 'Immagini condivise o scaricate', link: 'Link copiati' };
const COME = [
  'Nessun cookie, e niente salvato nel browser di chi visita.',
  'L\'indirizzo IP serve un istante, per non contare due volte la stessa persona nello stesso giorno. Le statistiche non lo scrivono da nessuna parte.',
  'Si tengono solo totali per giorno: da qui non si risale a nessuno.',
  'Per questo i visitatori si contano giorno per giorno, non per mese.',
  'Le campagne e le lingue del browser con meno di 5 visite nel periodo finiscono in «altre».',
  'Nessun servizio di altri: tutto sta sul server e nel database di Limbas.',
];

const tecnicaVuota = (t: Tecnica | null) => !t || (!t.routes.length && !t.rejected429.length);
export const provenienzaVuota = (v: Visite, t: Tecnica | null) => v.visits.value === 0 && tecnicaVuota(t);

/** La salute del sito, in fondo: le rotte con errori o lente e le richieste respinte per troppa frequenza. */
function salute(t: Tecnica): HTMLElement {
  const parti: Node[] = [];
  if (t.routes.length) {
    const testa = mk('div', 'nm-tec testa', mk('span', '', 'ROTTA'), mk('span', '', 'RICHIESTE'), mk('span', '', '4XX'), mk('span', '', '5XX'), mk('span', '', 'LENTE'));
    const righe = t.routes.map((r) => mk('div', 'nm-tec', mk('span', '', r.route),
      ...([['richieste', r.requests], ['4xx', r.errors4xx], ['5xx', r.errors5xx], ['lente', r.slow]] as const).map(([nome, n]) => mk('span', '', mk('i', 'tel', `${nome} `), num(n)))));
    parti.push(griglia('Rotte con errori o lente', testa, righe), sotto('«Lente»: richieste da un secondo in su.'));
  }
  if (t.rejected429.length)
    parti.push(mk('p', 'nm-sotto', 'Richieste respinte perché troppo frequenti (429): ' + t.rejected429.map((r) => `${r.policy} ${num(r.count)}`).join(' · ')));
  return blocco('provenienza-salute', 'Salute del sito', 'errori e lentezze', ...parti);
}

export function disegnaProvenienza(corpo: HTMLElement, v: Visite, t: Tecnica | null): void {
  if (v.sources.length) corpo.append(blocco('provenienza-da', 'Da dove arrivano', `${num(v.visits.value)} visite`, listaProvenienze(v, true)));
  if (v.devices.length) {
    const barra = mk('div', 'nm-divisa'), leg = mk('div', 'nm-divisa-leg');
    barra.setAttribute('aria-hidden', 'true');
    for (const d of v.devices) {
      const [nome, colore] = DISPOSITIVI[d.device] ?? [d.device, '#C9BFAF'];
      const i = mk('i'), k = mk('i');
      i.style.width = `${d.share}%`;
      i.style.setProperty('--c', colore);
      k.style.setProperty('--c', colore);
      barra.append(i);
      leg.append(mk('span', '', k, `${nome} `, mk('b', '', percento(d.share))));
    }
    corpo.append(blocco('provenienza-dispositivi', 'Telefono o computer', undefined, barra, leg));
  }
  const due = mk('div', 'nm-due');
  if (v.browserLanguages.length)
    due.append(blocco('provenienza-lingue', 'Lingua del browser', undefined, lista(v.browserLanguages.map((l) => (
      { nome: LINGUE_BROWSER[l.language] ?? l.language, quota: suMassimo(l.count, v.browserLanguages), valore: percento(l.share), classe: l.language === 'altro' ? 'altro' : '' })))));
  if (v.shares.some((s) => s.count > 0))
    due.append(blocco('provenienza-condivisioni', 'Condivisioni', undefined, lista(v.shares.map((s) => ({ nome: CONDIVISIONI[s.type] ?? s.type, quota: suMassimo(s.count, v.shares), valore: num(s.count) })))));
  if (due.childElementCount) corpo.append(due);
  if (!tecnicaVuota(t)) corpo.append(salute(t!));

  const come = mk('section', 'nm-come');
  come.setAttribute('aria-labelledby', 'come-t');
  const h = mk('h3', '', 'Come contiamo');
  h.id = 'come-t';
  come.append(h, mk('ul', '', ...COME.map((testo) => mk('li', '', iconaSpunta(true), mk('span', '', testo)))),
    mk('p', '', 'Lo stesso testo, per chi visita, è nell\'', ancora('', 'informativa privacy', '/privacy/'), '.'));
  corpo.append(come);
}
