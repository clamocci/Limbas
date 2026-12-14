// SPDX-License-Identifier: AGPL-3.0-or-later
// Archivio = tutte le parole: ricerca, lettere, filtri con i conteggi. Mockup: docs/Da fare/2026-12-07-atlante-dati-veri/.
// La voce non c'è ancora: niente colonna «Voci», niente filtro «Voce», niente bottoni per ascoltare.
import { api } from './traduci';
import { contaFiltro, contaRicerche } from './metriche';
import {
  $, GUASTO, LINGUE, a, alfabetico, apriFoglio, bloccoFoglio, bottone, bottoneFiltri, campoCerca, caricaDati, etichette, formaSigla, icona,
  intestazioneFoglio, mk, nomeLingua, notaFonti, paginaParola, aggiungiParola, numero, pal, pastiglia, perLingua, piega, quanti, segna, senzaRisultati, sigla, tendina, tenendoIlFuoco,
  type Dati, type Etichetta, type Forma, type Parola, type Suggerimento,
} from './consulta';

const PAGINA = 30;
const LETTERE = 'ABCDEFGHIJKLMNOPQRSTUVZ'.split('');
const CATEGORIE = ['nome', 'verbo', 'aggettivo', 'avverbio', 'altro'];
/** «nome m» e «nome f» stanno insieme; tutto ciò che non è fra i quattro è «altro». */
const gruppo = (c: string) => (c.startsWith('nome') ? 'nome' : CATEGORIE.includes(c) ? c : 'altro');

type Filtri = { q: string; lettera: string; lingue: string[]; province: string[]; paesi: string[]; categorie: string[] };
const nessuno = (): Filtri => ({ q: '', lettera: '', lingue: [], province: [], paesi: [], categorie: [] });

let dati: Dati;
let filtri = nessuno();
let ordine = 'az';
let mostrate = PAGINA;
let cercaPaese = '';
let tutteLeProvince = false;

// Che cosa c'è nei dati: decide quali filtri servono.
let lingue: string[] = [], province: string[] = [], paesi: string[] = [];

// ---- calcoli ---------------------------------------------------------------------------------

const provinciaDi = (f: Forma) => (f.place ? dati.comuni.get(f.place)?.province : undefined);
const paeseDi = (f: Forma) => (f.place && dati.comuni.has(f.place) ? f.place : undefined);

/** La forma passa i filtri di lingua e di luogo (paese o provincia: basta uno dei scelti). */
function passa(f: Forma, x: Filtri) {
  if (x.lingue.length && !x.lingue.includes(f.language)) return false;
  if (!x.paesi.length && !x.province.length) return true;
  return x.paesi.includes(paeseDi(f) ?? '') || x.province.includes(provinciaDi(f) ?? '');
}

/** Le forme che restano di una parola, o niente se la parola non passa. */
function forme(p: Parola, x: Filtri): Forma[] {
  if (x.categorie.length && !x.categorie.includes(gruppo(p.category))) return [];
  if (x.lettera && !piega(p.italian).startsWith(x.lettera.toLowerCase())) return [];
  const f = p.forms.filter((v) => passa(v, x));
  const q = piega(x.q);
  // Una parola senza italiano si trova anche da cosa vuol dire.
  if (q && !piega(p.italian).includes(q) && !f.some((v) => piega(v.text).includes(q)) && !(p.local && piega(p.means ?? '').includes(q))) return [];
  return f;
}

const conta = (x: Filtri) => dati.parole.reduce((n, p) => n + Number(forme(p, x).length > 0), 0);

/** Quante parole per ogni valore di un gruppo di filtri, con tutti gli altri filtri applicati. */
function conteggi(senza: Partial<Filtri>, valori: (p: Parola, f: Forma) => string | undefined) {
  const x = { ...filtri, ...senza };
  const n = new Map<string, number>();
  for (const p of dati.parole)
    for (const v of new Set(forme(p, x).map((f) => valori(p, f))))
      if (v) n.set(v, (n.get(v) ?? 0) + 1);
  return n;
}

function risultati() {
  const q = piega(filtri.q);
  const inizia = (r: { p: Parola; f: Forma[] }) => Number(piega(r.p.italian).startsWith(q) || r.f.some((v) => piega(v.text).startsWith(q)));
  return dati.parole.map((p) => ({ p, f: forme(p, filtri) })).filter((r) => r.f.length).sort((x, y) => {
    const az = alfabetico(x.p.italian, y.p.italian) || alfabetico(x.p.category, y.p.category);
    if (ordine === 'za') return -az;
    if (ordine === 'forme') return uniche(y.f).length - uniche(x.f).length || az;
    return (q ? inizia(y) - inizia(x) : 0) || az;
  });
}

/** La stessa grafia nella stessa lingua è una forma sola, con i suoi paesi. */
function uniche(f: Forma[]) {
  const per = new Map<string, { language: string; text: string; paesi: string[] }>();
  for (const v of f) {
    const k = v.language + '\n' + v.text;
    const u = per.get(k) ?? per.set(k, { language: v.language, text: v.text, paesi: [] }).get(k)!;
    const paese = paeseDi(v);
    if (paese && !u.paesi.includes(paese)) u.paesi.push(paese);
  }
  // Prima una forma per lingua, poi le altre.
  const viste = new Map<string, number>();
  return [...per.values()].sort((x, y) => perLingua(x.language, y.language))
    .map((u) => { const giro = viste.get(u.language) ?? 0; viste.set(u.language, giro + 1); return { u, giro }; })
    .sort((x, y) => x.giro - y.giro || perLingua(x.u.language, y.u.language)).map((x) => x.u);
}

// ---- indirizzo -------------------------------------------------------------------------------

const ELENCHI = [['lingua', 'lingue'], ['provincia', 'province'], ['paese', 'paesi'], ['categoria', 'categorie']] as const;

function leggiIndirizzo() {
  const u = new URLSearchParams(location.search);
  filtri = nessuno();
  filtri.q = (u.get('q') ?? '').slice(0, 60);
  const lettera = (u.get('lettera') ?? '').toUpperCase();
  filtri.lettera = LETTERE.includes(lettera) ? lettera : '';
  const ammessi = { lingue: LINGUE.map((l) => l.code as string), province: [...new Set([...dati.comuni.values()].map((c) => c.province))], paesi: [...dati.comuni.keys()], categorie: CATEGORIE };
  for (const [nome, campo] of ELENCHI) filtri[campo] = (u.get(nome) ?? '').split(',').filter((v) => ammessi[campo].includes(v));
  ordine = ['za', 'forme'].includes(u.get('ordine') ?? '') ? u.get('ordine')! : 'az';
}

function scriviIndirizzo() {
  const u = new URLSearchParams();
  if (filtri.q.trim()) u.set('q', filtri.q.trim());
  if (filtri.lettera) u.set('lettera', filtri.lettera);
  for (const [nome, campo] of ELENCHI) if (filtri[campo].length) u.set(nome, filtri[campo].join(','));
  if (ordine !== 'az') u.set('ordine', ordine);
  history.replaceState(null, '', location.pathname + (u.size ? '?' + u : ''));
}

let attesa = 0;

// ---- parole non ancora tradotte --------------------------------------------------------------
// L'archivio qui sopra conosce solo le parole che hanno almeno una forma. Con un testo cercato, le altre dell'elenco
// (GET /v1/search, come la home) si chiedono al server, e le risposte vecchie non contano.

type NonTradotta = { italian: string; category: string };
type Ricerca = { q: string; stato: 'cerco' | 'ok' | 'errore'; righe: NonTradotta[] };
let ricerca: Ricerca = { q: '', stato: 'errore', righe: [] };
const giaCercate = new Map<string, NonTradotta[]>();
let turno = 0;
let aspettaRicerca = 0;
const PAUSA = 200;
const MAX_RIGHE = 10;

function aggiornaRicerca() {
  const q = filtri.q.trim();
  if (q === ricerca.q) return;
  clearTimeout(aspettaRicerca);
  const mio = ++turno;
  // Meno di due lettere: il server non risponde, e la pagina resta com'è.
  if (q.length < 2) { ricerca = { q, stato: 'errore', righe: [] }; return; }
  const gia = giaCercate.get(q);
  if (gia) { ricerca = { q, stato: 'ok', righe: gia }; return; }
  ricerca = { q, stato: 'cerco', righe: [] };
  aspettaRicerca = window.setTimeout(async () => {
    const r = await api<{ results?: { italian: string; category: string; forms: unknown[] }[] }>('/v1/search?q=' + encodeURIComponent(q));
    if (mio !== turno) return;                 // nel frattempo è partita una ricerca più nuova
    if (!r.ok || !Array.isArray(r.data?.results)) ricerca = { q, stato: 'errore', righe: [] };   // mai «non c'è» per un errore
    else {
      const righe = r.data.results.filter((e) => !e.forms.length).map((e) => ({ italian: e.italian, category: e.category }));
      giaCercate.set(q, righe);
      ricerca = { q, stato: 'ok', righe };
    }
    tenendoIlFuoco(disegna);
  }, PAUSA);
}

const esatta = (italian: string) => piega(italian) === piega(filtri.q);
const perEsattezza = (x: { italian: string }, y: { italian: string }) => Number(esatta(y.italian)) - Number(esatta(x.italian));

/** Le parole ancora senza forme che rispondono ai filtri di categoria e di lettera (gli altri filtri parlano di forme: una parola senza forme non ne ha). */
function nonTradotte(): NonTradotta[] {
  const visibili = new Set(dati.parole.map(chiaveNT));
  return ricerca.righe.filter((r) => !visibili.has(chiaveNT(r)) && comeFiltri(r)).sort(perEsattezza).slice(0, MAX_RIGHE);
}
const chiaveNT = (p: { italian: string; category: string; local?: boolean }) => `${p.local ? 'locale\n' : ''}${p.italian}\n${p.category}`;
const comeFiltri = (p: { italian: string; category: string }) =>
  (!filtri.categorie.length || filtri.categorie.includes(gruppo(p.category))) && (!filtri.lettera || piega(p.italian).startsWith(filtri.lettera.toLowerCase()));

type Nascosta = { italian: string; category: string; perche: string };

/** Le parole che ci sono ma che i filtri nascondono: tradotte in altre lingue, o senza forme ma di un'altra categoria. Con il motivo, come sta. */
function nascoste(): Nascosta[] {
  const q = piega(filtri.q);
  if (!q) return [];
  const lingua = filtri.lingue.map((l) => nomeLingua(l).toLowerCase()).join(' o ');
  const luoghi = [...filtri.province.map((p) => `in provincia di ${p}`), ...filtri.paesi.map((p) => `a ${p}`)].join(' o ');
  const categorie = filtri.categorie.join(' o ');
  const motivo = (rivela: { lingue: boolean; luoghi: boolean; categorie: boolean }) => {
    const parti = [rivela.lingue && lingua && `non in ${lingua}`, rivela.luoghi && luoghi && `non ${luoghi}`, rivela.categorie && categorie && `non come ${categorie}`].filter(Boolean);
    return `c'è, ma ${parti.length ? parti.join(' e ') : 'non con questi filtri'}`;
  };
  const fuori: Nascosta[] = [];
  for (const p of dati.parole) {
    if (forme(p, filtri).length) continue;
    if (!piega(p.italian).includes(q) && !p.forms.some((v) => piega(v.text).includes(q)) && !(p.local && piega(p.means ?? '').includes(q))) continue;
    if (filtri.lettera && !piega(p.italian).startsWith(filtri.lettera.toLowerCase())) continue;
    const senzaDi = (x: Partial<Filtri>) => forme(p, { ...filtri, ...x }).length > 0;
    fuori.push({ italian: p.italian, category: p.category, perche: motivo({
      lingue: senzaDi({ lingue: [] }), luoghi: senzaDi({ province: [], paesi: [] }), categorie: senzaDi({ categorie: [] }) }) });
  }
  // Una parola senza forme che la categoria scelta nasconde.
  const viste = new Set(dati.parole.map(chiaveNT));
  if (ricerca.stato === 'ok')
    for (const r of ricerca.righe)
      if (!viste.has(chiaveNT(r)) && !comeFiltri(r) && (!filtri.lettera || piega(r.italian).startsWith(filtri.lettera.toLowerCase())))
        fuori.push({ ...r, perche: motivo({ lingue: false, luoghi: false, categorie: true }) });
  return fuori.sort(perEsattezza).slice(0, MAX_RIGHE);
}

const invitoDaTe = (italian: string) => a('agg', '/parola/?p=' + encodeURIComponent(italian) + '&aggiungi=1', 'Come si dice da te?');

/** Un gruppo di righe sotto i risultati: stesse righe dell'elenco, con titolo. */
function gruppoDiRighe(titolo: string, righe: Node[]) {
  return mk('div', 'arc-gruppo-box', mk('h3', 'arc-gruppo', titolo), mk('ul', 'arc', ...righe));
}
const rigaSenza = (r: { italian: string; category: string }, dice: Node) =>
  mk('li', '', a('lem', '/parola/?p=' + encodeURIComponent(r.italian), r.italian), mk('span', 'cat', r.category), mk('span', 'forme', dice, invitoDaTe(r.italian)), mk('span', 'num', ''));

function gruppiSenzaForme(): Node[] {
  const out: Node[] = [];
  const nasc = nascoste();
  if (nasc.length) out.push(gruppoDiRighe('Ci sono, ma non con questi filtri', nasc.map((r) => rigaSenza(r, mk('span', 'nota-r', r.perche)))));
  const non = nonTradotte();
  if (non.length) out.push(gruppoDiRighe('Non ancora tradotte', non.map((r) => rigaSenza(r, mk('span', 'nota-r', 'nessuna forma')))));
  return out;
}

const ricerche = contaRicerche('archivio');
// I filtri che si contano (la provincia no).
const CONTATI = [['lingue', 'lingua'], ['paesi', 'comune'], ['categorie', 'categoria']] as const;

/** Passa di qui solo ciò che sceglie la persona (dall'indirizzo si scrive `filtri` direttamente): si contano i valori aggiunti. */
function cambia(x: Partial<Filtri>) {
  for (const [elenco, tipo] of CONTATI) for (const v of x[elenco] ?? []) if (!filtri[elenco].includes(v)) contaFiltro('archivio', tipo, v);
  clearTimeout(attesa);
  Object.assign(filtri, x);
  mostrate = PAGINA;
  scriviIndirizzo();
  tenendoIlFuoco(disegna);
}

const inverti = (lista: string[], v: string) => (lista.includes(v) ? lista.filter((x) => x !== v) : [...lista, v]);
let campo: ReturnType<typeof campoCerca>;
const azzera = () => { ricerche.scrive(); campo.imposta(''); cercaPaese = ''; cambia(nessuno()); };

// ---- filtri a sinistra -----------------------------------------------------------------------

function casella(testo: string, n: number, on: boolean, fai: () => void, lingua?: string) {
  const input = segna(mk('input'), 'casella:' + testo);
  input.type = 'checkbox';
  input.checked = on;
  input.addEventListener('change', fai);
  const l = mk('label', on ? 'cb on' : 'cb', input);
  if (lingua) l.append(pal(lingua));
  l.append(mk('span', 'cbt', testo, ...(lingua ? [sigla(lingua)] : [])), mk('span', 'n', numero(n)));
  return l;
}

const blocco = (titolo: string, ...corpo: Node[]) => mk('div', 'fb', mk('h3', '', titolo), ...corpo);

let campoPaese: ReturnType<typeof campoCerca> | null = null;

function disegnaColonna() {
  const box = $('colonna');
  const blocchi: Node[] = [];
  if (lingue.length > 1) {
    const n = conteggi({ lingue: [] }, (_, f) => f.language);
    blocchi.push(blocco('Lingua', ...lingue.map((l) => casella(nomeLingua(l), n.get(l) ?? 0, filtri.lingue.includes(l), () => cambia({ lingue: inverti(filtri.lingue, l) }), l))));
  }
  if (paesi.length) {
    const corpo = mk('div');
    const riempi = () => {
      corpo.textContent = '';
      const senzaLuogo = { paesi: [], province: [] };
      const q = piega(cercaPaese);
      const nPaesi = conteggi(senzaLuogo, (_, f) => paeseDi(f));
      const nProvince = conteggi(senzaLuogo, (_, f) => provinciaDi(f));
      const trovati = q ? paesi.filter((p) => piega(p).includes(q)).slice(0, 8) : [];
      for (const p of [...new Set([...filtri.paesi, ...trovati])])
        corpo.append(casella(p, nPaesi.get(p) ?? 0, filtri.paesi.includes(p), () => cambia({ paesi: inverti(filtri.paesi, p) })));
      if (q) { if (!trovati.length) corpo.append(mk('p', 'nota', 'Nessun paese con parole ha questo nome.')); return; }
      const tutte = tutteLeProvince || filtri.province.length > 0 || province.length <= 4;
      for (const p of tutte ? province : province.slice(0, 4))
        corpo.append(casella(p, nProvince.get(p) ?? 0, filtri.province.includes(p), () => cambia({ province: inverti(filtri.province, p) })));
      if (!tutte) corpo.append(segna(bottone('mostra', `Tutte le ${province.length} province`, () => { tutteLeProvince = true; tenendoIlFuoco(riempi); }), 'tutte-province'));
    };
    // Il campo resta lo stesso fra un ridisegno e l'altro: il testo e il cursore non si perdono.
    campoPaese ??= campoCerca({ etichetta: 'Cerca un paese', segnaposto: `Un paese (${numero(paesi.length)})`, piccolo: true, scritto: (t) => { cercaPaese = t; disegnaColonna(); } });
    segna(campoPaese.input, 'cerca-paese');
    campoPaese.imposta(cercaPaese);
    riempi();
    blocchi.push(blocco('Paese o provincia', campoPaese.box, corpo));
  }
  const n = conteggi({ categorie: [] }, (p) => gruppo(p.category));
  const presenti = CATEGORIE.filter((c) => dati.parole.some((p) => gruppo(p.category) === c));
  blocchi.push(blocco('Categoria', ...presenti.map((c) => casella(c, n.get(c) ?? 0, filtri.categorie.includes(c), () => cambia({ categorie: inverti(filtri.categorie, c) })))));
  if (lingue.length <= 1 && !paesi.length)
    blocchi.push(mk('p', 'nota', 'Lingua e paese compaiono fra i filtri appena servono: quando c\'è più di una lingua, una forma con il paese.'));
  // Il campo del paese si sposta insieme al suo blocco: il fuoco si rimette a mano.
  const scrivevo = campoPaese && document.activeElement === campoPaese.input;
  box.replaceChildren(...blocchi);
  if (scrivevo) campoPaese!.input.focus({ preventScroll: true });
}

// ---- foglio dei filtri (telefono) ------------------------------------------------------------

function disegnaFoglio() {
  const foglio = $<HTMLDialogElement>('foglio');
  const poi = (x: Partial<Filtri>) => { cambia(x); tenendoIlFuoco(disegnaFoglio); };
  const blocchi: Node[] = [];
  if (lingue.length > 1)
    blocchi.push(bloccoFoglio('Lingua', mk('div', 'chips', ...lingue.map((l) => pastiglia(nomeLingua(l), filtri.lingue.includes(l), () => poi({ lingue: inverti(filtri.lingue, l) }), l)))));
  if (paesi.length) {
    const scelti = filtri.paesi.length + filtri.province.length;
    const valore = scelti > 1 ? 'piu' : filtri.province.length ? 'v:' + filtri.province[0] : filtri.paesi.length ? 'p:' + filtri.paesi[0] : '';
    const voci: [string, string][] = [['', 'Tutta la Sardegna'], ...(scelti > 1 ? [['piu', `${scelti} luoghi scelti`] as [string, string]] : []),
      ...province.map((p) => ['v:' + p, `Provincia di ${p}`] as [string, string]), ...paesi.map((p) => ['p:' + p, p] as [string, string])];
    blocchi.push(bloccoFoglio('Paese o provincia', tendina('Paese o provincia', voci, valore, (v) => {
      if (v !== 'piu') poi({ province: v.startsWith('v:') ? [v.slice(2)] : [], paesi: v.startsWith('p:') ? [v.slice(2)] : [] });
    }, scelti > 0)));
  }
  const presenti = CATEGORIE.filter((c) => dati.parole.some((p) => gruppo(p.category) === c));
  blocchi.push(bloccoFoglio('Categoria', mk('div', 'chips', ...presenti.map((c) => pastiglia(c, filtri.categorie.includes(c), () => poi({ categorie: inverti(filtri.categorie, c) }))))));
  foglio.replaceChildren(
    intestazioneFoglio(() => poi({ lingue: [], province: [], paesi: [], categorie: [] })),
    ...blocchi,
    segna(bottone('primario', `Mostra ${quanti(conta(filtri), 'parola', 'parole')}`, () => foglio.close()), 'foglio-mostra'));
}

// ---- risultati ---------------------------------------------------------------------------------

function attivi(): (Etichetta & { senza: Partial<Filtri> })[] {
  const chip = (testo: string, senza: Partial<Filtri>, lingua?: string) =>
    ({ testo, lingua, senza, togli: () => { if ('q' in senza) { ricerche.scrive(); campo.imposta(''); } cambia(senza); } });
  return [
    ...(filtri.q.trim() ? [chip(`«${filtri.q.trim()}»`, { q: '' })] : []),
    ...(filtri.lettera ? [chip(`Lettera ${filtri.lettera}`, { lettera: '' })] : []),
    ...filtri.lingue.map((l) => chip(nomeLingua(l), { lingue: filtri.lingue.filter((x) => x !== l) }, l)),
    ...filtri.province.map((p) => chip(`Provincia: ${p}`, { province: filtri.province.filter((x) => x !== p) })),
    ...filtri.paesi.map((p) => chip(`Paese: ${p}`, { paesi: filtri.paesi.filter((x) => x !== p) })),
    ...filtri.categorie.map((c) => chip(c, { categorie: filtri.categorie.filter((x) => x !== c) })),
  ];
}

function riga(p: Parola, f: Forma[], dove: boolean, quasiVuoto: boolean) {
  const u = uniche(f);
  const celle = mk('span', 'forme');
  for (const v of u.slice(0, 3)) {
    if (!dove) celle.append(formaSigla(v.language, v.text));
    else celle.append(mk('span', 'fd', formaSigla(v.language, v.text),
      mk('span', 'dove', v.paesi.slice(0, 4).join(', ') + (v.paesi.length > 4 ? ` e altri ${v.paesi.length - 4}` : ''))));
  }
  if (u.length > 3) celle.append(mk('span', 'piu', `+${u.length - 3}`));
  const nPaesi = new Set(u.flatMap((v) => v.paesi)).size;
  const quantiTesto = quasiVuoto ? '' : dove ? (nPaesi ? quanti(nPaesi, 'paese', 'paesi') : '')
    : `${quanti(u.length, 'forma', 'forme')} · ${quanti(new Set(u.map((v) => v.language)).size, 'lingua', 'lingue')}`;
  const li = mk('li', '', a('lem', paginaParola(p.italian, p.local), p.italian), mk('span', 'cat', p.local ? `${p.category} · senza italiano` : p.category), celle, mk('span', 'num', quantiTesto));
  // La mappa solo se c'è qualcosa da vederci.
  if (p.forms.some((v) => paeseDi(v))) {
    const m = a('map', '/atlante/?parola=' + encodeURIComponent(p.italian), icona('mappa'));
    m.setAttribute('aria-label', `«${p.italian}» sulla mappa`);
    m.title = 'Sulla mappa';
    li.append(m);
  }
  return li;
}

function senza(): Node {
  const lista = attivi();
  const lingua = filtri.lingue.map((l) => nomeLingua(l).toLowerCase()).join(' o ');
  const luoghi = [...filtri.province.map((p) => `in provincia di ${p}`), ...filtri.paesi.map((p) => `a ${p}`)].join(' o ');
  const pezzi = ['Nessuna forma', lingua && `in ${lingua}`, luoghi, filtri.categorie.length && `fra le parole di categoria ${filtri.categorie.join(' o ')}`,
    filtri.lettera && `con la ${filtri.lettera}`].filter(Boolean).join(' ');
  const q = filtri.q.trim();
  const vecchio = q ? `${pezzi} somiglia a «${q}».` : `${pezzi} è ancora nell'archivio.`;
  const sugg: Suggerimento[] = [];
  for (const e of lista) {
    const n = conta({ ...filtri, ...e.senza });
    if (n) sugg.push({ testo: e.testo.replace(/^«(.*)»$/, '$1'), quanto: quanti(n, 'parola', 'parole'), fai: e.togli });
  }
  const non = nonTradotte(), nasc = nascoste();
  let titolo = 'Nessuna parola trovata', perche = vecchio;
  if (q && nasc.length) {
    titolo = 'Nessuna parola con questi filtri';
    perche = non.length ? 'Qui sotto: ciò che c\'è ma non con questi filtri, e le parole non ancora tradotte.' : 'La parola c\'è, ma non con quello che hai scelto.';
  } else if (q && non.length) {
    titolo = non.length === 1 ? 'C\'è, ma nessuno l\'ha ancora tradotta' : 'Ci sono, ma nessuno le ha ancora tradotte';
    perche = non.length === 1
      ? 'È nell\'elenco delle parole italiane, ma ancora nessuno ha scritto come si dice in Sardegna.'
      : 'Sono nell\'elenco delle parole italiane, ma ancora nessuno ha scritto come si dicono in Sardegna.';
  } else if (q && ricerca.stato === 'cerco') perche = 'Cerco anche fra le parole non ancora tradotte…';
  else if (q && ricerca.stato === 'ok') perche = `«${q}» non è ancora nell'elenco delle parole.`;
  const sez = senzaRisultati(titolo, perche, sugg, azzera);
  if (q && ricerca.stato === 'cerco') sez.querySelector('p')!.setAttribute('role', 'status');
  // Non c'è niente, nemmeno da tradurre: si può aggiungere, con la parola già scritta.
  if (q.length >= 2 && ricerca.stato === 'ok' && !non.length && !nasc.length) sez.append(mk('p', 'invito-p', 'Manca una parola? ', a('agg', aggiungiParola(q), `+ Aggiungi «${q}»`)));
  return sez;
}

function disegna() {
  aggiornaRicerca();
  const lista = risultati();
  const chips = attivi();
  etichette($('attivi'), chips, azzera);
  const vuota = !lista.length;
  $('lettere').hidden = vuota && chips.length > 0;
  for (const b of $('lettere').children) b.setAttribute('aria-pressed', String((b as HTMLElement).dataset.lettera === filtri.lettera));
  disegnaColonna();
  bottoneFiltri($('b-filtri'), filtri.lingue.length + filtri.province.length + filtri.paesi.length + filtri.categorie.length,
    () => { disegnaFoglio(); apriFoglio($<HTMLDialogElement>('foglio')); });

  const ordina = () => tendina('Ordina', [['az', 'A–Z'], ['za', 'Z–A'], ...(lingue.length > 1 || paesi.length ? [['forme', 'Più forme'] as [string, string]] : [])], ordine,
    (v) => { ordine = v; cambia({}); });
  $('ordina-tel').replaceChildren(ordina());
  const conto = mk('span', 'nris', mk('b', '', numero(lista.length)), lista.length === 1 ? ' parola' : ' parole');
  conto.setAttribute('role', 'status');
  $('ris-t').replaceChildren(conto, ...(vuota ? [] : [ordina()]));

  const box = $('risultati');
  if (vuota) return box.replaceChildren(senza(), ...gruppiSenzaForme());
  // Con una lingua o un luogo scelto la riga mostra solo quelle forme, con i paesi.
  const dove = filtri.lingue.length > 0 || filtri.province.length > 0 || filtri.paesi.length > 0;
  const quasiVuoto = lingue.length === 1 && !paesi.length;
  const th = mk('div', 'th-a', ...['Italiano', '', quasiVuoto ? nomeLingua(lingue[0]) : 'Come si dice', quasiVuoto ? '' : dove ? 'Paesi' : 'Forme', ''].map((t) => mk('span', '', t)));
  th.setAttribute('aria-hidden', 'true');
  const ul = mk('ul', 'arc', ...lista.slice(0, mostrate).map((r) => riga(r.p, r.f, dove, quasiVuoto)));
  const pezzi: Node[] = [th, ul];
  const resto = lista.length - mostrate;
  if (resto > 0) pezzi.push(segna(bottone('altri', `Mostra altre ${Math.min(PAGINA, resto)} · ${numero(mostrate)} di ${numero(lista.length)}`, () => { mostrate += PAGINA; tenendoIlFuoco(disegna); }), 'altre'));
  pezzi.push(...gruppiSenzaForme());
  box.replaceChildren(...pezzi);
}

// ---- avvio ---------------------------------------------------------------------------------------

const SETTE = ['', 'una lingua', 'due lingue', 'tre lingue', 'quattro lingue', 'cinque lingue', 'sei lingue', 'sette lingue'];

function sottotitolo() {
  const tutte = dati.parole.flatMap((p) => p.forms);
  const sotto = $('sotto');
  if (lingue.length === 1 && !paesi.length) {
    // Il volume si nomina solo se tutto viene da lì (le forme di proprietà riservata).
    const volume = lingue[0] === 'sdc' && tutte.every((f) => f.credit?.license === 'riservata');
    if (volume) sotto.replaceChildren(`Per ora ci sono le ${numero(tutte.length)} forme sassaresi dello `, mk('i', '', 'Standard ortografico'), ' (Istituto «Camillo Bellieni», 2022): nessuna ha ancora un paese.');
    else sotto.textContent = `Per ora ci ${tutte.length === 1 ? 'è' : 'sono'} ${quanti(tutte.length, 'forma', 'forme')} in ${nomeLingua(lingue[0]).toLowerCase()}, senza paese.`;
    return;
  }
  const nForme = dati.parole.reduce((n, p) => n + uniche(p.forms).length, 0);
  sotto.replaceChildren(`${quanti(dati.parole.length, 'parola italiana', 'parole italiane')}, ${quanti(nForme, 'forma', 'forme')} ${lingue.length === 7 ? 'nelle' : 'in'} ${SETTE[lingue.length]}.`);
  if (paesi.length) sotto.append(' Per vedere ', mk('i', '', 'dove'), ' si dice una parola, aprila sulla ', a('', '/atlante/', 'mappa dell\'Atlante'), '.');
}

export async function avviaArchivio() {
  const d = await caricaDati();
  if (!d) { $('stato').textContent = GUASTO; return; }
  dati = d;
  $('stato').hidden = true;
  if (!d.parole.length) {
    $('niente').hidden = false;
    return;
  }
  const tutte = d.parole.flatMap((p) => p.forms);
  lingue = [...new Set(tutte.map((f) => f.language))].sort(perLingua);
  paesi = [...new Set(tutte.map(paeseDi).filter((x): x is string => !!x))].sort(alfabetico);
  province = [...new Set(tutte.map(provinciaDi).filter((x): x is string => !!x))].sort(alfabetico);
  leggiIndirizzo();
  sottotitolo();
  notaFonti($('nota-fonti'), tutte);

  const telefono = matchMedia('(max-width: 760px)');
  campo = campoCerca({
    etichetta: 'Cerca una parola, in italiano o in sardo', segnaposto: telefono.matches ? 'In italiano o in sardo' : 'Cerca una parola, in italiano o in sardo',
    // Il testo vale subito, il ridisegno aspetta una breve pausa fra i tasti.
    valore: filtri.q, scritto: (t) => { filtri.q = t; ricerche.fermo(t); clearTimeout(attesa); attesa = window.setTimeout(() => cambia({}), 120); },
  });
  campo.input.addEventListener('keydown', (e) => { if (e.key === 'Enter') ricerche.adesso(campo.input.value); });
  $('risultati').addEventListener('click', (e) => { if ((e.target as HTMLElement).closest('a.lem, a.agg')) ricerche.adesso(filtri.q); });
  $('cerca').replaceChildren(campo.box);
  $('lettere').replaceChildren(...LETTERE.map((c) => {
    const b = segna(bottone('', c, () => cambia({ lettera: filtri.lettera === c ? '' : c })), 'lettera:' + c);
    b.dataset.lettera = c;
    return b;
  }));
  telefono.addEventListener('change', () => { if (!telefono.matches) $<HTMLDialogElement>('foglio').close(); });
  $('pieno').hidden = false;
  disegna();
}
