// SPDX-License-Identifier: AGPL-3.0-or-later
// Atlante = dove si dice: mappa, paesi, una parola fra i paesi. Mockup: docs/Da fare/2026-12-07-atlante-dati-veri/.
// La voce non c'è ancora: niente bottoni per ascoltare, niente «solo con la voce», niente conteggi delle voci.
import {
  notaFonti,
  $, GUASTO, LINGUE, a, alfabetico, apriFoglio, bloccoFoglio, bottone, bottoneFiltri, campoCerca, caricaDati, chiave, colore, etichette, forma, icona,
  intestazioneFoglio, linguaTag, mk, nomeLingua, numero, pal, pastiglia, perLingua, piega, quanti, segna, senzaRisultati, svg, tendina, tenendoIlFuoco,
  type Comune, type Dati, type Forma, type Parola,
} from './consulta';
import { projectSardegna } from './sardegna-projection';
import { SARDEGNA_PATH } from './sardegna-path';

/** Una forma con la sua parola e, se il paese è un comune dell'elenco, il comune. */
type Voce = { p: Parola; f: Forma; c: Comune | null };
type Paese = { c: Comune; n: number; lingua: string };

const PAESI_ALL_INIZIO = 14, PAGINA = 30;
const telefono = matchMedia('(max-width: 760px)');
const medio = matchMedia('(max-width: 1080px)');

let dati: Dati;
let voci: Voce[] = [];
const stato = { parola: '', paese: '', lingua: '', provincia: '' };
// Cose della sola vista: non stanno nell'indirizzo.
const vista = {
  tel: 'mappa' as 'mappa' | 'elenco',
  ordinePaesi: 'parole', cercaPaese: '', tuttiPaesi: false,
  ordineParole: 'az', cercaParole: '', mostrate: PAGINA,
  confronta: '', con: '', altro: false,
  gruppo: 0,
  /** Il solo punto della mappa nel giro del Tab. */
  punto: '',
};

// ---- calcoli ---------------------------------------------------------------------------------

const filtra = (lingua: string, provincia: string, parola = '') =>
  voci.filter((v) => (!lingua || v.f.language === lingua) && (!provincia || v.c?.province === provincia) && (!parola || v.p.italian === parola));

/** La lingua con più forme; a parità quella del paese nell'elenco, poi l'ordine delle lingue. */
function linguaPrevalente(lista: Voce[], c: Comune) {
  const n = new Map<string, number>();
  for (const v of lista) n.set(v.f.language, (n.get(v.f.language) ?? 0) + 1);
  return [...n].sort((x, y) => y[1] - x[1] || Number(y[0] === c.language) - Number(x[0] === c.language) || perLingua(x[0], y[0]))[0]?.[0] ?? '';
}

function paesiDi(lista: Voce[]): Paese[] {
  const per = new Map<string, Voce[]>();
  for (const v of lista) if (v.c) (per.get(v.c.name) ?? per.set(v.c.name, []).get(v.c.name)!).push(v);
  return [...per.values()].map((vs) => ({ c: vs[0].c!, n: new Set(vs.map((v) => chiave(v.p))).size, lingua: linguaPrevalente(vs, vs[0].c!) }))
    .sort((x, y) => y.n - x.n || alfabetico(x.c.name, y.c.name));
}

// ---- indirizzo -------------------------------------------------------------------------------

function leggiIndirizzo() {
  const q = new URLSearchParams(location.search);
  const paese = q.get('paese') ?? '', provincia = q.get('provincia') ?? '', lingua = q.get('lingua') ?? '';
  stato.paese = dati.comuni.has(paese) ? paese : '';
  stato.parola = stato.paese ? '' : italiano(q.get('parola') ?? '');
  stato.lingua = LINGUE.some((l) => l.code === lingua) ? lingua : '';
  stato.provincia = [...dati.comuni.values()].some((c) => c.province === provincia) ? provincia : '';
  vista.tel = stato.paese ? 'elenco' : 'mappa';
  azzeraVista();
}

function azzeraVista() {
  Object.assign(vista, { cercaParole: '', mostrate: PAGINA, confronta: '', con: '', altro: false, gruppo: 0 });
}

function scriviIndirizzo(nuova: boolean) {
  const q = new URLSearchParams(Object.entries(stato).filter(([, v]) => v));
  history[nuova ? 'pushState' : 'replaceState'](null, '', location.pathname + (q.size ? '?' + q : ''));
}

/** Cambia lo stato: un paese o una parola sono un passo nella cronologia, un filtro no. */
function vai(cambia: Partial<typeof stato>) {
  const passo = ('paese' in cambia && cambia.paese !== stato.paese) || ('parola' in cambia && cambia.parola !== stato.parola);
  Object.assign(stato, cambia);
  if (passo) azzeraVista();
  vista.gruppo = 0;
  scriviIndirizzo(passo);
  disegna();
}

const apriPaese = (nome: string) => {
  vista.tel = 'elenco';
  vista.punto = nome;
  vai({ paese: nome, parola: '' });
  // Il punto o la riga che si è premuta non c'è più: il fuoco va al nome del paese, non al body.
  $('dx').querySelector<HTMLElement>('.paese h2')?.focus({ preventScroll: true });
  inCima();
};
const scegliParola = (it: string) => { vista.tel = 'mappa'; vai({ parola: it, paese: '' }); };
const azzera = () => { vista.tel = 'mappa'; vai({ parola: '', lingua: '', provincia: '', paese: '' }); };
const inCima = () => { const dx = $('dx'); if (dx.getBoundingClientRect().top < 0) dx.scrollIntoView({ block: 'start' }); };

// ---- ricerca della parola ----------------------------------------------------------------------

/** La parola italiana che corrisponde a ciò che è scritto: uguale in italiano, poi in sardo, poi l'inizio. */
function trovate(testo: string): { italiano: string; forma: string }[] {
  const q = piega(testo);
  if (!q) return [];
  const per = new Map<string, { italiano: string; forma: string; peso: number }>();
  const metti = (it: string, f: string, peso: number) => { if (!per.has(it) || per.get(it)!.peso > peso) per.set(it, { italiano: it, forma: f, peso }); };
  for (const p of dati.parole) {
    const it = piega(p.italian);
    if (it === q) metti(p.italian, '', 0);
    else if (it.startsWith(q)) metti(p.italian, '', 2);
    for (const f of p.forms) {
      const s = piega(f.text);
      if (s === q) metti(p.italian, f.text, 1);
      else if (s.startsWith(q)) metti(p.italian, f.text, 3);
    }
  }
  return [...per.values()].sort((x, y) => x.peso - y.peso || alfabetico(x.italiano, y.italiano)).slice(0, 8);
}

function italiano(testo: string) {
  if (!testo) return '';
  const esatta = dati.parole.find((p) => piega(p.italian) === piega(testo));
  return esatta?.italian ?? testo.trim().slice(0, 60);
}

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

type Punti = { paesi: Paese[]; solo?: Set<string>; evidenza?: Set<string>; scelti?: string[]; vuoto?: Comune };

function mappa(larghezza: number, o: Punti) {
  const s = larghezza / 360, carattere = 14.5 / s;
  const radice = svg('svg', { class: 'mappa', width: larghezza, height: Math.round((larghezza * 676) / 372), viewBox: '-6 -6 372 676', role: 'group', 'aria-label': 'Mappa della Sardegna con i paesi che hanno parole' },
    svg('path', { d: SARDEGNA_PATH, class: 'isola', 'stroke-width': (1.4 / s).toFixed(2) }));
  const scelti = o.scelti ?? [];
  // Prima i punti grandi: i piccoli restano sopra e si toccano.
  for (const p of o.paesi) {
    if (o.solo && !o.solo.has(p.c.name)) continue;
    const { x, y } = projectSardegna(p.c.lon, p.c.lat);
    const r = Math.min(9, 2.6 + Math.sqrt(p.n) * 0.42) / Math.sqrt(s);
    const c = colore(p.lingua);
    if (scelti.includes(p.c.name)) radice.append(svg('circle', { cx: x.toFixed(1), cy: y.toFixed(1), r: (r + 9 / s).toFixed(1), fill: c, opacity: '.22', class: 'alone' }));
    const nome = `${p.c.name}, ${quanti(p.n, 'parola', 'parole')}`;
    const punto = svg('circle', {
      class: 'pt', cx: x.toFixed(1), cy: y.toFixed(1), r: r.toFixed(1), fill: c, 'fill-opacity': o.evidenza && !o.evidenza.has(p.c.name) ? '.3' : '1',
      stroke: '#F7F4EE', 'stroke-width': (1.4 / s).toFixed(2), tabindex: -1, role: 'button', 'aria-label': nome, 'data-paese': p.c.name,
    }, svg('title', {}, nome));
    punto.addEventListener('click', () => apriPaese(p.c.name));
    punto.addEventListener('keydown', (e) => { const k = (e as KeyboardEvent).key; if (k === 'Enter' || k === ' ') { e.preventDefault(); apriPaese(p.c.name); } });
    radice.append(punto);
  }
  frecce(radice);
  if (o.vuoto) {
    const { x, y } = projectSardegna(o.vuoto.lon, o.vuoto.lat);
    radice.append(svg('circle', { class: 'senza', cx: x.toFixed(1), cy: y.toFixed(1), r: (7 / s).toFixed(1), fill: '#F7F4EE', stroke: '#1C1A17', 'stroke-width': (1.6 / s).toFixed(1), 'stroke-dasharray': `${(3 / s).toFixed(1)} ${(2.2 / s).toFixed(1)}` }));
  }
  for (const nome of [...scelti, ...(o.vuoto ? [o.vuoto.name] : [])]) {
    const c = dati.comuni.get(nome)!;
    if (!o.vuoto && !o.paesi.some((p) => p.c.name === nome)) continue;
    const { x, y } = projectSardegna(c.lon, c.lat);
    const sinistra = x > 230;
    radice.append(svg('text', { x: (x + (sinistra ? -12 : 12) / s).toFixed(1), y: (y + carattere * 0.35).toFixed(1), 'text-anchor': sinistra ? 'end' : 'start', 'font-size': carattere.toFixed(1), class: 'lab' }, nome));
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

const larghezzaMappa = () => (telefono.matches ? 250 : medio.matches ? 300 : 430);

function disegnaMappa(o: Punti) {
  $('mappa').replaceChildren(mappa(larghezzaMappa(), o));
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
      b.append(pal(p.lingua), mk('span', 'pn', mk('b', '', p.c.name), mk('small', '', p.c.province)), mk('span', 'nn', numero(p.n)));
      b.setAttribute('aria-label', `${p.c.name}, ${quanti(p.n, 'parola', 'parole')}`);
      ul.append(mk('li', '', b));
    }
    corpo.append(ul);
    if (!tutti && trovati.length > PAESI_ALL_INIZIO)
      corpo.append(segna(bottone('altri', `Mostra altri ${quanti(trovati.length - PAESI_ALL_INIZIO, 'paese', 'paesi')}`, () => { vista.tuttiPaesi = true; riempi(); }), 'altri-paesi'));
    if (!q) return;
    // I comuni senza parole si trovano solo scrivendone il nome (con un filtro attivo non si può dire che non ne abbiano).
    const conParole = new Set(paesiDi(voci).map((p) => p.c.name));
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
  const cerca = campoCerca({ etichetta: 'Trova un paese', segnaposto: `Trova un paese fra i ${numero(paesi.length)}`, valore: vista.cercaPaese, piccolo: true, scritto: (t) => { vista.cercaPaese = t; riempi(); } });
  riempi();
  const ordina = tendina('Ordina', [['parole', 'Più parole'], ['az', 'A–Z']], vista.ordinePaesi, (v) => { vista.ordinePaesi = v; riempi(); });
  return mk('section', 'paesi', mk('div', 'paesi-t', titolo, ordina), cerca.box,
    mk('div', 'th', mk('span', '', 'Paese'), mk('span', '', 'Parole')), corpo,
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
      ...f.map((v) => mk('div', 'col-f', forma(v.f.language, v.f.text, true), linguaTag(v.f.language))));
  };
  const li = mk('li', 'confronto-li',
    mk('div', 'conf-t', `Confronta «${riga.p.italian}» con un altro paese · ${altri.length === 1 ? '1 lo ha' : `${numero(altri.length)} lo hanno`}`),
    chips, mk('div', 'due-col', colonna(qui), colonna(vista.con)));
  return li;
}

function pannelloPaese(nome: string) {
  const c = dati.comuni.get(nome)!;
  const tutte = voci.filter((v) => v.c?.name === nome);
  const filtrate = filtra(stato.lingua, stato.provincia).filter((v) => v.c?.name === nome);
  const sez = mk('section', 'paese');
  const torna = segna(bottone('torna', '', () => { vista.tel = 'elenco'; vai({ paese: '' }); }), 'torna');
  torna.append(icona('indietro'), 'Tutti i paesi');
  const titolo = mk('h2', '', nome);
  titolo.tabIndex = -1;
  sez.append(torna, titolo);
  const sotto = mk('p', 'sub', `Provincia di ${c.province}`);
  sez.append(sotto);

  if (!tutte.length) {
    sez.append(mk('p', 'primo', `Da ${nome} non c'è ancora nessuna parola. Scrivi come si dice da te: il paese comparirà sulla mappa.`),
      mk('div', 'ponte', a('agg', '/parole/', '+ Aggiungi la prima parola')));
    return sez;
  }
  sotto.append(' · ', linguaTag(linguaPrevalente(filtrate.length ? filtrate : tutte, c)));
  const righe = righeDi(filtrate);
  sez.append(mk('p', 'sub', quanti(righe.length, 'parola', 'parole')));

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
      const it = a('it', '/voce/?p=' + encodeURIComponent(r.p.italian), r.p.italian);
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
      ul.append(mk('li', aperta ? 'aperta' : '', it, mk('span', 'forme-p', ...r.forme.map((v) => forma(v.f.language, v.f.text))), az));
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
  sez.append(mk('div', 'pz', cerca.box, tendina('Ordina', [['az', 'A–Z'], ['sardo', 'In sardo A–Z']], vista.ordineParole, (v) => { vista.ordineParole = v; riempi(); })), corpo);
  const vaiArchivio = a('vai', '/archivio/?paese=' + encodeURIComponent(nome), `Le parole di ${nome} nell'Archivio, con tutti i filtri `, icona('freccia'));
  sez.append(mk('div', 'ponte', vaiArchivio,
    mk('p', 'invito-p', `Da te, a ${nome}, una parola si dice in un altro modo? `, a('agg', '/parole/', '+ Aggiungila'))));
  return sez;
}

// ---- una parola sulla mappa ----------------------------------------------------------------------

type Gruppo = { lingua: string; testo: string; paesi: string[] };

function gruppiDi(lista: Voce[]): Gruppo[] {
  const per = new Map<string, Gruppo>();
  for (const v of lista) {
    const k = v.f.language + '\n' + v.f.text;
    const g = per.get(k) ?? per.set(k, { lingua: v.f.language, testo: v.f.text, paesi: [] }).get(k)!;
    if (v.c && !g.paesi.includes(v.c.name)) g.paesi.push(v.c.name);
  }
  const grandezza = new Map(paesiDi(voci).map((p) => [p.c.name, p.n]));
  for (const g of per.values()) g.paesi.sort((x, y) => (grandezza.get(y) ?? 0) - (grandezza.get(x) ?? 0) || alfabetico(x, y));
  return [...per.values()].sort((x, y) => y.paesi.length - x.paesi.length || perLingua(x.lingua, y.lingua) || alfabetico(x.testo, y.testo));
}

function pannelloParola(lista: Voce[]) {
  const sez = mk('section', 'parola-p');
  if (!lista.length) {
    sez.append(mk('h2', '', stato.parola), mk('p', 'primo', 'Questa parola non ha ancora forme nell\'archivio.'),
      mk('p', 'invito-p', 'Manca una parola? ', a('agg', '/parole/', '+ Aggiungila in Traduci le parole')));
    return sez;
  }
  const gruppi = gruppiDi(lista);
  const categorie = [...new Set(lista.map((v) => v.p.category))].join(' · ');
  const lingue = new Set(gruppi.map((g) => g.lingua)).size, paesi = new Set(gruppi.flatMap((g) => g.paesi)).size;
  const ul = mk('ul', 'gruppi');
  gruppi.forEach((g, i) => {
    const tocca = segna(bottone('gruppo', '', () => { vista.gruppo = i; tenendoIlFuoco(disegna); }), `gruppo:${i}`);
    tocca.setAttribute('aria-pressed', String(i === vista.gruppo));
    const nomi = mk('span', 'g2', g.paesi.length ? g.paesi.slice(0, 6).join(', ') : 'Senza un paese.');
    if (g.paesi.length > 6) nomi.append(' ', mk('span', 'piu', `e altri ${g.paesi.length - 6}`));
    tocca.append(mk('span', 'g1', forma(g.lingua, g.testo), linguaTag(g.lingua), mk('span', 'gn', g.paesi.length ? quanti(g.paesi.length, 'paese', 'paesi') : '')), nomi);
    ul.append(mk('li', i === vista.gruppo ? 'on' : '', tocca));
  });
  sez.append(mk('div', 'pp-t', mk('h2', '', lista[0].p.italian), mk('span', 'cat', categorie)),
    mk('p', 'sub', `${quanti(lingue, 'lingua', 'lingue')} · ${quanti(paesi, 'paese', 'paesi')}`), ul,
    mk('div', 'ponte', a('vai', '/voce/?p=' + encodeURIComponent(lista[0].p.italian), `Apri la pagina di «${lista[0].p.italian}» `, icona('freccia'))));
  return sez;
}

// ---- filtri --------------------------------------------------------------------------------------

const province = () => [...new Set([...dati.comuni.values()].map((c) => c.province))].sort(alfabetico);

function disegnaTendine() {
  const box = $('tendine');
  box.replaceChildren(
    tendina('Lingua', [['', 'Tutte'], ...LINGUE.map((l) => [l.code, l.nome] as [string, string])], stato.lingua, (v) => tenendoIlFuoco(() => vai({ lingua: v })), !!stato.lingua),
    tendina('Provincia', [['', 'Tutte'], ...province().map((p) => [p, p] as [string, string])], stato.provincia, (v) => tenendoIlFuoco(() => vai({ provincia: v })), !!stato.provincia));
}

function disegnaFoglio() {
  const foglio = $<HTMLDialogElement>('foglio');
  const n = paesiDi(filtra(stato.lingua, stato.provincia, stato.parola)).length;
  const mostra = segna(bottone('primario', `Mostra ${quanti(n, 'paese', 'paesi')}`, () => foglio.close()), 'foglio-mostra');
  foglio.replaceChildren(
    intestazioneFoglio(() => cambia({ lingua: '', provincia: '' })),
    bloccoFoglio('Lingua', mk('div', 'chips', ...LINGUE.map((l) => pastiglia(l.nome, stato.lingua === l.code, () => cambia({ lingua: stato.lingua === l.code ? '' : l.code }), l.code)))),
    bloccoFoglio('Provincia', tendina('Provincia', [['', 'Tutte le province'], ...province().map((p) => [p, p] as [string, string])], stato.provincia, (v) => cambia({ provincia: v }), !!stato.provincia)),
    mostra);
  function cambia(x: Partial<typeof stato>) {
    tenendoIlFuoco(() => { vai(x); disegnaFoglio(); });
  }
}

function perche() {
  const dove = stato.provincia ? `In provincia di ${stato.provincia}` : 'In Sardegna';
  const lingua = stato.lingua ? ` in ${nomeLingua(stato.lingua).toLowerCase()}` : '';
  return stato.parola ? `${dove} non c'è ancora «${stato.parola}»${lingua} con un paese.` : `${dove} non c'è ancora nessuna parola${lingua}.`;
}

function suggerimenti() {
  const out: { testo: string; quanto: string; fai: () => void }[] = [];
  const prova = (testo: string, senza: Partial<typeof stato>, resta: string) => {
    const s = { ...stato, ...senza };
    const n = paesiDi(filtra(s.lingua, s.provincia, s.parola)).length;
    if (n) out.push({ testo, quanto: `${quanti(n, 'paese', 'paesi')}${resta}`, fai: () => vai(senza) });
  };
  const inLingua = stato.lingua ? ` in ${nomeLingua(stato.lingua).toLowerCase()}` : '';
  if (stato.lingua) prova(nomeLingua(stato.lingua), { lingua: '' }, stato.provincia ? ` in ${stato.provincia}` : '');
  if (stato.provincia) prova(stato.provincia, { provincia: '' }, inLingua);
  if (stato.parola) prova(stato.parola, { parola: '' }, '');
  return out;
}

// ---- la pagina -----------------------------------------------------------------------------------

let campoParola: ReturnType<typeof conSuggerimenti>;
let mappaCorrente = () => {};

function disegna() {
  const filtrate = filtra(stato.lingua, stato.provincia, stato.parola);
  const paesi = paesiDi(filtrate);
  const filtri = !!(stato.lingua || stato.provincia);
  const nessuno = !stato.paese && filtri && !paesi.length;
  const quale = stato.paese ? 'paese' : nessuno ? 'nessuno' : stato.parola ? 'parola' : 'lista';
  $('pieno').dataset.stato = quale;
  $('pieno').dataset.vista = vista.tel;

  campoParola.imposta(stato.parola);
  disegnaTendine();
  bottoneFiltri($('b-filtri'), Number(!!stato.lingua) + Number(!!stato.provincia), () => { disegnaFoglio(); apriFoglio($<HTMLDialogElement>('foglio')); });

  const chips = [];
  if (stato.parola) chips.push({ testo: `Parola: ${stato.parola}`, togli: () => vai({ parola: '' }) });
  if (stato.lingua) chips.push({ testo: nomeLingua(stato.lingua), lingua: stato.lingua, togli: () => vai({ lingua: '' }) });
  if (stato.provincia) chips.push({ testo: `Provincia: ${stato.provincia}`, togli: () => vai({ provincia: '' }) });
  etichette($('attivi'), chips, azzera);
  // Sul telefono la parola si legge e si toglie dal campo: l'etichetta sola non serve.
  $('attivi').classList.toggle('solo-parola', chips.length === 1 && !!stato.parola);

  const dx = $('dx');
  if (quale === 'paese') dx.replaceChildren(pannelloPaese(stato.paese));
  else if (quale === 'nessuno') dx.replaceChildren(senzaRisultati('Nessun paese con questi filtri', perche(), suggerimenti(), azzera));
  else if (quale === 'parola') dx.replaceChildren(pannelloParola(filtrate), elencoPaesi(paesi));
  else dx.replaceChildren(elencoPaesi(paesi));

  mappaCorrente = () => {
    const tutti = paesiDi(filtra(stato.lingua, stato.provincia));
    if (quale === 'paese') {
      const scelti = [stato.paese, ...(vista.confronta && vista.con ? [vista.con] : [])];
      // Il secondo paese del confronto può stare fuori dai filtri: sulla mappa ci va comunque.
      const mancanti = paesiDi(voci).filter((p) => scelti.includes(p.c.name) && !tutti.some((t) => t.c.name === p.c.name));
      const punti = [...tutti, ...mancanti];
      const vuoto = punti.some((p) => p.c.name === stato.paese) ? undefined : dati.comuni.get(stato.paese);
      disegnaMappa({ paesi: punti, evidenza: new Set(scelti), scelti: scelti.filter((n) => punti.some((p) => p.c.name === n)), vuoto });
    } else if (quale === 'nessuno') {
      // Dove la lingua scelta c'è, fuori dalla provincia; il resto sbiadito.
      disegnaMappa({ paesi: paesiDi(voci), evidenza: new Set(stato.lingua ? paesiDi(filtra(stato.lingua, '', stato.parola)).map((p) => p.c.name) : []) });
    } else if (quale === 'parola') {
      const gruppo = gruppiDi(filtrate)[vista.gruppo];
      const dicono = new Map(paesi.map((p) => [p.c.name, p.lingua]));
      // Grandezza del paese per tutte le sue parole, colore della lingua in cui dice questa.
      disegnaMappa({
        paesi: paesiDi(voci).filter((p) => dicono.has(p.c.name)).map((p) => ({ ...p, lingua: dicono.get(p.c.name)! })),
        evidenza: new Set(gruppo?.paesi), scelti: gruppo?.paesi.slice(0, 1),
      });
    } else disegnaMappa({ paesi: tutti });
  };
  mappaCorrente();

  const nome = stato.paese || 'Paesi';
  $('seg-elenco').lastChild!.textContent = nome;
  segmento();
  const vedi = $('vedi-elenco');
  vedi.replaceChildren(paesi.length === 1 ? 'Vedi il paese in elenco ' : `Vedi i ${numero(paesi.length)} paesi in elenco `, icona('freccia'));
}

function segmento() {
  $('pieno').dataset.vista = vista.tel;
  $('seg-mappa').setAttribute('aria-pressed', String(vista.tel === 'mappa'));
  $('seg-elenco').setAttribute('aria-pressed', String(vista.tel === 'elenco'));
}

// ---- l'Atlante di oggi, quando nessuna forma ha un paese -------------------------------------------

function oggi() {
  $('oggi').hidden = false;
  $('sotto').textContent = 'Ogni paese compare sulla mappa con la sua prima parola. Per ora nessuno: comincia dal tuo.';
  $('sotto').classList.add('sempre');
  const scelto = $('scelto');
  const larghezza = () => (telefono.matches ? 210 : 250);
  let comune: Comune | undefined;
  const disegnaIsola = () => $('mappa-oggi').replaceChildren(mappa(larghezza(), { paesi: [], vuoto: comune }));
  const campo = conSuggerimenti({
    etichetta: 'Trova il tuo paese', segnaposto: 'Scrivi il nome del comune', id: 'comuni-oggi',
    voci: (t) => {
      const q = piega(t);
      if (!q) return [];
      return [...dati.comuni.values()].filter((c) => piega(c.name).includes(q))
        .sort((x, y) => Number(!piega(x.name).startsWith(q)) - Number(!piega(y.name).startsWith(q)) || alfabetico(x.name, y.name))
        .slice(0, 8).map((c) => ({ valore: c.name, righe: [mk('span', '', c.name, ' ', mk('small', '', `· ${c.province}`))] }));
    },
    scegli: (nome) => {
      comune = dati.comuni.get(nome);
      campo.imposta(nome);
      scelto.replaceChildren(
        mk('p', 'primo', `Da ${nome} (provincia di ${comune!.province}) non c'è ancora nessuna parola. Scrivi come si dice da te: il paese comparirà sulla mappa.`),
        mk('p', 'ponte', a('agg', '/parole/', '+ Aggiungi la prima parola')));
      disegnaIsola();
    },
    inviaTesto: (t) => {
      if (t) return;
      comune = undefined;
      scelto.replaceChildren(mk('p', 'primo', invito));
      disegnaIsola();
    },
  });
  const invito = 'Scegli il tuo paese e aggiungi la prima parola: comparirà qui, con il suo nome.';
  scelto.replaceChildren(mk('p', 'primo', invito));
  $('campo-oggi').replaceChildren(campo.box);
  const forme = dati.parole.flatMap((p) => p.forms);
  if (forme.length) {
    const lingue = [...new Set(forme.map((f) => f.language))];
    const sp = $('senza-paese');
    sp.replaceChildren(`Intanto ci ${forme.length === 1 ? 'è' : 'sono'} ${quanti(forme.length, 'forma', 'forme')}`);
    if (lingue.length === 1) sp.append(' in ', linguaTag(lingue[0]));
    if (forme.every((f) => f.imported)) {
      const da = forme.every((f) => f.credit?.license === 'riservata') ? 'da un volume' : 'da fonti scritte';
      sp.append(forme.length === 1 ? ` presa ${da}` : ` prese ${da}`);
    }
    sp.append(', senza paese: ', a('vai in', '/archivio/', `${forme.length === 1 ? 'è' : 'sono'} nell'Archivio `, icona('freccia')));
    sp.hidden = false;
  }
  telefono.addEventListener('change', disegnaIsola);
  disegnaIsola();
}

// ---- avvio ---------------------------------------------------------------------------------------

export async function avviaAtlante() {
  const d = await caricaDati();
  if (!d) { $('stato').textContent = GUASTO; return; }
  dati = d;
  voci = d.parole.flatMap((p) => p.forms.map((f) => ({ p, f, c: (f.place && d.comuni.get(f.place)) || null })));
  $('stato').hidden = true;
  notaFonti($('nota-fonti'), voci.map((v) => v.f));
  const quantiPaesi = paesiDi(voci).length;
  if (!quantiPaesi) return oggi();

  $('sotto').replaceChildren(
    `${quantiPaesi === 1 ? 'Un paese ha' : `${numero(quantiPaesi)} paesi hanno`} almeno una parola. Tocca un punto, cerca un paese, o scrivi una parola per vedere dove si dice così. Tutte le parole in elenco stanno nell'`,
    a('', '/archivio/', 'Archivio'), '.');
  campoParola = conSuggerimenti({
    etichetta: 'Una parola, per vedere dove si dice', segnaposto: telefono.matches ? 'Una parola, dove si dice?' : 'Una parola, per vedere dove si dice', id: 'parole-trovate',
    voci: (t) => trovate(t).map((x) => ({ valore: x.italiano, righe: [mk('span', '', x.italiano), ...(x.forma ? [mk('i', '', x.forma)] : [])] })),
    scegli: scegliParola,
    inviaTesto: (t) => scegliParola(italiano(t)),
  });
  $('campo-parola').replaceChildren(campoParola.box);
  $('legenda').replaceChildren(...LINGUE.map((l) => mk('li', '', pal(l.code), l.nome)));
  $('seg-mappa').addEventListener('click', () => { vista.tel = 'mappa'; segmento(); });
  $('seg-elenco').addEventListener('click', () => { vista.tel = 'elenco'; segmento(); });
  $('vedi-elenco').addEventListener('click', () => { vista.tel = 'elenco'; segmento(); inCima(); });
  for (const m of [telefono, medio]) m.addEventListener('change', () => { if (!telefono.matches) $<HTMLDialogElement>('foglio').close(); mappaCorrente(); });
  addEventListener('popstate', () => { leggiIndirizzo(); disegna(); });
  leggiIndirizzo();
  $('pieno').hidden = false;
  disegna();
}
