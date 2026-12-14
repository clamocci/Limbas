// SPDX-License-Identifier: AGPL-3.0-or-later
// Atlante = dove si dice: le zone delle lingue, le loro parole e i modi di dire, la ricerca, i paesi.
// Mockup: docs/Da fare/2026-12-08-atlante-per-lingua/ (per la scheda del paese anche 2026-12-07-atlante-dati-veri/).
// Una parola o un modo di dire senza paese sta nel paese di riferimento della sua lingua (lib/lingue.ts, `riferimento`): è la regola
// dei punti della mappa e dell'elenco dei paesi, e sta solo in `luogo`. Con il paese indicato sta in quel paese. Sempre anche nella sua lingua.
// Mockup: docs/Da fare/2026-12-09-atlante-paesi-di-riferimento/.
// La voce non c'è ancora: niente bottoni per ascoltare, niente «solo con la voce», niente conteggi delle voci.
import {
  $, GUASTO, LINGUE, a, alfabetico, apriFoglio, bloccoFoglio, bottone, bottoneFiltri, campoCerca, caricaDati, chiave, colore, etichette, forma, formaSigla, icona,
  intestazioneFoglio, linguaTag, mk, nomeLingua, numero, pal, pastiglia, perLingua, piega, quanti, segna, senzaRisultati, svg, tendina, tenendoIlFuoco,
  type Comune, type Dati, type Forma, type Parola,
} from './consulta';
import { paginaParola } from './indirizzi';
import { contaFiltro } from './metriche';
import { culturaDelPaese } from './atlante-cultura';
import { LICENZA, libera, nomiFonti, type Credito } from './fonte';
import { api } from './traduci';
import { ZONE_LINGUE, bordoZona, mescola } from './atlante-zone';
import { RIFERIMENTO_LINGUA, ZONA_LINGUA } from './lingue';
import { projectSardegna } from './sardegna-projection';
import { SARDEGNA_PATH } from './sardegna-path';

/** Una forma con la sua parola e, se il paese è un comune dell'elenco, il comune. */
type Voce = { p: Parola; f: Forma; c: Comune | null };
/** Una parola o un modo di dire in un paese: quello indicato o, se manca, il paese di riferimento della sua lingua (`rif`). */
type Pezzo = { key: string; lingua: string; c: Comune; rif: boolean };
/** `rif`: la lingua di cui è paese di riferimento, se ha pezzi senza paese. */
type Paese = { c: Comune; n: number; lingua: string; rif: string; sue: number };
/** Un modo di dire (o un proverbio) come lo manda GET /api/v1/phrases. */
type Detto = {
  id: string; text: string; language: string; meaning: string; forms: Forma[];
  sources?: { bookTitle: string | null; bookAuthor: string | null }[];
};
type Cosa = '' | 'parole' | 'detti';

const PAESI_ALL_INIZIO = 14, PAGINA = 30, PAGINA_DETTI = 20;
const telefono = matchMedia('(max-width: 760px)');
const medio = matchMedia('(max-width: 1080px)');

let dati: Dati;
let voci: Voce[] = [];
let detti: Detto[] = [];
let pezzi: Pezzo[] = [];
const stato = { q: '', paese: '', lingua: '', cosa: '' as Cosa, provincia: '' };
// Cose della sola vista: non stanno nell'indirizzo.
const vista = {
  tel: 'mappa' as 'mappa' | 'elenco',
  ordinePaesi: 'parole', cercaPaese: '', tuttiPaesi: false,
  ordineParole: 'az', cercaParole: '', mostrate: PAGINA,
  confronta: '', con: '', altro: false,
  /** La linguetta aperta nella zona di una lingua, la sua ricerca e l'ordine. */
  tab: 'parole' as 'parole' | 'detti', cercaZona: '', ordineZona: 'az', tutto: false,
  tutteTrovate: false, tuttiDetti: false,
  /** Il solo punto della mappa nel giro del Tab. */
  punto: '',
};

// ---- i nomi nelle frasi ------------------------------------------------------------------------

const minuscolo = (code: string) => nomeLingua(code).toLowerCase();
const vocale = (code: string) => /^[aeiou]/.test(minuscolo(code));
const il = (code: string) => (vocale(code) ? 'l\'' : 'il ') + minuscolo(code);
const del = (code: string) => (vocale(code) ? 'dell\'' : 'del ') + minuscolo(code);
const eElenco = (v: string[]) => (v.length < 2 ? v.join('') : `${v.slice(0, -1).join(', ')} e ${v[v.length - 1]}`);
const maiuscola = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);

// ---- calcoli ---------------------------------------------------------------------------------

const comuniDi = (code: string) => [...dati.comuni.values()].filter((c) => c.language === code).map((c) => c.name).sort(alfabetico);

/** Le lingue di una provincia: quelle dei suoi comuni e quelle scritte da un suo paese. Senza provincia, tutte. */
function lingueIn(provincia: string): string[] {
  if (!provincia) return LINGUE.map((l) => l.code);
  const qui = new Set([...dati.comuni.values()].filter((c) => c.province === provincia).map((c) => c.language));
  for (const v of voci) if (v.c?.province === provincia) qui.add(v.f.language);
  return LINGUE.map((l) => l.code as string).filter((l) => qui.has(l));
}

/** Il paese di una forma: quello indicato, se è un comune dell'elenco; se no il paese di riferimento della sua lingua. */
const luogo = (f: Forma) => (f.place && dati.comuni.get(f.place)) || dati.comuni.get(RIFERIMENTO_LINGUA[f.language]) || null;
const inPezzi = (key: string, forme: Forma[]): Pezzo[] => forme.flatMap((f) => {
  const c = luogo(f);
  return c ? [{ key, lingua: f.language, c, rif: !(f.place && dati.comuni.has(f.place)) }] : [];
});

/** I pezzi (parole e modi di dire) che passano i filtri: da qui vengono i punti e l'elenco dei paesi. */
const filtra = (lingua: string, provincia: string, cosa: Cosa = '') =>
  pezzi.filter((x) => (!lingua || x.lingua === lingua) && (!provincia || x.c.province === provincia) && (!cosa || x.key.startsWith(cosa === 'detti' ? 'd:' : 'p:')));

/** La lingua con più pezzi; a parità quella del paese nell'elenco, poi l'ordine delle lingue. */
function linguaPrevalente(lista: { lingua: string }[], c: Comune) {
  const n = new Map<string, number>();
  for (const v of lista) n.set(v.lingua, (n.get(v.lingua) ?? 0) + 1);
  return [...n].sort((x, y) => y[1] - x[1] || Number(y[0] === c.language) - Number(x[0] === c.language) || perLingua(x[0], y[0]))[0]?.[0] ?? '';
}

function paesiPezzi(lista: Pezzo[]): Paese[] {
  const per = new Map<string, Pezzo[]>();
  for (const x of lista) (per.get(x.c.name) ?? per.set(x.c.name, []).get(x.c.name)!).push(x);
  return [...per.values()].map((xs) => ({
    c: xs[0].c, n: new Set(xs.map((x) => x.key)).size,
    lingua: linguaPrevalente(xs.map((x) => ({ lingua: x.lingua })), xs[0].c),
    rif: xs.filter((x) => x.rif).map((x) => x.lingua).sort(perLingua)[0] ?? '',
    sue: new Set(xs.filter((x) => !x.rif).map((x) => x.key)).size,
  })).sort((x, y) => y.n - x.n || alfabetico(x.c.name, y.c.name));
}

/** Per il confronto fra paesi: solo le parole che hanno un paese vero (mai quelle che stanno in un paese di riferimento). */
function paesiDi(lista: Voce[]): Paese[] {
  const per = new Map<string, Voce[]>();
  for (const v of lista) if (v.c) (per.get(v.c.name) ?? per.set(v.c.name, []).get(v.c.name)!).push(v);
  return [...per.values()].map((vs) => ({
    c: vs[0].c!, n: new Set(vs.map((v) => chiave(v.p))).size,
    lingua: linguaPrevalente(vs.map((v) => ({ lingua: v.f.language })), vs[0].c!), rif: '', sue: 0,
  })).sort((x, y) => y.n - x.n || alfabetico(x.c.name, y.c.name));
}

const paroleIn = (code: string) => dati.parole.filter((p) => p.forms.some((f) => f.language === code));
const dettiIn = (code: string) => detti.filter((d) => d.language === code);

function numeri(code: string, cosa: Cosa) {
  const p = cosa === 'detti' ? 0 : paroleIn(code).length, d = cosa === 'parole' ? 0 : dettiIn(code).length;
  return [p ? quanti(p, 'parola', 'parole') : '', d ? quanti(d, 'modo di dire', 'modi di dire') : ''].filter(Boolean).join(' · ');
}

/** La lingua ha qualcosa di ciò che il filtro «Cosa» chiede. */
const haCosa = (code: string, cosa: Cosa) => !!numeri(code, cosa);
/** Cosa scrivere accanto a una lingua: i numeri; «ancora niente» solo se non ha né parole né modi di dire. */
const quantoHa = (code: string, cosa: Cosa) =>
  numeri(code, cosa) || (!numeri(code, '') ? 'ancora niente' : cosa === 'detti' ? 'nessun modo di dire' : 'nessuna parola');

/** Ciò che è scritto, trovato all'inizio di una parola del testo («casa» trova «a casa», non «incasato»). */
function contiene(testo: string, q: string) {
  const t = piega(testo);
  for (let i = t.indexOf(q); i >= 0; i = t.indexOf(q, i + 1)) if (i === 0 || !/\p{L}/u.test(t[i - 1])) return true;
  return false;
}

/** La ricerca fra parole e modi di dire, con i filtri. */
function trova(s: typeof stato) {
  const q = piega(s.q), qui = new Set(lingueIn(s.provincia));
  const passa = (f: Forma) => (!s.lingua || f.language === s.lingua)
    && (!s.provincia || (f.place ? dati.comuni.get(f.place)?.province === s.provincia : qui.has(f.language)));
  const parole = s.cosa === 'detti' ? [] : dati.parole.flatMap((p) => {
    const tutte = p.forms.filter(passa);
    const forme = contiene(p.italian, q) ? tutte : tutte.filter((f) => contiene(f.text, q));
    return forme.length ? [{ p, forme }] : [];
  }).sort((x, y) => Number(piega(x.p.italian) !== q) - Number(piega(y.p.italian) !== q) || alfabetico(x.p.italian, y.p.italian));
  const trovatiDetti = s.cosa === 'parole' ? [] : detti.filter((d) => (contiene(d.text, q) || contiene(d.meaning, q)) && d.forms.some(passa));
  return { parole, detti: trovatiDetti };
}

// ---- le fonti ------------------------------------------------------------------------------------

const creditiDi = (forme: Forma[]) => forme.map((f) => f.credit).filter((c): c is Credito => !!c);
const riservata = (c: Credito) => c.license === 'riservata';
/** La pagina del volume, quando la fonte la dice. */
const pagine = (forme: Forma[]) => [...new Set(creditiDi(forme).filter(riservata)
  .flatMap((c) => c.sources.map((s) => /pagina (\d+)/.exec(s.name)?.[1]).filter(Boolean)))].map((n) => `p. ${n}`).join(', ');

/** Il volume riservato: titolo e autori come li dà un modo di dire; se non ce n'è, il nome scritto nella fonte. */
function volume(crediti: Credito[]): (Node | string)[] {
  const nomi = new Set(crediti.flatMap((c) => c.sources.map((s) => s.name.replace(/, pagina \d+$/, ''))));
  const libro = detti.find((d) => d.forms.some((f) => f.credit && riservata(f.credit)) && d.sources?.[0]?.bookTitle)?.sources![0];
  if (nomi.size <= 1 && libro) return [mk('i', '', libro.bookTitle!), libro.bookAuthor ? `, ${libro.bookAuthor}` : ''];
  return [[...nomi].join('; ')];
}

/** La riga sotto il titolo: da dove viene ciò che si legge, detto una volta. */
function notaPagina(p: HTMLElement) {
  const forme = [...voci.map((v) => v.f), ...detti.flatMap((d) => d.forms)];
  const crediti = creditiDi(forme);
  const libere = crediti.some(libera), riservate = crediti.filter(riservata);
  p.hidden = !libere && !riservate.length;
  if (p.hidden) return;
  p.textContent = '';
  if (libere) p.append(`Diverse forme vengono da Wikizionario (${LICENZA}) e non sono ancora riviste. `);
  if (riservate.length) {
    const lingue = new Set(forme.filter((f) => f.credit && riservata(f.credit)).map((f) => f.language));
    const sassaresi = lingue.size === 1 && lingue.has('sdc');
    const tutte = forme.filter((f) => f.language === 'sdc').every((f) => f.credit && riservata(f.credit));
    p.append(!sassaresi ? 'Alcune forme e modi di dire vengono da ' : `${tutte ? 'Le' : 'Alcune'} forme e ${tutte ? 'i ' : ''}modi di dire sassaresi vengono da `,
      ...volume(riservate), ' · con il permesso dell’Istituto Bellieni, non CC BY-SA. ');
  }
  p.append(libere && !riservate.length ? 'La fonte di ognuna è nella pagina della parola. Fonti' : 'Fonti', ' e licenze in ', a('', '/dati-aperti/', 'Dati aperti'), '.');
}

/** La fonte sotto un elenco della zona. */
function fonteElenco(forme: Forma[], detto: boolean) {
  const crediti = creditiDi(forme);
  if (!crediti.length) return null;
  const p = mk('p', 'fonte-e');
  const riservate = crediti.filter(riservata), libere = crediti.filter(libera);
  const nonRiviste = crediti.every((c) => !c.reviewed);
  const tutte = riservate.length === forme.length;
  if (riservate.length) {
    p.append(tutte ? `Fonte di ${detto ? 'tutti' : 'tutte'}: ` : `Fonte di ${detto ? 'alcuni' : 'alcune'}: `, ...volume(riservate), ' · con il permesso dell’Istituto Bellieni, non CC BY-SA. ');
  }
  if (libere.length)
    p.append(`${riservate.length ? 'Altre forme' : 'Forme'} da ${nomiFonti({ license: LICENZA, reviewed: false, sources: libere.flatMap((c) => c.sources) })}, ${LICENZA}: la pagina originale è nella pagina di ogni parola. `);
  if (tutte && nonRiviste) p.append(detto ? 'Non ancora rivisti da un curatore. ' : 'Non ancora riviste da un curatore. ');
  if (detto) p.append('Ogni modo di dire si apre nella sua pagina in Frasi e proverbi.');
  else if (riservate.length) p.append('Accanto a ogni parola la pagina del volume.');
  return p;
}

// ---- indirizzo -------------------------------------------------------------------------------

function leggiIndirizzo() {
  const q = new URLSearchParams(location.search);
  const paese = q.get('paese') ?? '', provincia = q.get('provincia') ?? '', lingua = q.get('lingua') ?? '', cosa = q.get('cosa');
  stato.paese = dati.comuni.has(paese) ? paese : '';
  // «parola» è il collegamento dell'Archivio.
  stato.q = stato.paese ? '' : (q.get('q') ?? q.get('parola') ?? '').trim().slice(0, 60);
  stato.lingua = LINGUE.some((l) => l.code === lingua) ? lingua : '';
  stato.cosa = cosa === 'parole' || cosa === 'detti' ? cosa : '';
  stato.provincia = [...dati.comuni.values()].some((c) => c.province === provincia) ? provincia : '';
  vista.tel = stato.paese || stato.lingua || stato.q ? 'elenco' : 'mappa';
  azzeraVista();
}

function azzeraVista() {
  Object.assign(vista, { cercaParole: '', mostrate: PAGINA, confronta: '', con: '', altro: false, tab: 'parole', cercaZona: '', ordineZona: 'az', tutto: false, tutteTrovate: false, tuttiDetti: false });
}

function scriviIndirizzo(nuova: boolean) {
  const q = new URLSearchParams(Object.entries(stato).filter(([, v]) => v));
  history[nuova ? 'pushState' : 'replaceState']({ tel: vista.tel }, '', location.pathname + (q.size ? '?' + q : ''));
}

/** Cambia lo stato: un paese o una lingua sono un passo nella cronologia, il resto no. */
function vai(cambia: Partial<typeof stato>) {
  const passo = ('paese' in cambia && cambia.paese !== stato.paese) || ('lingua' in cambia && cambia.lingua !== stato.lingua);
  const nuovo = passo || ('q' in cambia && cambia.q !== stato.q);
  // Ciò che la persona sceglie (l'indirizzo passa da leggiIndirizzo, non di qui). Togliere non conta.
  if (cambia.lingua && cambia.lingua !== stato.lingua) contaFiltro('atlante', 'lingua', cambia.lingua);
  if (cambia.paese && cambia.paese !== stato.paese) contaFiltro('atlante', 'comune', cambia.paese);
  Object.assign(stato, cambia);
  if (nuovo) azzeraVista();
  scriviIndirizzo(passo);
  disegna();
}

const alTitolo = () => {
  // Il punto, la riga o la zona che si è premuta può non esserci più: il fuoco va al nome, non al body.
  $('dx').querySelector<HTMLElement>('h2[tabindex]')?.focus({ preventScroll: true });
  inCima();
};
const apriPaese = (nome: string) => {
  vista.tel = 'elenco';
  vista.punto = nome;
  vai({ paese: nome, q: '', lingua: '' });
  alTitolo();
};
const apriLingua = (code: string) => {
  vista.tel = 'elenco';
  vai({ lingua: code, paese: '', q: '' });
  alTitolo();
};
/** Una zona toccata sulla mappa: sul telefono si resta sulla mappa, con la riga della lingua sotto. */
const toccaZona = (code: string) => (telefono.matches ? vai({ lingua: code, paese: '', q: '' }) : apriLingua(code));
const azzera = () => { vista.tel = 'mappa'; vai({ q: '', lingua: '', cosa: '', provincia: '', paese: '' }); };
const inCima = () => { const dx = $('dx'); if (dx.getBoundingClientRect().top < 0) dx.scrollIntoView({ block: 'start' }); };

/** Un campo con i suggerimenti sotto (parola o comune). */
function conSuggerimenti(opts: {
  etichetta: string; segnaposto: string; id: string;
  voci: (testo: string) => { valore: string; righe: (Node | string)[] }[];
  scegli: (valore: string) => void;
  inviaTesto?: (testo: string) => void;
}) {
  const lista = mk('ul', 'sugg-lista');
  lista.id = opts.id;
  lista.setAttribute('role', 'listbox');
  lista.setAttribute('aria-label', opts.etichetta);
  lista.hidden = true;
  let attivo = 0, trovati: { valore: string }[] = [];
  const campo = campoCerca({ etichetta: opts.etichetta, segnaposto: opts.segnaposto, scritto: (t) => { cerca(t); if (!t) opts.inviaTesto?.(''); } });
  const { input } = campo;
  input.setAttribute('role', 'combobox');
  input.setAttribute('aria-controls', opts.id);
  input.setAttribute('aria-expanded', 'false');
  input.setAttribute('aria-autocomplete', 'list');
  const chiudi = () => { lista.hidden = true; input.setAttribute('aria-expanded', 'false'); input.removeAttribute('aria-activedescendant'); };
  const evidenzia = (i: number) => {
    attivo = i;
    [...lista.children].forEach((li, j) => li.setAttribute('aria-selected', String(i === j)));
    input.setAttribute('aria-activedescendant', `${opts.id}-${i}`);
  };
  const scegli = (v: string) => { chiudi(); opts.scegli(v); };
  function cerca(testo: string) {
    const v = opts.voci(testo);
    trovati = v;
    lista.textContent = '';
    v.forEach((x, i) => {
      const li = mk('li', '', ...x.righe);
      li.id = `${opts.id}-${i}`;
      li.setAttribute('role', 'option');
      li.addEventListener('mousedown', (e) => e.preventDefault());
      li.addEventListener('click', () => scegli(x.valore));
      lista.append(li);
    });
    if (!v.length) return chiudi();
    lista.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    evidenzia(0);
  }
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      if (!lista.hidden) scegli(trovati[attivo].valore);
      else if (input.value.trim()) opts.inviaTesto?.(input.value);
    } else if (lista.hidden) return;
    else if (e.key === 'ArrowDown') { e.preventDefault(); evidenzia((attivo + 1) % trovati.length); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); evidenzia((attivo - 1 + trovati.length) % trovati.length); }
    else if (e.key === 'Escape') { e.preventDefault(); chiudi(); }
  });
  input.addEventListener('blur', chiudi);
  return { box: mk('div', 'con-sugg', campo.box, lista), imposta: (v: string) => { campo.imposta(v); chiudi(); } };
}

// ---- mappa -----------------------------------------------------------------------------------

type Punti = { paesi: Paese[]; scelte?: Set<string>; accesi?: Set<string>; evidenza?: Set<string>; scelti?: string[]; vuoto?: Comune; etichetta?: string };

const nomePunto = (p: Paese) => p.rif
  ? `${p.c.name}, paese di riferimento ${del(p.rif)}: ${quanti(p.n, 'parola o modo di dire', 'parole e modi di dire')}`
  : `${p.c.name}, ${quanti(p.n, 'parola', 'parole')}`;

/**
 * Dove sta il nome di ogni punto acceso: in ordine, prima il paese aperto e poi chi ha più parole. A destra del punto, a sinistra
 * nella parte est dell'isola; se tocca un nome o un punto già messo prova l'altro lato; se tocca ancora si nasconde (compare al
 * passaggio del mouse o al fuoco sul punto). Il paese aperto ha sempre il nome.
 */
function postiNomi(punti: { p: Paese; x: number; y: number; r: number }[], scelti: string[]) {
  type Scatola = [number, number, number, number, string];
  const occupati: Scatola[] = punti.map(({ p, x, y, r }) => [x - r - 1, y - r - 1, x + r + 1, y + r + 1, p.c.name]);
  const tocca = (a: Scatola, b: Scatola) => a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
  const posti = new Map<string, { sinistra: boolean; nascosto: boolean }>(), nascosti: Scatola[] = [];
  const ordine = [...punti].sort((u, v) => Number(!scelti.includes(u.p.c.name)) - Number(!scelti.includes(v.p.c.name)) || v.p.n - u.p.n);
  for (const { p, x, y } of ordine) {
    const nome = p.c.name, w = nome.length * 9.6;
    const destra: Scatola = [x + 11, y - 12, x + 11 + w, y + 6, nome], sinistra: Scatola = [x - 11 - w, y - 12, x - 11, y + 6, nome];
    const lato = (x > 230 ? [true, false] : [false, true]).find((s) => {
      const box = s ? sinistra : destra;
      return box[0] > -6 && box[2] < 366 && !occupati.some((o) => o[4] !== nome && tocca(box, o));
    });
    if (lato === undefined) { posti.set(nome, { sinistra: x > 230, nascosto: !scelti.includes(nome) }); nascosti.push(x > 230 ? sinistra : destra); }
    else { posti.set(nome, { sinistra: lato, nascosto: false }); occupati.push(lato ? sinistra : destra); }
  }
  return { posti, occupati: [...occupati, ...nascosti] };
}

/** Dove sta il nome della zona: vicino al centro dei suoi comuni, in un punto che non tocca nessun punto né nome di paese; se non c'è, niente scritta. */
function postoZona(suoi: { x: number; y: number }[], testo: string, occupati: [number, number, number, number, string][]) {
  const cx = suoi.reduce((t, p) => t + p.x, 0) / suoi.length, cy = suoi.reduce((t, p) => t + p.y, 0) / suoi.length;
  const w = testo.length * 10.5;
  const prove: [number, number][] = [[26, -34]];
  for (let dx = -150; dx <= 150; dx += 8) for (let dy = -130; dy <= 130; dy += 8) prove.push([dx, dy]);
  prove.sort((a, b) => Math.hypot(a[0] - 26, a[1] + 34) - Math.hypot(b[0] - 26, b[1] + 34));
  return prove.map(([dx, dy]) => ({ x: cx + dx, y: cy + dy })).find(({ x, y }) => {
    const box = [x - 2, y - 19, x + w + 2, y + 6];
    return box[0] > -6 && box[2] < 366 && box[1] > -6 && box[3] < 670
      && suoi.some((p) => Math.hypot(p.x - (x + w / 2), p.y - (y - 6)) < 34)
      && !occupati.some((o) => box[0] < o[2] && o[0] < box[2] && box[1] < o[3] && o[1] < box[3]);
  });
}

/**
 * scelte: le lingue in evidenza (tutte se manca). paesi: i punti. accesi: i punti con un risultato (se c'è, gli altri sono grigi e
 * senza nome). Le zone sono le sette lingue sui confini comunali; al passaggio del mouse (o al fuoco) il bordo della zona intera
 * si fa più spesso e scuro, come copia del contorno sopra tutte le zone, senza eventi.
 */
function mappa(larghezza: number, o: Punti) {
  const s = larghezza / 360;
  const isola = (attributi: Record<string, string>) => svg('path', { d: SARDEGNA_PATH, ...attributi });
  const zone = svg('g', { class: 'zone', 'clip-path': 'url(#isola)' });
  const bordo = svg('path', { class: 'bordo' });
  const zoneM: SVGElement[] = [];
  const su = (z: SVGElement) => {
    for (const x of zoneM) x.classList.toggle('su', x === z);
    zone.classList.add('con-su');
    bordo.setAttribute('d', z.getAttribute('d')!);
    bordo.setAttribute('stroke', z.dataset.bordo!);
    zone.append(bordo);
  };
  const giu = () => {
    const sopra = zoneM.find((z) => z.matches(':hover')) ?? zoneM.find((z) => z === document.activeElement);
    if (sopra) return su(sopra);
    for (const x of zoneM) x.classList.remove('su');
    zone.classList.remove('con-su');
    bordo.remove();
  };
  for (const l of LINGUE) {
    const col = !o.scelte || o.scelte.has(l.code) ? ZONA_LINGUA[l.code] : mescola(ZONA_LINGUA[l.code], '#EADFCE', 0.32);
    const n = quanti(comuniDi(l.code).length, 'comune', 'comuni');
    const z = svg('path', {
      class: 'zona-m', d: ZONE_LINGUE[l.code], fill: col, stroke: col, 'stroke-width': 0.8, 'stroke-linejoin': 'round',
      'data-lingua': l.code, 'data-bordo': bordoZona(l.colore), tabindex: 0, role: 'button', 'aria-label': `${l.nome}, ${n}`,
    }, svg('title', {}, `${l.nome} · ${n}`));
    z.addEventListener('click', () => toccaZona(l.code));
    z.addEventListener('keydown', (e) => { const k = (e as KeyboardEvent).key; if (k === 'Enter' || k === ' ') { e.preventDefault(); toccaZona(l.code); } });
    z.addEventListener('mouseenter', () => su(z));
    z.addEventListener('mouseleave', () => setTimeout(giu, 0));
    z.addEventListener('focus', () => su(z));
    z.addEventListener('blur', () => setTimeout(giu, 0));
    zoneM.push(z);
    zone.append(z);
  }
  // Sul telefono la zona toccata resta evidenziata (la pagina si ridisegna: il tocco non basta).
  const toccata = telefono.matches && stato.lingua ? zoneM.find((z) => z.dataset.lingua === stato.lingua) : undefined;
  if (toccata) su(toccata);
  const radice = svg('svg', { class: 'mappa', width: larghezza, height: Math.round((larghezza * 676) / 372), viewBox: '-6 -6 372 676', role: 'group', 'aria-label': 'Mappa della Sardegna con le zone delle lingue e i paesi che hanno parole' },
    svg('defs', {}, svg('clipPath', { id: 'isola' }, isola({}))),
    isola({ class: 'isola', 'stroke-width': '0' }), zone, isola({ class: 'costa' }));
  const scelti = o.scelti ?? [];
  const spento = (p: Paese) => !!o.accesi && !o.accesi.has(p.c.name);
  const dove = o.paesi.map((p) => { const { x, y } = projectSardegna(p.c.lon, p.c.lat); return { p, x, y, r: Math.min(10, 5.6 + Math.sqrt(p.n) * 0.45) / Math.sqrt(s) }; });
  const { posti, occupati } = postiNomi(dove.filter(({ p }) => !spento(p)), scelti);
  const gruppi = dove.map(({ p, x, y, r }) => {
    const grigio = spento(p), c = colore(p.lingua), nome = nomePunto(p);
    const g = svg('g', { class: 'pt-g' });
    if (scelti.includes(p.c.name)) g.append(svg('circle', { cx: x.toFixed(1), cy: y.toFixed(1), r: (r + 9 / s).toFixed(1), fill: c, opacity: '.22', class: 'alone' }));
    const punto = svg('circle', {
      class: 'pt', cx: x.toFixed(1), cy: y.toFixed(1), r: r.toFixed(1), fill: grigio ? '#B5A68E' : c,
      'fill-opacity': grigio ? '.45' : o.evidenza && !o.evidenza.has(p.c.name) ? '.3' : '1',
      stroke: '#F7F4EE', 'stroke-width': (2 / s).toFixed(2), tabindex: -1, role: 'button', 'aria-label': nome, 'data-paese': p.c.name,
    }, svg('title', {}, nome));
    punto.addEventListener('click', () => apriPaese(p.c.name));
    punto.addEventListener('keydown', (e) => { const k = (e as KeyboardEvent).key; if (k === 'Enter' || k === ' ') { e.preventDefault(); apriPaese(p.c.name); } });
    g.append(punto);
    const posto = posti.get(p.c.name);
    if (posto) g.append(svg('text', { x: (x + (posto.sinistra ? -11 : 11)).toFixed(1), y: (y + 5).toFixed(1), 'text-anchor': posto.sinistra ? 'end' : 'start', 'font-size': 17, class: posto.nascosto ? 'lab nascosto' : 'lab' }, p.c.name));
    return { g, nascosto: !!posto?.nascosto };
  });
  // Prima i punti grandi (i piccoli restano sopra e si toccano); quelli con il nome nascosto vanno sopra, così al passaggio del mouse il nome non finisce sotto un altro punto.
  radice.append(...gruppi.filter((x) => !x.nascosto).map((x) => x.g), ...gruppi.filter((x) => x.nascosto).map((x) => x.g));
  frecce(radice);
  if (o.vuoto) {
    const { x, y } = projectSardegna(o.vuoto.lon, o.vuoto.lat);
    radice.append(svg('circle', { class: 'senza', cx: x.toFixed(1), cy: y.toFixed(1), r: (7 / s).toFixed(1), fill: '#F7F4EE', stroke: '#1C1A17', 'stroke-width': (1.6 / s).toFixed(1), 'stroke-dasharray': `${(3 / s).toFixed(1)} ${(2.2 / s).toFixed(1)}` }));
  }
  const suoi = o.etichetta ? comuniDi(o.etichetta).map((n) => projectSardegna(dati.comuni.get(n)!.lon, dati.comuni.get(n)!.lat)) : [];
  if (suoi.length) {
    const posto = postoZona(suoi, nomeLingua(o.etichetta!), [...occupati, ...dove.filter(({ p }) => spento(p)).map(({ p, x, y, r }): [number, number, number, number, string] => [x - r - 1, y - r - 1, x + r + 1, y + r + 1, p.c.name])]);
    if (posto) radice.append(svg('text', { x: posto.x.toFixed(1), y: posto.y.toFixed(1), 'font-size': 19, class: 'lab zl' }, nomeLingua(o.etichetta!)));
  }
  return radice;
}

/**
 * Un punto solo nel giro del Tab; le frecce (e Inizio, Fine) passano agli altri, da nord a sud e, a pari latitudine,
 * da ovest a est. L'ordine nel disegno resta quello per grandezza, che decide chi sta sopra.
 */
function frecce(radice: SVGElement) {
  const punti = [...radice.querySelectorAll<SVGCircleElement>('.pt')]
    .sort((x, y) => x.cy.baseVal.value - y.cy.baseVal.value || x.cx.baseVal.value - y.cx.baseVal.value);
  if (!punti.length) return;
  const scegli = (p: SVGCircleElement) => {
    for (const q of punti) q.setAttribute('tabindex', q === p ? '0' : '-1');
    vista.punto = p.dataset.paese!;
  };
  (punti.find((p) => p.dataset.paese === vista.punto) ?? punti[0]).setAttribute('tabindex', '0');
  punti.forEach((p, i) => {
    p.addEventListener('focus', () => scegli(p));
    p.addEventListener('keydown', (e) => {
      const n = punti.length;
      const j = e.key === 'ArrowDown' || e.key === 'ArrowRight' ? (i + 1) % n
        : e.key === 'ArrowUp' || e.key === 'ArrowLeft' ? (i - 1 + n) % n
          : e.key === 'Home' ? 0 : e.key === 'End' ? n - 1 : -1;
      if (j < 0) return;
      e.preventDefault();
      punti[j].focus();
    });
  });
}

const larghezzaMappa = () => (telefono.matches ? 290 : medio.matches ? 300 : 430);

function disegnaMappa(o: Punti) {
  $('mappa').replaceChildren(mappa(larghezzaMappa(), o));
}

function legenda() {
  $('legenda').replaceChildren(...LINGUE.map((l) => mk('li', '', pal(l.code), l.nome)));
}

/** Sotto la mappa: cosa sono le zone, cosa sono i punti e da dove vengono i dati. */
function copertura() {
  const conRif = LINGUE.filter((l) => pezzi.some((x) => x.rif && x.lingua === l.code));
  const proprio = pezzi.some((x) => !x.rif);
  $('copertura').replaceChildren(
    mk('b', '', 'Le zone'), ' sono le lingue, comune per comune, dalla mappa linguistica di Dch: dicono dove si parla una lingua. ',
    mk('b', '', 'I punti'), ' sono un\'altra cosa: ogni punto è un paese con almeno una parola o un modo di dire. Una parola sta nel paese in cui è stata raccolta; se la fonte dice solo la lingua, sta nel ',
    mk('b', '', 'paese di riferimento'), ` della lingua (${conRif.map((l) => `${l.riferimento} per ${il(l.code)}`).join(', ')}).`,
    proprio ? '' : ` Oggi nessuna parola ha un paese suo: i ${numero(paesiPezzi(pezzi).length)} punti sono tutti paesi di riferimento.`,
    mk('span', 'attr', 'Zone delle lingue: Dch, «Sardinia Language Map», Wikimedia Commons, CC BY-SA 3.0 · confini comunali ISTAT (via openpolis), CC BY 4.0.'));
}

// ---- le sette lingue ---------------------------------------------------------------------------

const frecciaRiga = () => svg('svg', { width: 16, height: 16, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 1.8, 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' }, svg('path', { d: 'm9 6 6 6-6 6' }));

function elencoLingue(lingue: string[]) {
  const peso = (code: string) => paroleIn(code).length + dettiIn(code).length;
  const ul = mk('ul', 'ling');
  for (const code of [...lingue].sort((x, y) => peso(y) - peso(x))) {
    const n = haCosa(code, stato.cosa);
    const b = segna(bottone('', '', () => apriLingua(code)), 'lingua:' + code);
    b.append(pal(code), mk('span', 'pn', mk('b', '', nomeLingua(code)), mk('small', '', `${quanti(comuniDi(code).length, 'comune', 'comuni')} · riferimento: ${RIFERIMENTO_LINGUA[code]}`)),
      mk('span', n ? 'ln' : 'ln niente', quantoHa(code, stato.cosa)), frecciaRiga());
    ul.append(mk('li', n ? '' : 'zero', b));
  }
  const titolo = mk('h2', '', quanti(lingue.length, 'lingua', 'lingue'));
  titolo.tabIndex = -1;
  return mk('section', 'lingue', mk('div', 'paesi-t', titolo), ul,
    mk('p', 'nota', 'Tocca una lingua per tutte le sue parole e i suoi modi di dire, con il paese o senza. Accanto, il suo paese di riferimento: dove vanno sulla mappa quelle senza paese.'));
}

/** Finché nessun paese ha parole: perché, e il proprio da trovare. */
function trovaPaese() {
  const forme = voci.map((v) => v.f), diDetti = detti.flatMap((d) => d.forms);
  const pezzi = [forme.length ? `le ${quanti(forme.length, 'forma', 'forme')}` : '', detti.length ? `i ${quanti(detti.length, 'modo di dire', 'modi di dire')}` : ''].filter(Boolean);
  const scritte = pezzi.length > 0 && forme.every((f) => f.imported) && diDetti.every((f) => f.credit);
  const campo = conSuggerimenti({
    etichetta: 'Trova il tuo paese', segnaposto: `Trova il tuo paese fra i ${numero(dati.comuni.size)} comuni`, id: 'comuni-trovati',
    voci: (t) => {
      const q = piega(t);
      if (!q) return [];
      return [...dati.comuni.values()].filter((c) => piega(c.name).includes(q) && (!stato.provincia || c.province === stato.provincia))
        .sort((x, y) => Number(!piega(x.name).startsWith(q)) - Number(!piega(y.name).startsWith(q)) || alfabetico(x.name, y.name))
        .slice(0, 8).map((c) => ({ valore: c.name, righe: [mk('span', '', c.name, ' ', mk('small', '', `· ${c.province}`))] }));
    },
    scegli: apriPaese,
  });
  campo.box.querySelector('.cerca')!.classList.add('piccola');
  return mk('section', 'sez', mk('h3', 'sez-t', 'Paesi'),
    mk('p', 'sez-p', `Nessun paese ha ancora parole proprie${scritte ? `: ${pezzi.join(' e ')} vengono da fonti scritte, che dicono la lingua ma non il paese` : ''}. Trova il tuo e aggiungi la prima parola: comparirà qui, con il suo punto.`),
    campo.box);
}

/** Dopo «Mostra altri» il bottone non c'è più: il fuoco va alla prima riga appena comparsa. */
const fuocoSu = (box: Element, riga: number) => box.querySelectorAll('li')[riga]?.querySelector<HTMLElement>('a')?.focus({ preventScroll: true });

// ---- la zona di una lingua ---------------------------------------------------------------------

function testataZona(code: string) {
  const sez = mk('section', 'zona');
  sez.style.setProperty('--l', colore(code));
  const torna = segna(bottone('torna', '', () => { vista.tel = 'elenco'; vai({ lingua: '' }); alTitolo(); }), 'torna');
  torna.append(icona('indietro'), 'Tutte le lingue');
  const titolo = mk('h2', '', nomeLingua(code));
  titolo.tabIndex = -1;
  const n = comuniDi(code).length;
  sez.append(torna, titolo, mk('p', 'sub', `${n === 1 ? 'Nella zona colorata l\'unico comune dove si parla' : `Nella zona colorata i ${numero(n)} comuni dove si parla`} ${il(code)}. `
    + `Le parole senza paese stanno sulla mappa a ${RIFERIMENTO_LINGUA[code]}, il paese di riferimento; una parola con il suo paese sta nel suo paese.`));
  return sez;
}

/** Le parole e i modi di dire della lingua che non hanno un paese (quelli che stanno nel paese di riferimento), a parole: «3 parole e 2 modi di dire». */
function senzaPaese(code: string, sep = ' e ') {
  const p = new Set(pezzi.filter((x) => x.rif && x.lingua === code && x.key.startsWith('p:')).map((x) => x.key)).size;
  const d = new Set(pezzi.filter((x) => x.rif && x.lingua === code && x.key.startsWith('d:')).map((x) => x.key)).size;
  return [p ? quanti(p, 'parola', 'parole') : '', d ? quanti(d, 'modo di dire', 'modi di dire') : ''].filter(Boolean).join(sep);
}

/** Il rimando dalla scheda di un paese alla sua lingua, dove stanno le parole senza paese. */
function ponteLingua(code: string): Node[] {
  const cosa = senzaPaese(code);
  if (!cosa) return [];
  const b = bottone('vai-l', `Vedi ${il(code)} `, () => apriLingua(code));
  b.append(icona('freccia'));
  return [mk('p', 'ponte-l', `${maiuscola(il(code))} ha anche ${cosa} senza paese: stanno a ${RIFERIMENTO_LINGUA[code]}, il paese di riferimento. `, b)];
}

const dovePaesi = (forme: Forma[]) => [...new Set(forme.map((f) => f.place).filter((p): p is string => !!p && dati.comuni.has(p)))].sort(alfabetico);

function rigaDetto(d: Detto, conLingua: boolean) {
  const testo = a('testo', '/frasi/modo/?id=' + encodeURIComponent(d.id), forma(d.language, d.text));
  const li = mk('li', '', testo, mk('span', 'az', pagine(d.forms)), mk('p', '', d.meaning));
  const dove = dovePaesi(d.forms);
  if (conLingua) li.append(linguaTag(d.language));
  if (dove.length) li.append(mk('span', 'dove', dove.join(', ')));
  return li;
}

/** La forma ha il suo paese (un comune dell'elenco). */
const haPaese = (f: Forma) => !!(f.place && dati.comuni.has(f.place));

function pannelloLingua(code: string) {
  const sez = testataZona(code);
  const parole = paroleIn(code), suoi = dettiIn(code);
  if (!parole.length && !suoi.length) {
    const agg = a('', '/parole/', 'Aggiungi la prima parola ', icona('freccia'));
    sez.append(mk('p', 'avv', `${maiuscola(del(code))} non c'è ancora nessuna parola né nessun modo di dire. Le fonti scritte usate finora non lo contengono.`),
      mk('p', 'ponte-l', 'Lo parli? ', agg));
    return sez;
  }
  const quali = [parole.length ? 'parole' : '', suoi.length ? 'modi di dire' : ''].filter(Boolean).join(' e ');
  const soloLingua = !voci.some((v) => v.f.language === code && v.c) && !suoi.some((d) => dovePaesi(d.forms).length);
  const inizio = parole.length ? 'Queste sono' : 'Questi sono';
  sez.append(mk('p', 'avv', `${inizio} ${quali} `, mk('b', '', del(code)), soloLingua
    ? ', non di un paese: la fonte dice la lingua, non dove si dicono.'
    : ': sono di un paese solo dove accanto c\'è scritto il suo nome.'));
  elencoLingua(code, sez, false);
  return sez;
}

/**
 * Linguette, ricerca e elenco delle parole e dei modi di dire di una lingua, in `sez`.
 * `senza`: solo quelli senza paese (nella scheda del paese di riferimento); se no tutti, con il paese accanto dove c'è.
 */
function elencoLingua(code: string, sez: HTMLElement, senza: boolean) {
  const parole = paroleIn(code).filter((p) => !senza || p.forms.some((f) => f.language === code && !haPaese(f)));
  const suoi = dettiIn(code).filter((d) => !senza || d.forms.every((f) => !haPaese(f)));
  const tab = stato.cosa || (parole.length ? vista.tab : 'detti');
  const linguette = mk('div', 'tab');
  linguette.setAttribute('role', 'group');
  linguette.setAttribute('aria-label', 'Cosa vedere');
  for (const [k, nome, n] of [['parole', 'Parole', parole.length], ['detti', 'Modi di dire', suoi.length]] as const) {
    if (!n) continue;
    const b = segna(bottone('', `${nome} `, () => {
      Object.assign(vista, { tab: k, cercaZona: '', ordineZona: 'az', tutto: false });
      tenendoIlFuoco(() => (stato.cosa ? vai({ cosa: k }) : disegna()));
    }), 'tab:' + k);
    b.append(mk('small', '', numero(n)));
    b.setAttribute('aria-pressed', String(tab === k));
    linguette.append(b);
  }
  sez.append(linguette);

  const detto = tab === 'detti';
  const tutti = detto ? suoi.length : parole.length;
  const corpo = mk('div');
  const riempi = () => {
    corpo.textContent = '';
    const q = piega(vista.cercaZona);
    const pagina = detto ? PAGINA_DETTI : PAGINA;
    let n: number;
    let forme: Forma[];
    if (detto) {
      const trovati = suoi.filter((d) => !q || piega(d.text).includes(q) || piega(d.meaning).includes(q))
        .sort((x, y) => (vista.ordineZona === 'altro' ? alfabetico(x.meaning, y.meaning) : alfabetico(x.text, y.text)));
      n = trovati.length;
      forme = suoi.flatMap((d) => d.forms);
      corpo.append(mk('ul', 'detti', ...(vista.tutto ? trovati : trovati.slice(0, pagina)).map((d) => rigaDetto(d, false))));
    } else {
      const righe = parole.map((p) => ({ p, forme: p.forms.filter((f) => f.language === code && (!senza || !haPaese(f))) }));
      const doppie = new Set(parole.map((p) => p.italian).filter((it, i, v) => v.indexOf(it) !== i));
      const trovate = righe.filter((r) => !q || piega(r.p.italian).includes(q) || r.forme.some((f) => piega(f.text).includes(q)))
        .sort((x, y) => (vista.ordineZona === 'altro' ? alfabetico(x.forme[0].text, y.forme[0].text) : alfabetico(x.p.italian, y.p.italian)));
      n = trovate.length;
      forme = righe.flatMap((r) => r.forme);
      corpo.append(mk('ul', 'parole', ...(vista.tutto ? trovate : trovate.slice(0, pagina)).map((r) => {
        const it = a('it', paginaParola(r.p.italian, r.p.local), r.p.italian);
        if (doppie.has(r.p.italian)) it.append(mk('small', 'cat', ` ${r.p.category}`));
        const testi = mk('span', 'forme-p', ...[...new Set(r.forme.map((f) => f.text))].map((t) => forma(code, t)));
        const dove = dovePaesi(r.forme);
        if (dove.length) testi.append(mk('span', 'dove', dove.join(', ')));
        return mk('li', '', it, testi, mk('span', 'az', pagine(r.forme)));
      })));
    }
    if (!n) corpo.append(mk('p', 'nota', `Niente ${del(code)} somiglia a «${vista.cercaZona.trim()}».`));
    if (!vista.tutto && n > pagina)
      corpo.append(segna(bottone('altri', `Mostra ${detto ? 'altri' : 'altre'} ${quanti(n - pagina, detto ? 'modo di dire' : 'parola', detto ? 'modi di dire' : 'parole')}`, () => { vista.tutto = true; riempi(); fuocoSu(corpo, pagina); }), 'altri-zona'));
    const fonte = fonteElenco(forme, detto);
    if (fonte) corpo.append(fonte);
  };
  const segnaposto = detto
    ? (tutti === 1 ? 'Cerca fra i modi di dire' : `Cerca fra i ${numero(tutti)} modi di dire, anche nel significato`)
    : (tutti === 1 ? 'Cerca fra le parole' : `Cerca fra le ${numero(tutti)} parole`);
  const cerca = campoCerca({ etichetta: segnaposto, segnaposto, valore: vista.cercaZona, piccolo: true, scritto: (t) => { vista.cercaZona = t; vista.tutto = false; riempi(); } });
  riempi();
  sez.append(mk('div', 'pz', cerca.box, tendina('Ordina', [['az', 'A–Z'], ['altro', detto ? 'Significato A–Z' : 'In sardo A–Z']], vista.ordineZona, (v) => { vista.ordineZona = v; riempi(); })), corpo);
}

// ---- la ricerca --------------------------------------------------------------------------------

function pannelloRicerca(r: ReturnType<typeof trova>) {
  const sez = mk('section', 'ris');
  const n = r.parole.length + r.detti.length;
  const pezzi = [r.parole.length ? quanti(r.parole.length, 'parola', 'parole') : '', r.detti.length ? quanti(r.detti.length, 'modo di dire', 'modi di dire') : ''].filter(Boolean).join(' e ');
  const quante = mk('div', 'nris', mk('b', '', numero(n)), ` ${n === 1 ? 'risultato' : 'risultati'} per «${stato.q}»: ${pezzi}`);
  quante.setAttribute('role', 'status');
  sez.append(quante);

  if (r.parole.length) {
    const ul = mk('ul', 'parole');
    for (const x of vista.tutteTrovate ? r.parole : r.parole.slice(0, PAGINA)) {
      const it = a('it', paginaParola(x.p.italian, x.p.local), x.p.italian, ' ', mk('span', 'cat', x.p.category));
      // La stessa grafia nella stessa lingua è una riga sola, con tutti i suoi paesi.
      const per = new Map<string, Forma[]>();
      for (const f of [...x.forme].sort((p, q) => perLingua(p.language, q.language))) {
        const k = f.language + '\n' + f.text;
        (per.get(k) ?? per.set(k, []).get(k)!).push(f);
      }
      const righe = [...per.values()].map((ff) => {
        const riga = mk('span', 'fr-r', formaSigla(ff[0].language, ff[0].text), linguaTag(ff[0].language));
        for (const nome of dovePaesi(ff)) riga.append(segna(bottone('paese-r', nome, () => apriPaese(nome)), 'paese-r:' + nome));
        return riga;
      });
      ul.append(mk('li', '', it, mk('span', 'forme-l', ...righe), mk('span', 'az', pagine(x.forme))));
    }
    sez.append(mk('h3', 'sez-t', 'Parole'), ul);
    if (!vista.tutteTrovate && r.parole.length > PAGINA)
      sez.append(segna(bottone('altri', `Mostra altre ${quanti(r.parole.length - PAGINA, 'parola', 'parole')}`, () => { vista.tutteTrovate = true; disegna(); fuocoSu($('dx').querySelector('.ris .parole')!, PAGINA); }), 'altre-trovate'));
  }
  if (r.detti.length) {
    sez.append(mk('h3', 'sez-t', 'Modi di dire'), mk('ul', 'detti', ...(vista.tuttiDetti ? r.detti : r.detti.slice(0, PAGINA_DETTI)).map((d) => rigaDetto(d, true))));
    if (!vista.tuttiDetti && r.detti.length > PAGINA_DETTI)
      sez.append(segna(bottone('altri', `Mostra altri ${quanti(r.detti.length - PAGINA_DETTI, 'modo di dire', 'modi di dire')}`, () => { vista.tuttiDetti = true; disegna(); fuocoSu($('dx').querySelector('.ris .detti')!, PAGINA_DETTI); }), 'altri-trovati'));
  }

  const trovate = new Set([...r.parole.flatMap((x) => x.forme.map((f) => f.language)), ...r.detti.map((d) => d.language)]);
  const assenti = (stato.lingua ? [] : lingueIn(stato.provincia)).filter((l) => !trovate.has(l));
  if (assenti.length)
    sez.append(mk('p', 'senza-risultati', `Nessun risultato in ${eElenco(assenti.map(nomeLingua))}: ${assenti.length === 1 ? 'la sua zona resta chiara e il suo paese grigio' : 'la loro zona resta chiara e i loro paesi grigi'} sulla mappa.`));

  const forme = r.parole.flatMap((x) => x.forme), diDetti = r.detti.flatMap((d) => d.forms);
  const p = mk('p', 'fonte-e');
  for (const [titolo, lista] of [['Forme', forme], ['Modi di dire', diDetti]] as const) {
    const crediti = creditiDi(lista);
    const libere = crediti.filter(libera), riservate = crediti.filter(riservata);
    if (!libere.length && !riservate.length) continue;
    p.append(`${titolo}: `);
    const fonti = libere.flatMap((c) => c.sources), intere = [...new Set(fonti.map((x) => x.name.replace(/, campo .*$/, '')))];
    if (libere.length) p.append(`${intere.length <= 3 ? intere.join('; ') : nomiFonti({ license: LICENZA, reviewed: false, sources: fonti })}, ${LICENZA}${riservate.length ? '; ' : '. '}`);
    if (riservate.length) p.append(...volume(riservate), ' · con il permesso dell’Istituto Bellieni, non CC BY-SA. ');
  }
  if ([...forme, ...diDetti].every((f) => !f.place)) p.append('Nessuno ha un paese: la fonte non lo indica, e sulla mappa stanno nel paese di riferimento della loro lingua.');
  if (p.textContent) sez.append(p);
  return sez;
}

// ---- elenco dei paesi --------------------------------------------------------------------------

function elencoPaesi(paesi: Paese[]) {
  const corpo = mk('div');
  const titolo = mk('h2', '', quanti(paesi.length, 'paese', 'paesi'));
  const riempi = () => {
    corpo.textContent = '';
    const q = piega(vista.cercaPaese);
    const trovati = paesi.filter((p) => !q || piega(p.c.name).includes(q))
      .sort((x, y) => (vista.ordinePaesi === 'az' ? alfabetico(x.c.name, y.c.name) : y.n - x.n || alfabetico(x.c.name, y.c.name)));
    const tutti = vista.tuttiPaesi || !!q;
    const ul = mk('ul', 'pl');
    for (const p of tutti ? trovati : trovati.slice(0, PAESI_ALL_INIZIO)) {
      const b = segna(bottone('', '', () => apriPaese(p.c.name)), 'paese:' + p.c.name);
      b.append(pal(p.lingua), mk('span', 'pn', mk('b', '', p.c.name), mk('small', '', p.rif ? `riferimento ${del(p.rif)}${p.sue ? ` · ${p.sue} ${p.sue === 1 ? 'sua' : 'sue'}` : ''}` : p.c.province)), mk('span', 'nn', numero(p.n)));
      b.setAttribute('aria-label', nomePunto(p));
      ul.append(mk('li', '', b));
    }
    corpo.append(ul);
    if (!tutti && trovati.length > PAESI_ALL_INIZIO)
      corpo.append(segna(bottone('altri', `Mostra altri ${quanti(trovati.length - PAESI_ALL_INIZIO, 'paese', 'paesi')}`, () => { vista.tuttiPaesi = true; riempi(); }), 'altri-paesi'));
    if (!q) return;
    // I comuni senza parole si trovano solo scrivendone il nome (con un filtro attivo non si può dire che non ne abbiano).
    const conParole = new Set(paesiPezzi(pezzi).map((p) => p.c.name));
    const senza = [...dati.comuni.values()].filter((c) => !conParole.has(c.name) && piega(c.name).includes(q) && (!stato.provincia || c.province === stato.provincia))
      .sort((x, y) => Number(!piega(x.name).startsWith(q)) - Number(!piega(y.name).startsWith(q)) || alfabetico(x.name, y.name)).slice(0, 8);
    const vuoti = mk('ul', 'pl senza-parole');
    for (const c of senza) {
      const b = bottone('', '', () => apriPaese(c.name));
      b.append(mk('span', 'pal nessuna'), mk('span', 'pn', mk('b', '', c.name), mk('small', '', c.province)), mk('span', 'invita', 'nessuna parola'));
      vuoti.append(mk('li', '', b));
    }
    if (senza.length) corpo.append(vuoti);
    if (!trovati.length && !senza.length) corpo.append(mk('p', 'nota', 'Nessun comune con questo nome.'));
  };
  const cerca = campoCerca({ etichetta: 'Trova un paese', segnaposto: `Trova un paese fra i ${numero(dati.comuni.size)} comuni`, valore: vista.cercaPaese, piccolo: true, scritto: (t) => { vista.cercaPaese = t; riempi(); } });
  riempi();
  const ordina = tendina('Ordina', [['parole', 'Più parole'], ['az', 'A–Z']], vista.ordinePaesi, (v) => { vista.ordinePaesi = v; riempi(); });
  return mk('section', 'paesi sez', mk('div', 'paesi-t', titolo, ordina), cerca.box,
    mk('div', 'th', mk('span', '', 'Paese'), mk('span', '', 'Parole e modi di dire')), corpo,
    mk('p', 'nota', 'I comuni che non hanno ancora parole non sono qui: si trovano scrivendo il nome, e invitano a mettere la prima.'));
}

// ---- un paese ----------------------------------------------------------------------------------

type Riga = { p: Parola; forme: Voce[] };

function righeDi(lista: Voce[]): Riga[] {
  const per = new Map<string, Riga>();
  for (const v of lista) {
    const r = per.get(chiave(v.p)) ?? per.set(chiave(v.p), { p: v.p, forme: [] }).get(chiave(v.p))!;
    if (!r.forme.some((x) => x.f.text === v.f.text && x.f.language === v.f.language)) r.forme.push(v);
  }
  return [...per.values()];
}

/** Chi altro ha questa parola, fra tutti i paesi (anche di altre lingue: si confronta per questo). */
const altriCon = (k: string, qui: string) => paesiDi(voci.filter((v) => chiave(v.p) === k && v.c && v.c.name !== qui));
const formeDi = (k: string, paese: string) => righeDi(voci.filter((v) => chiave(v.p) === k && v.c?.name === paese))[0]?.forme ?? [];

/** Sei proposte: prima una per lingua, poi chi ha più parole. */
function proposte(altri: Paese[]) {
  const lingue = new Set<string>(), prime: Paese[] = [], poi: Paese[] = [];
  const quante = new Map(paesiDi(voci).map((p) => [p.c.name, p.n]));
  for (const p of [...altri].sort((x, y) => (quante.get(y.c.name) ?? 0) - (quante.get(x.c.name) ?? 0) || alfabetico(x.c.name, y.c.name))) {
    (lingue.has(p.lingua) ? poi : prime).push(p);
    lingue.add(p.lingua);
  }
  return [...prime, ...poi].slice(0, 6);
}

function secondoPaese(k: string, qui: string) {
  const altri = altriCon(k, qui);
  if (altri.some((p) => p.c.name === vista.con)) return vista.con;
  const mie = new Set(formeDi(k, qui).map((v) => v.f.text));
  const lista = proposte(altri);
  return (lista.find((p) => formeDi(k, p.c.name).some((v) => !mie.has(v.f.text))) ?? lista[0])?.c.name ?? '';
}

function confronto(riga: Riga, qui: string, aggiorna: () => void) {
  const k = chiave(riga.p), altri = altriCon(k, qui);
  const lista = proposte(altri);
  const scelto = altri.find((p) => p.c.name === vista.con);
  if (scelto && !lista.some((p) => p.c.name === vista.con)) lista[lista.length - 1] = scelto;
  const chips = mk('div', 'chips', ...lista.map((p) => pastiglia(p.c.name, p.c.name === vista.con, () => { vista.con = p.c.name; aggiorna(); }, p.lingua)));
  if (altri.length > lista.length) {
    const voci: [string, string][] = [['', 'Altro paese…'], ...altri.map((p) => [p.c.name, p.c.name] as [string, string]).sort((x, y) => alfabetico(x[1], y[1]))];
    const t = tendina('Altro paese', voci, '', (v) => { if (v) { vista.con = v; aggiorna(); } });
    t.classList.add('chip-altro');
    chips.append(t);
  }
  const colonna = (paese: string) => {
    const f = formeDi(k, paese);
    return mk('div', 'col', mk('div', 'col-p', paese),
      ...f.map((v) => mk('div', 'col-f', formaSigla(v.f.language, v.f.text, true), linguaTag(v.f.language))));
  };
  const li = mk('li', 'confronto-li',
    mk('div', 'conf-t', `Confronta «${riga.p.italian}» con un altro paese · ${altri.length === 1 ? '1 lo ha' : `${numero(altri.length)} lo hanno`}`),
    chips, mk('div', 'due-col', colonna(qui), colonna(vista.con)));
  return li;
}

function pannelloPaese(nome: string) {
  const c = dati.comuni.get(nome)!;
  const tutte = voci.filter((v) => v.c?.name === nome);
  const filtrate = tutte.filter((v) => (!stato.lingua || v.f.language === stato.lingua) && (!stato.provincia || v.c!.province === stato.provincia));
  const sez = mk('section', 'paese');
  const torna = segna(bottone('torna', '', () => { vista.tel = 'elenco'; vai({ paese: '' }); }), 'torna');
  torna.append(icona('indietro'), 'Tutti i paesi');
  const titolo = mk('h2', '', nome);
  titolo.tabIndex = -1;
  const qui = pezzi.filter((x) => x.c.name === nome);
  const sua = qui.length ? linguaPrevalente(qui, c) : c.language ?? '';
  sez.append(torna, titolo, mk('p', 'sub', `Provincia di ${c.province}`, ...(sua ? [' · ', linguaTag(sua)] : [])));

  // Prima parte: ciò che è segnato proprio qui. Seconda: se è il paese di riferimento di una lingua, ciò che la lingua ha senza paese.
  const righe = righeDi(filtrate);
  const dettiQui = detti.filter((d) => d.forms.some((f) => f.place === nome));
  const proprie = righe.length + dettiQui.length;
  sez.append(mk('h3', 'sez-t gr', `Segnate a ${nome} · ${numero(proprie)}`));
  if (!proprie) sez.append(mk('p', 'vuoto-p', `Nessuna parola è ancora segnata proprio a ${nome}. `, a('agg', '/parole/', '+ Aggiungi la prima')));
  if (righe.length) sez.append(...paroleDelPaese(nome, righe));
  if (dettiQui.length) sez.append(mk('ul', 'detti', ...dettiQui.map((d) => rigaDetto(d, true))));

  sez.append(culturaDelPaese(nome));

  const rif = LINGUE.find((l) => l.riferimento === nome && senzaPaese(l.code))?.code;
  if (rif) {
    const blocco = mk('div');
    sez.append(mk('h3', 'sez-t gr', `${maiuscola(del(rif))}, senza paese · ${senzaPaese(rif)}`),
      mk('p', 'avv avv-r', `La fonte dice la lingua ma non il paese. Stanno qui perché ${nome} è il `, mk('b', '', 'paese di riferimento'),
        ` ${del(rif)}: non vuol dire che si dicano solo a ${nome}.`), blocco);
    elencoLingua(rif, blocco, true);
  } else if (sua) sez.append(...ponteLingua(sua));
  const piede = mk('div', 'ponte');
  if (righe.length) piede.append(a('vai', '/archivio/?paese=' + encodeURIComponent(nome), `Le parole di ${nome} nell'Archivio, con tutti i filtri `, icona('freccia')));
  piede.append(mk('p', 'invito-p', `Da te, a ${nome}, una parola si dice in un altro modo? `, a('agg', '/parole/', '+ Aggiungila')));
  sez.append(piede);
  return sez;
}

/** Linguetta, ricerca e elenco delle parole segnate in un paese, con il confronto con un altro paese. */
function paroleDelPaese(nome: string, righe: Riga[]): Node[] {
  const doppie = new Set(righe.map((r) => r.p.italian).filter((it, i, v) => v.indexOf(it) !== i));
  const corpo = mk('div');
  const riempi = () => {
    corpo.textContent = '';
    const q = piega(vista.cercaParole);
    const trovate = righe.filter((r) => !q || piega(r.p.italian).includes(q) || r.forme.some((v) => piega(v.f.text).includes(q)))
      .sort((x, y) => (vista.ordineParole === 'sardo' ? alfabetico(x.forme[0].f.text, y.forme[0].f.text) : alfabetico(x.p.italian, y.p.italian)));
    // La riga aperta resta visibile anche se sta oltre la pagina.
    const aperta = trovate.findIndex((r) => chiave(r.p) === vista.confronta);
    if (aperta >= vista.mostrate) vista.mostrate = Math.ceil((aperta + 1) / PAGINA) * PAGINA;
    const ul = mk('ul', 'parole');
    for (const r of trovate.slice(0, vista.mostrate)) {
      const k = chiave(r.p), aperta = k === vista.confronta;
      const it = a('it', paginaParola(r.p.italian, r.p.local), r.p.italian);
      if (doppie.has(r.p.italian)) it.append(mk('small', 'cat', ` ${r.p.category}`));
      const az = mk('span', 'az');
      if (altriCon(k, nome).length) {
        const b = segna(bottone(aperta ? 'conf on' : 'conf', 'Confronta', () => {
          vista.confronta = aperta ? '' : k;
          vista.con = aperta ? '' : secondoPaese(k, nome);
          aggiorna();
        }), 'conf:' + k);
        b.setAttribute('aria-expanded', String(aperta));
        b.setAttribute('aria-label', `Confronta «${r.p.italian}»`);
        az.append(b);
      }
      ul.append(mk('li', aperta ? 'aperta' : '', it, mk('span', 'forme-p', ...r.forme.map((v) => formaSigla(v.f.language, v.f.text))), az));
      if (aperta) ul.append(confronto(r, nome, aggiorna));
    }
    corpo.append(ul);
    if (!trovate.length) corpo.append(mk('p', 'nota', righe.length ? `Nessuna parola di ${nome} somiglia a «${vista.cercaParole.trim()}».` : `Nessuna parola da ${nome} con questi filtri.`));
    const resto = trovate.length - vista.mostrate;
    if (resto > 0)
      corpo.append(segna(bottone('altri', `Mostra altre ${Math.min(PAGINA, resto)} · ${numero(vista.mostrate)} di ${numero(trovate.length)}`, () => { vista.mostrate += PAGINA; riempi(); }), 'altre-parole'));
  };
  const aggiorna = () => tenendoIlFuoco(() => { riempi(); mappaCorrente(); });
  const cerca = campoCerca({ etichetta: `Cerca fra le parole di ${nome}`, segnaposto: righe.length === 1 ? `Cerca fra le parole di ${nome}` : `Cerca fra le ${numero(righe.length)} parole di ${nome}`, valore: vista.cercaParole, piccolo: true, scritto: (t) => { vista.cercaParole = t; vista.mostrate = PAGINA; riempi(); } });
  riempi();
  return [mk('div', 'pz', cerca.box, tendina('Ordina', [['az', 'A–Z'], ['sardo', 'In sardo A–Z']], vista.ordineParole, (v) => { vista.ordineParole = v; riempi(); })), corpo];
}

// ---- filtri --------------------------------------------------------------------------------------

const province = () => [...new Set([...dati.comuni.values()].map((c) => c.province))].sort(alfabetico);
const COSE: [Cosa, string][] = [['', 'Parole e modi di dire'], ['parole', 'Parole'], ['detti', 'Modi di dire']];

function disegnaTendine() {
  $('tendine').replaceChildren(
    tendina('Lingua', [['', 'Tutte'], ...LINGUE.map((l) => [l.code, l.nome] as [string, string])], stato.lingua, (v) => tenendoIlFuoco(() => vai({ lingua: v, paese: '' })), !!stato.lingua),
    tendina('Cosa', COSE, stato.cosa, (v) => tenendoIlFuoco(() => vai({ cosa: v as Cosa })), !!stato.cosa),
    tendina('Provincia', [['', 'Tutte'], ...province().map((p) => [p, p] as [string, string])], stato.provincia, (v) => tenendoIlFuoco(() => vai({ provincia: v })), !!stato.provincia));
}

/** Che cosa si vede con questi filtri: per il bottone del foglio. */
function mostraCosa() {
  if (stato.q) { const r = trova(stato); return `Mostra ${quanti(r.parole.length + r.detti.length, 'risultato', 'risultati')}`; }
  if (stato.lingua) return `Mostra ${il(stato.lingua)}`;
  return `Mostra ${quanti(lingueIn(stato.provincia).length, 'lingua', 'lingue')}`;
}

function disegnaFoglio() {
  const foglio = $<HTMLDialogElement>('foglio');
  const mostra = segna(bottone('primario', mostraCosa(), () => { vista.tel = 'elenco'; segmento(); foglio.close(); }), 'foglio-mostra');
  foglio.replaceChildren(
    intestazioneFoglio(() => cambia({ lingua: '', cosa: '', provincia: '' })),
    bloccoFoglio('Lingua', mk('div', 'chips', ...LINGUE.map((l) => pastiglia(l.nome, stato.lingua === l.code, () => cambia({ lingua: stato.lingua === l.code ? '' : l.code, paese: '' }), l.code)))),
    bloccoFoglio('Cosa', mk('div', 'chips', ...COSE.slice(1).map(([k, nome]) => pastiglia(nome, stato.cosa === k, () => cambia({ cosa: stato.cosa === k ? '' : k }))))),
    bloccoFoglio('Provincia', tendina('Provincia', [['', 'Tutte le province'], ...province().map((p) => [p, p] as [string, string])], stato.provincia, (v) => cambia({ provincia: v }), !!stato.provincia)),
    mostra);
  function cambia(x: Partial<typeof stato>) {
    tenendoIlFuoco(() => { vai(x); disegnaFoglio(); });
  }
}

function perche() {
  const dove = stato.provincia ? `In provincia di ${stato.provincia}` : 'In Sardegna';
  const lingua = stato.lingua ? ` in ${minuscolo(stato.lingua)}` : '';
  if (!stato.q) return `${dove} non c'è ancora ${stato.cosa === 'detti' ? 'nessun modo di dire' : 'nessuna parola'}${lingua}.`;
  const cosa = stato.cosa === 'parole' ? 'nessuna parola' : stato.cosa === 'detti' ? 'nessun modo di dire' : 'niente';
  return `${dove} non c'è ${cosa}${lingua} per «${stato.q}».`;
}

/** Quanto si vedrebbe togliendo un filtro. */
function suggerimenti() {
  const out: { testo: string; quanto: string; fai: () => void }[] = [];
  const prova = (testo: string, senza: Partial<typeof stato>) => {
    const s = { ...stato, ...senza };
    const qui = lingueIn(s.provincia);
    let n: number;
    if (s.q) { const r = trova(s); n = r.parole.length + r.detti.length; }
    else n = s.lingua ? Number(qui.includes(s.lingua) && (haCosa(s.lingua, s.cosa) || !haCosa(s.lingua, ''))) : qui.length;
    if (n) out.push({ testo, quanto: s.q ? quanti(n, 'risultato', 'risultati') : s.lingua ? nomeLingua(s.lingua) : quanti(n, 'lingua', 'lingue'), fai: () => vai(senza) });
  };
  if (stato.lingua) prova(nomeLingua(stato.lingua), { lingua: '' });
  if (stato.provincia) prova(stato.provincia, { provincia: '' });
  if (stato.cosa) prova(COSE.find((c) => c[0] === stato.cosa)![1], { cosa: '' });
  return out;
}

// ---- la pagina -----------------------------------------------------------------------------------

let campoParola: ReturnType<typeof campoCerca>;
let mappaCorrente = () => {};

function disegna() {
  const qui = lingueIn(stato.provincia);
  const risultati = stato.q && !stato.paese ? trova(stato) : null;
  const nessuno = !stato.paese && (risultati
    ? !risultati.parole.length && !risultati.detti.length
    // Una lingua senza niente ha la sua pagina; una che ha altro, ma non ciò che il filtro chiede, è un filtro senza risultato.
    : stato.lingua ? !qui.includes(stato.lingua) || (!haCosa(stato.lingua, stato.cosa) && haCosa(stato.lingua, '')) : !qui.length);
  const quale = stato.paese ? 'paese' : nessuno ? 'nessuno' : risultati ? 'ricerca' : stato.lingua ? 'lingua' : 'lista';
  $('pieno').dataset.stato = quale;

  if (document.activeElement !== campoParola.input) campoParola.imposta(stato.q);
  disegnaTendine();
  bottoneFiltri($('b-filtri'), [stato.lingua, stato.cosa, stato.provincia].filter(Boolean).length, () => { disegnaFoglio(); apriFoglio($<HTMLDialogElement>('foglio')); });

  const chips = [];
  if (stato.paese) chips.push({ testo: stato.paese, togli: () => vai({ paese: '' }) });
  if (stato.q) chips.push({ testo: `«${stato.q}»`, togli: () => { campoParola.imposta(''); vai({ q: '' }); } });
  if (stato.lingua) chips.push({ testo: nomeLingua(stato.lingua), lingua: stato.lingua, togli: () => vai({ lingua: '' }) });
  if (stato.cosa) chips.push({ testo: COSE.find((c) => c[0] === stato.cosa)![1], togli: () => vai({ cosa: '' }) });
  if (stato.provincia) chips.push({ testo: `Provincia: ${stato.provincia}`, togli: () => vai({ provincia: '' }) });
  etichette($('attivi'), chips, () => { campoParola.imposta(''); azzera(); });

  const tuttiP = paesiPezzi(pezzi), paesi = paesiPezzi(filtra(stato.lingua, stato.provincia, stato.cosa));
  const dx = $('dx');
  if (quale === 'paese') dx.replaceChildren(pannelloPaese(stato.paese));
  else if (quale === 'nessuno') dx.replaceChildren(senzaRisultati('Niente con questi filtri', perche(), suggerimenti(), () => { campoParola.imposta(''); azzera(); }));
  else if (quale === 'ricerca') dx.replaceChildren(pannelloRicerca(risultati!));
  else if (quale === 'lingua') dx.replaceChildren(pannelloLingua(stato.lingua));
  else dx.replaceChildren(elencoLingue(qui), tuttiP.length ? elencoPaesi(paesi) : trovaPaese());

  mappaCorrente = () => {
    const accesi = new Set(paesi.map((p) => p.c.name));
    if (quale === 'paese') {
      const scelti = [stato.paese, ...(vista.confronta && vista.con ? [vista.con] : [])];
      const c = dati.comuni.get(stato.paese)!;
      const sua = tuttiP.find((p) => p.c.name === stato.paese)?.lingua ?? c.language ?? '';
      const vuoto = tuttiP.some((p) => p.c.name === stato.paese) ? undefined : c;
      disegnaMappa({ paesi: tuttiP, scelte: new Set([sua]), evidenza: new Set(scelti), scelti, vuoto });
    } else if (quale === 'nessuno') {
      disegnaMappa({ paesi: [], scelte: new Set(stato.lingua ? [stato.lingua] : []) });
    } else if (quale === 'ricerca') {
      const trovati = [...risultati!.parole.flatMap((x) => inPezzi('p:' + chiave(x.p), x.forme)), ...risultati!.detti.flatMap((d) => inPezzi('d:' + d.id, d.forms))];
      disegnaMappa({ paesi: tuttiP, accesi: new Set(trovati.map((x) => x.c.name)), scelte: new Set([...risultati!.parole.flatMap((x) => x.forme.map((f) => f.language)), ...risultati!.detti.map((d) => d.language)]) });
    } else if (quale === 'lingua') {
      disegnaMappa({ paesi: tuttiP, accesi, scelte: new Set([stato.lingua]), etichetta: stato.lingua });
    } else disegnaMappa({ paesi: tuttiP, accesi: stato.lingua || stato.provincia || stato.cosa ? accesi : undefined, scelte: stato.provincia || stato.cosa ? new Set(qui.filter((l) => !stato.cosa || haCosa(l, stato.cosa))) : undefined });
  };
  mappaCorrente();

  const striscia = $('striscia');
  striscia.hidden = quale !== 'lingua';
  if (quale === 'lingua')
    striscia.replaceChildren(linguaTag(stato.lingua), mk('p', '', quantoHa(stato.lingua, stato.cosa)), mk('p', 'nota-s', 'Della lingua, non di un paese preciso.'));

  const nome = stato.paese || (quale === 'ricerca' ? 'Risultati' : stato.lingua ? nomeLingua(stato.lingua) : 'Lingue');
  $('seg-elenco').lastChild!.textContent = nome;
  segmento();
  const nPaesi = tuttiP.length ? paesi.length : 0;
  const scritta = quale === 'lingua'
    ? (paroleIn(stato.lingua).length ? `Vedi le parole ${del(stato.lingua)} ` : `Vedi ${il(stato.lingua)} `)
    : quale === 'ricerca' ? 'Vedi i risultati '
      : `Vedi le ${quanti(qui.length, 'lingua', 'lingue')}${nPaesi ? ` e ${quanti(nPaesi, 'paese', 'paesi')}` : ''} `;
  $('vedi-elenco').replaceChildren(scritta, icona('freccia'));
}

function segmento() {
  // La vista resta scritta nel passo della cronologia: «indietro» dalla mappa torna alla mappa.
  history.replaceState({ tel: vista.tel }, '');
  $('pieno').dataset.vista = vista.tel;
  $('seg-mappa').setAttribute('aria-pressed', String(vista.tel === 'mappa'));
  $('seg-elenco').setAttribute('aria-pressed', String(vista.tel === 'elenco'));
}

// ---- avvio ---------------------------------------------------------------------------------------

export async function avviaAtlante() {
  const [d, frasi] = await Promise.all([caricaDati(), api<{ sayings: Detto[] }>('/v1/phrases')]);
  // Senza i modi di dire la pagina direbbe «ancora niente» dove non è vero: meglio il guasto.
  if (!d || !frasi.ok || !Array.isArray(frasi.data?.sayings)) { $('stato').textContent = GUASTO; return; }
  dati = d;
  detti = frasi.data.sayings;
  voci = d.parole.flatMap((p) => p.forms.map((f) => ({ p, f, c: (f.place && d.comuni.get(f.place)) || null })));
  pezzi = [...d.parole.flatMap((p) => inPezzi('p:' + chiave(p), p.forms)), ...detti.flatMap((x) => inPezzi('d:' + x.id, x.forms))];
  $('stato').hidden = true;
  notaPagina($('nota-fonti'));

  campoParola = campoCerca({
    etichetta: 'Cerca una parola o un modo di dire', segnaposto: 'Cerca una parola o un modo di dire',
    scritto: (t) => { if (t.trim()) vista.tel = 'elenco'; vai({ q: t.trim(), paese: '' }); },
  });
  $('campo-parola').replaceChildren(campoParola.box);
  legenda();
  copertura();
  $('seg-mappa').addEventListener('click', () => { vista.tel = 'mappa'; segmento(); });
  $('seg-elenco').addEventListener('click', () => { vista.tel = 'elenco'; segmento(); });
  $('vedi-elenco').addEventListener('click', () => { vista.tel = 'elenco'; segmento(); inCima(); });
  for (const m of [telefono, medio]) m.addEventListener('change', () => { if (!telefono.matches) $<HTMLDialogElement>('foglio').close(); mappaCorrente(); });
  addEventListener('popstate', (e) => { leggiIndirizzo(); vista.tel = e.state?.tel ?? vista.tel; campoParola.imposta(stato.q); disegna(); });
  leggiIndirizzo();
  $('pieno').hidden = false;
  disegna();
}
