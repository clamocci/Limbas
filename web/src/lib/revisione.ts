// SPDX-License-Identifier: AGPL-3.0-or-later
// La revisione: la prossima proposta, l'elenco e la storia di una forma. Lo stato della vista sta nell'indirizzo.
// Solo createElement e textContent: niente di ciò che arriva dal server passa da innerHTML.
import { api, initChrome, renderRich, checkFor, checkPhrase, errorMessage, MAX_FRASE, type Me } from './traduci';
import { diFrasi, occhiello, righeDetto, simili, loStesso, riempiCorrezione, italianiCorretti, MOTIVO_FONTE, type DettoInCoda } from './revisione-frasi';
import { TIPO } from './frasi';
import { pannelloSposta, type Significato } from './sposta';
import { occhielloParola, testoUnisci, righeSignificato, correzioniParola, pannelloUnisci } from './revisione-parole';
import { LINGUE, COLORE_LINGUA } from './lingue';
import { descriviCategoria, pezziEsempio } from './categorie';
import { tastoVoce, lettore, durata, ferma } from './ascolta';
import { libera, nomiFonti, rigaFonte, PERMESSO, type Credito } from './fonte';
import { togli } from './togli';
import { indirizzoPezzo } from './cultura';
import { creaCampi, haCampi, righeForme, approvaTutte, approvaTutteMin, INF, type Campi, type FormaScritta, type SchedaCorso } from './corso-campi';
import { vistaCorso } from './revisione-corso';
import { gestoDi as gestoDiCopie, rigaUguale, spiegaUnione, spiegaChiudi, avvisoForma, testoUnisci as testoUnisciCopie, vociDelGruppo, fraseUnione, type Gesto, type VoceSostegno } from './revisione-copie';
import { $, mk, bottone, nomeLingua, linguaTag, delParlato, giorni, daQuando, giorniDa, dataCorta, dataLunga, entra, delNome } from './staff';

type Unit = { id: string; text: string; context: string; section: string; note: string; uses: number; project: string; allowsVariants: boolean; example: string | null; meanings: Significato[]; added?: boolean; local?: boolean };
type Voce = { id: string; place: string; seconds: number };
type Prop = {
  voice: (Voce & { otherSpeaker: boolean }) | null; sameSpelling: boolean;
  id: string; place: string | null; text: string; fromApp: boolean; createdAt: string; author: string; suspended: boolean; own: boolean; blocked: boolean;
  supports: number; supporters: string[]; muchLonger: boolean; check: string[];
  warnings: string[]; near: string[]; placeLanguage: string | null; placeUnknown: boolean;
  saying: DettoInCoda | null; forms?: FormaScritta[]; means?: string | null;
  supporterVoices?: VoceSostegno[]; copyOf?: number | null; copies?: number[]; sameAs?: { id: string; text: string; place: string | null; voices: number } | null;
};
type Form = { text: string; place: string | null; fromSource: boolean; id: string; voices: Voce[]; source: string | null; credit: Credito | null; forms?: FormaScritta[] };
type Queue = { unit: Unit | null; proposals: Prop[]; approved: Form[]; pending: number; before: number; finished: boolean; card?: SchedaCorso | null };
type Item = {
  id: string; text: string; place: string | null; createdAt: string; decidedAt: string | null; unitText: string; context: string; section: string | null;
  project: string; allowsVariants: boolean; means?: string | null; fromImport: boolean; fromSource: boolean; author: string; own: boolean; blocked: boolean; suspended: boolean;
  voiceSeconds: number | null; wikimedia: boolean;
};
type Elenco = { counts: Record<string, number>; total: number; places: string[]; authors: { id: string; name: string }[]; items: Item[] };
type Evento = {
  at: string; what: string; who: string; curator: boolean; text: string; place: string | null; reason: string | null; self: boolean; from: string | null;
  voice: 'sent' | 'approved' | 'rejected' | null; voiceReason: string | null; report: string | null; people?: string[] | null;
};
type Storia = {
  language: string; text: string; unit: Unit; approved: Form[]; approvedId: string | null; fromSource: boolean; source: string | null; credit: Credito | null;
  canCorrect: boolean; movableId: string | null; events: Evento[]; card?: SchedaCorso | null; means?: string | null;
};
type Segnalata = {
  proposalId: string; recordingId: string | null; text: string; unitText: string; context: string; example: string | null; place: string | null;
  approvedAt: string; seconds: number | null; voices: Voce[]; author: string | null; supports: number; credit: Credito | null;
  items: { reason: string; note: string | null; at: string }[];
};
type Motivo = { label: string; text: string };

const params = new URLSearchParams(location.search);
const vista = ['elenco', 'storia', 'segnalazioni', 'corso'].includes(params.get('vista') ?? '') ? params.get('vista')! : 'prossima';
let lingua = params.get('lingua') ?? '';
const cerca = params.get('q') ?? '';
let progetto = params.get('progetto') ?? '';
let focus = params.get('focus') ?? '';

/** L'errore sta in cima alla pagina: da telefono, in fondo alla scheda, va portato in vista. */
const fail = (m: string) => {
  $('errore').textContent = m;
  $('errore').hidden = !m;
  if (m) $('errore').scrollIntoView({ block: 'center' });
};
const wide = () => matchMedia('(min-width: 861px)').matches;
const colore = (e: HTMLElement) => e.style.setProperty('--c', COLORE_LINGUA[lingua] ?? '#6B655C');

/** L'indirizzo di una vista, tenendo lingua, progetto e ricerca. */
function indirizzo(v: string, extra: Record<string, string> = {}) {
  const p = new URLSearchParams({ lingua });
  if (v !== 'prossima') p.set('vista', v);
  if (progetto) p.set('progetto', progetto);
  if (cerca) p.set('q', cerca);
  for (const [k, val] of Object.entries(extra)) if (val) p.set(k, val);
  return '/revisione/?' + p;
}

function paragrafoEsempio(el: HTMLElement, u: Unit, coda: (Node | string)[]) {
  el.textContent = '';
  if (u.example) el.append(...pezziEsempio(u.example));
  const cat = mk('span', 'cat', ...coda);
  el.append(cat);
  el.hidden = !u.example && !cat.textContent;
}

/** «standard ortografico del sassarese, pagina 50» → «standard ortografico, p. 50». */
const fonteCorta = (f: string) => f.replace(/ del sassarese/, '').replace('pagina ', 'p. ');

/** Le forme di un significato, una riga per grafia: le voci da ascoltare e poi i paesi senza voce o la fonte. */
function forme(ul: HTMLElement, approvate: Form[], dettaglio: 'scheda' | 'storia') {
  ul.textContent = '';
  const righe = new Map<string, { paesi: string[]; voci: Voce[]; fonte: string | null; daFonte: boolean; credito: Credito | null }>();
  for (const f of approvate) {
    const r = righe.get(f.text) ?? { paesi: [], voci: [], fonte: null, daFonte: false, credito: null };
    if (libera(f.credit)) r.credito = f.credit;
    if (f.place && !r.paesi.includes(f.place)) r.paesi.push(f.place);
    r.voci.push(...f.voices);
    r.fonte ??= f.source;
    r.daFonte ||= f.fromSource;
    righe.set(f.text, r);
  }
  for (const [testo, r] of righe) {
    const b = mk('b');
    renderRich(b, testo);
    const li = mk('li', '', b);
    for (const v of r.voci) li.append(tastoVoce(v.id, v.place));
    const conVoce = new Set(r.voci.map((v) => v.place));
    const muti = r.paesi.filter((p) => !conVoce.has(p));
    const dove: string[] = [];
    if (muti.length) dove.push(muti.join(', ') + (r.voci.length ? ', senza voce' : ''));
    // Nella storia la fonte ha la sua riga sotto.
    if (dettaglio === 'scheda' && r.daFonte && !r.credito) dove.push(r.fonte ? fonteCorta(r.fonte) : 'da una fonte scritta');
    if (dove.length) li.append(mk('span', '', dove.join(' · ')));
    if (dettaglio === 'scheda' && r.credito) li.append(rigaFonte(r.credito));
    colore(li);
    ul.append(li);
  }
}

// ---- testa: lingue e schede -------------------------------------------------------------------------

async function testa(me: Me) {
  const r = await api<{ decidedToday: number; numbersEnabled?: boolean; languages: { code: string; curator: boolean; pending: number; oldest: string | null; reports: number; cultureReports: number; phrases?: number }[] }>('/v1/review/summary');
  if (!r.ok) return;
  // «I tuoi numeri» compare solo se il server dice che i numeri per persona sono accesi e chi legge è curatore.
  $('s-numeri').hidden = r.data.numbersEnabled !== true;
  const ordine = (c: string) => LINGUE.findIndex((l) => l.code === c);
  const mie = r.data.languages.sort((a, b) => ordine(a.code) - ordine(b.code));
  const box = $('lingue');
  box.textContent = '';
  for (const l of mie) {
    const on = l.code === lingua;
    // Di una lingua che non cura, chi amministra vede solo le segnalazioni.
    const b = bottone('chip-comune', nomeLingua(l.code), () => { lingua = l.code; location.href = indirizzo(!l.curator ? 'segnalazioni' : vista === 'storia' ? 'elenco' : vista); });
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String(on));
    b.dataset.selected = String(on);
    b.style.setProperty('--chip-color', COLORE_LINGUA[l.code] ?? '#6B655C');
    b.append(mk('b', '', String(l.curator ? l.pending : l.reports + l.cultureReports)));
    box.append(b);
  }
  const qui = mie.find((l) => l.code === lingua);
  const curo = me.curatorLanguages.includes(lingua);
  for (const id of ['s-prossima', 's-elenco', 's-corso', 's-cultura']) $(id).hidden = !curo;
  if (!curo) $('s-numeri').hidden = true;
  const pezzi = qui && curo ? [`${qui.pending} in attesa`] : [];
  if (qui?.phrases) pezzi.push(`${qui.phrases} frasi e proverbi`);
  if (qui?.oldest) pezzi.push(`la più vecchia ${daQuando(giorniDa(qui.oldest))}`);
  pezzi.push(`ne hai decise ${r.data.decidedToday} oggi`);
  const segnalate = qui ? qui.reports + qui.cultureReports : 0;
  $('conteggi').textContent = pezzi.join(' · ');
  $('n-segnalazioni').textContent = String(segnalate);
  $('n-segnalazioni').hidden = !segnalate;
  $('testa').hidden = me.curatorLanguages.length === 0 && !me.isAdmin;
}

function schede() {
  for (const [id, v] of [['s-prossima', 'prossima'], ['s-elenco', 'elenco'], ['s-segnalazioni', 'segnalazioni'], ['s-corso', 'corso']]) {
    const a = $<HTMLAnchorElement>(id);
    a.href = indirizzo(v);
    const on = v === (vista === 'storia' ? 'elenco' : vista);
    a.classList.toggle('on', on);
    if (on) a.setAttribute('aria-current', 'page');
  }
}

// ---- la prossima --------------------------------------------------------------------------------------

const skipped: string[] = [];
let q: Queue | null = null;
let sel = 0;
let modo: 'decidi' | 'correggi' | 'rifiuta' | 'sposta' | 'voce' = 'decidi';
/** La proposta appena spostata: sul nuovo significato lo si dice. */
let appenaSpostata = '';
let busy = false;
let last: string | null = null;
let motivi: Motivo[] = [];
let motiviPropri = false;

const prop = () => q!.proposals[sel];

// ---- le schede del corso ------------------------------------------------------------------------------------

/** Le forme che l'archivio ha già per la parola della scheda in coda (la scelta del corso per prima). */
let formeParola: Form[] = [];
let campiCorr: Campi | null = null;
const baseVerbo = () => formeParola[0]?.text ?? null;
const ETICHETTA_CORSO: Record<string, string> = { noun: 'Nome', adjective: 'Aggettivo', phrase: 'Frase', word: 'Parola' };
const occhielloCorso = (c: SchedaCorso) => `Lezione ${c.lesson} · ${c.kind === 'verb' ? `Verbo, al ${c.tense ?? 'presente'}` : ETICHETTA_CORSO[c.kind] ?? c.theme}`;
const categoriaCorso = (c: SchedaCorso, u: Unit) => (c.kind === 'verb' ? 'verbo' : c.kind === 'adjective' ? 'aggettivo' : u.context);
const formeScritte = (p: Prop) => Object.fromEntries((p.forms ?? []).map((f) => [f.key, f.text]));

async function caricaFormeParola() {
  formeParola = [];
  const c = q?.card;
  if (!haCampi(c)) return;
  const r = await api<{ cards: { card: { unitId: string }; options: { level: string; text: string; place: string | null; chosen: boolean; proposalId: string }[] }[] }>(
    `/v1/review/course?language=${encodeURIComponent(lingua)}&lesson=${c.lesson}`);
  const mia = r.ok ? r.data.cards.find((x) => x.card.unitId === c.unitId) : null;
  formeParola = (mia?.options ?? []).filter((o) => o.level === 'word').sort((a, b) => Number(b.chosen) - Number(a.chosen))
    .map((o) => ({ text: o.text, place: o.place, fromSource: false, id: o.proposalId, voices: [], source: null, credit: null }));
}
const chi = () => (prop().own ? 'te' : prop().fromApp ? 'l\'app' : prop().author);
// Per proverbi e frasi si dice «testo», per le parole «forma».
const frasi = () => diFrasi(q?.unit?.project ?? '');
const laForma = () => (frasi() ? 'il testo' : 'la forma');
/** La spunta «È lo stesso proverbio», se c'è: che cosa aggiunge all'approvazione. */
let stesso: () => Record<string, unknown> = () => ({});
const controllo = (testo: string) => (frasi() || q?.card?.kind === 'phrase' ? checkPhrase(testo) : checkFor(q!.unit!.allowsVariants, q!.unit!.text, testo));
const spiegazione = (codice: string, testo: string) => (frasi() && codice === 'too_long'
  ? `Troppo lunga: al massimo ${MAX_FRASE} caratteri.` : errorMessage(codice, q!.unit!.text, testo, q!.unit!.allowsVariants));

function setMode(m: typeof modo) {
  modo = m;
  const p = prop();
  $('p-voce').hidden = m !== 'voce';
  $('p-correggi').hidden = m !== 'correggi';
  $('p-rifiuta').hidden = m !== 'rifiuta';
  $('p-sposta').hidden = m !== 'sposta';
  $('b-sposta').hidden = m === 'sposta' || (!q!.unit!.added && !q!.unit!.meanings.length);
  if (m === 'sposta' && q!.unit!.added) pannelloUnisci($('p-sposta'), {
    proposta: p.id, testo: p.text, locale: !!q!.unit!.local,
    annulla: () => setMode('decidi'),
    unita: async () => { lasciaFocus(); $('fatto').hidden = true; await Promise.all([carica(), testa(me)]); },
  });
  else if (m === 'sposta') pannelloSposta($('p-sposta'), {
    proposta: p.id, testo: p.text, italiano: q!.unit!.text, significati: q!.unit!.meanings,
    annulla: () => setMode('decidi'),
    spostata: async () => {
      // La coda segue la proposta: si vede sul nuovo significato, pronta da decidere.
      focus = p.id;
      appenaSpostata = p.id;
      $('fatto').hidden = true;
      await Promise.all([carica(), testa(me)]);
    },
  });
  $('decisioni').hidden = m !== 'decidi' || p.blocked;
  $('salta-box').hidden = m !== 'decidi';
  $('spiega-gesto').hidden = m !== 'decidi' || p.blocked || !$('spiega-gesto').textContent;
  if (m === 'correggi') {
    $('t-correggi').textContent = p.own ? 'Correggi e approva la tua proposta' : `Correggi e approva la proposta di ${chi()}`;
    $('nota-correggi').textContent = (p.own || p.fromApp ? '' : `Nei ringraziamenti compariranno sia ${p.author} sia tu.`)
      + (q!.unit!.allowsVariants ? ' Se la grafia diversa è una variante vera e non un errore, usa «Approva».' : '');
    $('corr-detto').hidden = !p.saying;
    if (p.saying) riempiCorrezione(p.saying);
    // Una parola aggiunta da una persona: anche la parola italiana (se c'è) e cosa vuol dire.
    $('corr-parola').hidden = !q!.unit!.added;
    $('r-c-italiano').hidden = !!q!.unit!.local;
    $<HTMLInputElement>('c-italiano').value = q!.unit!.text;
    $<HTMLTextAreaElement>('c-cosa').value = p.means ?? '';
    $<HTMLTextAreaElement>('correzione').value = p.text;
    // Una scheda con più forme si corregge a caselle: tutte, le vuote comprese, e il verbo.
    campiCorr = null;
    $('corr-campi').textContent = '';
    const conForme = haCampi(q!.card) && !!p.forms?.length;
    $('corr-campi').hidden = !conForme;
    $('correzione').hidden = conForme;
    if (conForme) {
      campiCorr = creaCampi({ scheda: q!.card!, parolaIt: q!.unit!.text, iniziali: formeScritte(p), verbo: formeScritte(p)[INF] ?? null, verboAperto: true, cambiato: controllaCorrezione, fine: () => void conferma() });
      $('corr-campi').append(campiCorr.radice);
    }
    $('corr-voce').hidden = !p.voice;
    $<HTMLInputElement>('voce-dice').checked = false;
    controllaCorrezione();
    if (campiCorr) { if (wide()) campiCorr.primo(); else $('p-correggi').scrollIntoView({ block: 'nearest' }); }
    else if (wide()) $('correzione').focus(); else $('p-correggi').scrollIntoView({ block: 'nearest' });
  }
  if (m === 'rifiuta') {
    const cosa = p.voice ? `Perché rifiuti ${frasi() ? 'testo' : 'forma'} e voce?` : frasi() ? 'Perché lo rifiuti?' : 'Perché la rifiuti?';
    $('t-rifiuta').textContent = p.own || p.fromApp ? cosa : `${cosa} ${p.author} lo leggerà`;
    $('t-ok-rif').textContent = p.voice ? `Rifiuta ${frasi() ? 'testo' : 'forma'} e voce` : 'Rifiuta';
    $<HTMLTextAreaElement>('motivo').value = '';
    $<HTMLButtonElement>('ok-rif').disabled = true;
    $('scegli-motivo').hidden = false;
    $('scrivi-motivi').hidden = true;
    $('modifica-motivi').hidden = false;
    disegnaMotivi();
    if (wide()) $('motivo').focus(); else $('p-rifiuta').scrollIntoView({ block: 'nearest' });
  }
  if (m === 'voce' && p.voice) {
    $('chi-legge-voce').textContent = `«${p.text}» da ${p.voice.place} entra ${q!.unit!.allowsVariants ? 'nell\'archivio' : 'nel catalogo'} senza voce.`
      + (p.own ? '' : ` ${p.author} legge il motivo in «I miei contributi».`);
    $<HTMLTextAreaElement>('motivo-voce').value = '';
    $<HTMLButtonElement>('ok-voce').disabled = true;
    const box = $('motivi-voce');
    box.textContent = '';
    for (const [nome, testo] of MOTIVI_VOCE) {
      box.append(bottone('', nome, () => {
        for (const b of box.children) b.setAttribute('aria-pressed', String((b as HTMLButtonElement).textContent === nome));
        $<HTMLTextAreaElement>('motivo-voce').value = testo;
        $<HTMLButtonElement>('ok-voce').disabled = false;
        $('motivo-voce').focus();
      }));
    }
    if (wide()) $('motivo-voce').focus(); else $('p-voce').scrollIntoView({ block: 'nearest' });
  }
}

const MOTIVI_VOCE: [string, string][] = [
  ['Non si sente bene', 'Si sente molto rumore di fondo: la parola non si capisce. Se puoi, registrala di nuovo in un posto tranquillo.'],
  ['Dice un\'altra parola', 'La registrazione dice un\'altra parola rispetto a quella scritta.'],
  ['Si sente un\'altra persona', 'Si sentono anche altre persone: serve una registrazione con una voce sola.'],
  ['Sembra una persona minorenne', 'Sembra la voce di una persona minorenne: non registriamo minori.'],
  ['Non è il paese indicato', 'La pronuncia non sembra del paese indicato: controlla il paese e registra di nuovo.'],
];

// Attorno a una parola gli spazi non contano.
const correzione = () => { const v = $<HTMLTextAreaElement>('correzione').value; return q?.unit?.allowsVariants ? v.trim() : v; };

function controllaCorrezione() {
  if (campiCorr) { $('err-corr').hidden = true; $<HTMLButtonElement>('ok-corr').disabled = !campiCorr.valido(); return; }
  const v = correzione();
  const errs = controllo(v);
  $('err-corr').hidden = errs.length === 0;
  $('err-corr').textContent = errs.length ? spiegazione(errs[0], v) : '';
  $<HTMLButtonElement>('ok-corr').disabled = errs.length > 0;
  $('t-voce-dice').textContent = `La voce dice proprio «${v.trim()}».`;
  // Se il testo sardo non cambia (si correggono solo gli italiani) sulla voce non c'è niente da chiedere.
  const cambiato = !prop().saying || v !== prop().text;
  $('corr-voce').hidden = !prop().voice || !cambiato;
  $('t-ok-corr').textContent = prop().voice && cambiato && !$<HTMLInputElement>('voce-dice').checked ? 'Approva corretta, senza voce' : 'Approva corretta';
}

// ---- motivi di rifiuto ----------------------------------------------------------------------------------

async function caricaMotivi() {
  const r = await api<{ custom: boolean; items: Motivo[] }>(`/v1/review/reasons?language=${encodeURIComponent(lingua)}`);
  if (r.ok) { motivi = r.data.items; motiviPropri = r.data.custom; }
}

function disegnaMotivi() {
  $('di-chi-motivi').textContent = `Motivi ${delParlato(lingua)}, ${motiviPropri ? 'scritti dai curatori' : 'ancora quelli di partenza'}`;
  const box = $('motivi');
  box.textContent = '';
  const tutti = [...motivi];
  if (q!.unit!.project === 'proverbi' && !tutti.some((m) => m.label === MOTIVO_FONTE.label)) tutti.push(MOTIVO_FONTE);
  if (!q!.unit!.allowsVariants && !tutti.some((m) => m.label === 'Troppo lunga'))
    tutti.push({ label: 'Troppo lunga', text: 'Troppo lunga per lo spazio che c\'è nell\'app.' });
  for (const m of tutti) {
    box.append(bottone('', m.label, () => {
      $<HTMLTextAreaElement>('motivo').value = m.text;
      $<HTMLButtonElement>('ok-rif').disabled = false;
      $('motivo').focus();
    }));
  }
}

function rigaMotivo(m: Motivo) {
  const nome = mk('input');
  nome.value = m.label;
  nome.maxLength = 40;
  nome.placeholder = 'Sul bottone';
  nome.setAttribute('aria-label', 'Nome del motivo');
  const testo = mk('textarea');
  testo.value = m.text;
  testo.maxLength = 500;
  testo.rows = 2;
  testo.placeholder = 'Quello che legge chi ha proposto';
  testo.setAttribute('aria-label', 'Testo del motivo');
  const riga = mk('div', 'motivo-riga', nome);
  riga.append(bottone('link-btn', 'Togli', () => riga.remove()), testo);
  return riga;
}

function scriviMotivi(si: boolean) {
  $('scegli-motivo').hidden = si;
  $('scrivi-motivi').hidden = !si;
  $('modifica-motivi').hidden = si;
  if (!si) return;
  const box = $('righe-motivi');
  box.textContent = '';
  for (const m of motivi) box.append(rigaMotivo(m));
}

async function salvaMotivi() {
  const items = [...$('righe-motivi').children].map((r) => ({ label: r.querySelector('input')!.value.trim(), text: r.querySelector('textarea')!.value.trim() }))
    .filter((m) => m.label || m.text);
  const r = await api('/v1/review/reasons', { method: 'PUT', body: { language: lingua, items } });
  if (!r.ok) { fail('Ogni motivo vuole un nome e un testo; al massimo otto.'); return; }
  fail('');
  await caricaMotivi();
  disegnaMotivi();
  scriviMotivi(false);
}

// ---- la scheda ---------------------------------------------------------------------------------------

const AVVISI_PAROLA: Record<string, string> = {
  digits: 'Ci sono dei numeri: controlla che sia una parola.',
  several_forms: 'Sembrano più forme insieme: ogni forma va proposta da sola.',
  many_words: 'Sono più di quattro parole: controlla che non sia una frase.',
  same_as_source: 'Uguale all\'italiano: va bene se si dice davvero così.',
};

function avvisi() {
  const box = $('avvisi');
  box.textContent = '';
  const u = q!.unit!;
  const p = prop();
  const avviso = (...kids: (Node | string)[]) => box.append(mk('div', 'avviso', ...kids));
  const forma = avvisoForma(p);
  if (forma) avviso(...forma.map((x) => (x.forte ? mk('b', '', x.testo) : x.testo)));
  if (appenaSpostata === p.id) avviso('Spostata su questo significato: controlla la frase d\'esempio e decidi.');
  if (p.near.length) avviso('Quasi uguale a ', p.near.map((n) => `«${n}»`).join(', '), ': cambia solo per accenti, apostrofi, trattini o spazi. Controlla se è un doppione.');
  if (p.placeLanguage && p.place)
    avviso(mk('b', '', p.place), ` è fra i paesi ${delNome(nomeLingua(p.placeLanguage))}, e la proposta è in ${nomeLingua(lingua)}: controlla il paese.`);
  if (p.placeUnknown) avviso(`«${p.place}» non è nell'elenco dei comuni: è un nome scritto a mano.`);
  for (const w of p.warnings) if (AVVISI_PAROLA[w]) avviso(AVVISI_PAROLA[w]);
  if (p.muchLonger && !u.allowsVariants) avviso('Molto più lunga dell\'italiano: controlla che stia nello spazio.');
  if (p.check.length) avviso('Attenzione: ' + spiegazione(p.check[0], p.text));
  stesso = () => ({});
  if (p.saying) {
    if (p.saying.permission === false)
      avviso(`Si approva solo dopo che l'amministratore ha registrato il permesso scritto per «${p.saying.bookTitle}».`);
    stesso = loStesso(box, p.saying, p.text, p.place, !!p.voice);
  }
}

// ---- copie, forme già approvate e voci di chi sostiene (mockup doppioni-e-voci B1-B3) ----------------------------

/** La scelta del curatore su ogni voce di sostegno: si tiene, o non si tiene con un motivo pronto. */
const sostegni = new Map<string, { voice: 'approve' | 'reject'; reason: string }>();
const decisioniSostegno = (p: Prop) => Object.fromEntries((p.supporterVoices ?? []).map((v) => [v.id, sostegni.get(v.id) ?? { voice: 'approve' as const, reason: '' }]));
const perServer = (p: Prop) => Object.fromEntries(Object.entries(decisioniSostegno(p)).map(([id, c]) => [id, c.voice === 'approve' ? { voice: 'approve' } : { voice: 'reject', reason: c.reason }]));
/** Il gesto della scheda: il numero di voci dell'unione segue le voci che il curatore ha tolto con «Non tenerla». */
const gestoDi = (ps: Prop[], i: number) => gestoDiCopie(ps, i, (id) => sostegni.get(id)?.voice === 'reject');
const conSostegni = (p: Prop) => ((p.supporterVoices?.length ?? 0) ? { supporterVoices: perServer(p) } : {});

/** Sotto la voce di una proposta: quella di chi la sostiene. «Tienila» e «Non tenerla» si vedono solo sulla scheda scelta (`vestiVociSostegno`). */
function voceDiSostegno(v: VoceSostegno) {
  const motivo = mk('select', 'motivo-sostegno');
  motivo.setAttribute('aria-label', `Perché non tieni la voce di ${v.by}`);
  for (const [nome] of MOTIVI_VOCE) motivo.add(new Option(nome, nome));
  const tieni = bottone('link-btn', 'Tienila', () => scegli('approve', true));
  const non = bottone('link-btn', 'Non tenerla', () => scegli('reject', true));
  tieni.setAttribute('aria-label', `Tienila (voce di ${v.by})`);
  non.setAttribute('aria-label', `Non tenerla (voce di ${v.by})`);
  const scegli = (voice: 'approve' | 'reject', dalPersona = false) => {
    sostegni.set(v.id, { voice, reason: voice === 'reject' ? MOTIVI_VOCE.find(([n]) => n === motivo.value)![1] : '' });
    tieni.setAttribute('aria-pressed', String(voice === 'approve'));
    non.setAttribute('aria-pressed', String(voice === 'reject'));
    motivo.hidden = voice === 'approve';
    if (dalPersona && q) vestiGesto();                 // il conto delle voci dell'unione cambia
  };
  motivo.addEventListener('change', () => scegli('reject', true));
  motivo.hidden = true;
  const az = mk('div', 'voce-sostegno-az', tieni, non, motivo);
  const nota = mk('p', 'piccolo voce-sostegno-nota');
  nota.hidden = true;
  const riga = mk('div', 'voce-sostegno', mk('div', 'voce-sostegno-t', `Voce di ${v.by}, che la sostiene`), lettore(v.id, v.seconds, v.place), az, nota);
  riga.dataset.voceSostegno = v.id;
  // una decisione già presa (la scheda è stata ridisegnata) si ritrova com'era, motivo compreso
  const prima = sostegni.get(v.id);
  const nomeMotivo = prima?.voice === 'reject' ? MOTIVI_VOCE.find(([, testo]) => testo === prima.reason)?.[0] : undefined;
  if (nomeMotivo) motivo.value = nomeMotivo;
  scegli(prima?.voice ?? 'approve');
  return riga;
}

/** Le voci di chi sostiene si decidono solo sulla scheda scelta per approvare o unire: altrove si ascoltano soltanto. */
function vestiVociSostegno() {
  [...$('scelte').children].forEach((scheda, j) => {
    const decide = j === sel && gestoDi(q!.proposals, j)?.tipo !== 'chiudi';
    const chiude = gestoDi(q!.proposals, j)?.tipo === 'chiudi';
    for (const riga of scheda.querySelectorAll<HTMLElement>('.voce-sostegno')) {
      riga.querySelector<HTMLElement>('.voce-sostegno-az')!.hidden = !decide;
      const nota = riga.querySelector<HTMLElement>('.voce-sostegno-nota')!;
      nota.hidden = decide;
      nota.textContent = chiude ? 'Con «Chiudi come copia» questa voce non entra.'
        : 'Se questa voce non va, rifiuta prima la copia: le voci delle copie entrano tutte nell\'unione.';
    }
  });
}

/** Il pulsante pieno, i gesti brevi e la spiegazione sotto, secondo il gesto della scheda scelta. */
function vestiGesto() {
  const p = prop();
  const g = gestoDi(q!.proposals, sel);
  const unisci = g?.tipo === 'unisci', aggiungi = g?.tipo === 'aggiungi', chiudi = g?.tipo === 'chiudi';
  const dec = $('decisioni');
  dec.classList.toggle('dec-unisci', unisci);
  dec.classList.toggle('dec-3', aggiungi);
  dec.classList.toggle('dec-2', chiudi);
  $('b-approva').hidden = chiudi;
  $('b-correggi').hidden = aggiungi || chiudi;
  $('b-copia').hidden = !(aggiungi || chiudi);
  $('b-copia').classList.toggle('btn-pieno', chiudi);
  $('b-copia').classList.toggle('btn-vuoto', !chiudi);
  vestiVociSostegno();
  $('dt-approva').hidden = chiudi;
  $('dd-approva').hidden = chiudi;
  if (g?.tipo === 'unisci') { $('t-approva').textContent = testoUnisciCopie(g.voci); $('dd-approva').textContent = 'approva e unisci le copie'; }
  if (aggiungi) { $('t-approva').textContent = `Aggiungi la voce a ${p.sameAs!.text}`; $('dd-approva').textContent = 'aggiungi la voce alla forma che c\'è'; }
  if (aggiungi || chiudi) $('b-senza-voce').hidden = true;      // con l'unione «Approva la forma, rifiuta la voce» c'è (B1)
  // «V» vale con una voce sola da rifiutare e nessun gesto di copia: la forma c'è già, e lì la voce si aggiunge o non entra
  const vVale = !!p.voice && !p.blocked && !aggiungi && !chiudi;
  $('dt-senza-voce').hidden = !vVale;
  $('dd-senza-voce').hidden = !vVale;
  const spiega = unisci ? spiegaUnione(q!.proposals, sel, (id) => sostegni.get(id)?.voice === 'reject') : aggiungi || chiudi ? spiegaChiudi(p as never) : [];
  $('spiega-gesto').replaceChildren(...spiega.map((x) => (x.forte ? mk('b', '', x.testo) : document.createTextNode(x.testo))));
}

function pick(i: number, fuoco = true) {
  if (!q?.proposals[i]) return;
  sel = i;
  const p = prop();
  ferma();
  [...$('scelte').children].forEach((b, j) => { b.setAttribute('aria-checked', String(i === j)); b.setAttribute('tabindex', i === j ? '0' : '-1'); });
  document.querySelectorAll<HTMLElement>('#v-prossima [data-voce]').forEach((e) => { e.hidden = !p.voice; });
  const t = frasi() ? 'testo' : 'forma';
  $('dd-approva').textContent = p.voice ? `approva ${t} e voce` : 'approva';
  $('t-approva').textContent = p.voice ? `Approva ${t} e voce` : 'Approva';
  $('b-senza-voce').firstChild!.textContent = `Approva ${laForma()}, rifiuta la voce `;
  $('dd-senza-voce').textContent = `approva ${laForma()}, rifiuta la voce`;
  $('dd-correggi').textContent = frasi() || q.unit!.added ? 'correggi e approva' : 'correggi la grafia e approva';
  $('t-senza-voce').textContent = `Approva ${laForma()}, rifiuta la voce`;
  $('t-ok-voce').textContent = `Approva ${laForma()}, rifiuta la voce`;
  if (haCampi(q.card) && p.forms?.length) {
    // Si approvano tutte le forme piene: il numero le segue; con una sola è «Approva».
    const n = p.forms.filter((f) => f.key !== INF).length;
    $('t-approva').textContent = approvaTutte(n);
    $('dd-approva').textContent = approvaTutteMin(n);
  }
  $('b-senza-voce').hidden = !p.voice || p.blocked;
  if (fuoco) ($('scelte').children[i] as HTMLElement).focus();
  $('t-proposte').textContent = `Proposta ${q.before + i + 1} di ${q.pending} · aspetta da ${giorni(giorniDa(p.createdAt))}`;
  $('tua').hidden = !p.own;
  $('tua').textContent = p.blocked ? 'È una tua proposta: la decide un altro curatore.'
    : `È una tua proposta. Sei l'unico curatore ${delParlato(lingua)}: puoi deciderla tu, e resta segnato.`;
  const storia = $<HTMLAnchorElement>('link-storia');
  storia.href = indirizzo('storia', { proposta: p.id });
  const lez = haCampi(q.card) ? q.card : null;
  storia.textContent = lez ? `Storia di «${q.unit!.text}»${lez.kind === 'verb' ? `, al ${lez.tense ?? 'presente'}` : ''} →` : p.saying ? `Storia del ${p.saying.kind === 'idiom' ? 'modo di dire' : 'proverbio'} →` : `Storia di «${p.text}» →`;
  if (p.saying) {
    // Il significato e la fonte sono di ogni proposta, non dell'unità.
    $('sezione').textContent = occhiello('proverbi', '', p.saying);
    $('frase').textContent = p.saying.meaning;
    righeDetto($('detto-righe'), p.saying, p.place);
    const ci = simili($('gia'), p.saying);
    $('t-gia').textContent = 'Simili già nell\'archivio';
    $('t-gia').hidden = !ci;
    $('gia').hidden = !ci;
  }
  if (!p.saying && q.unit!.added) righeSignificato($('detto-righe'), p.means);
  vestiGesto();
  avvisi();
  setMode('decidi');
}

function render() {
  fail('');
  // le decisioni sulle voci di sostegno restano per id di voce; quella di una voce che non c'è più si scarta
  const viste = new Set((q?.proposals ?? []).flatMap((p) => (p.supporterVoices ?? []).map((v) => v.id)));
  for (const id of [...sostegni.keys()]) if (!viste.has(id)) sostegni.delete(id);
  const finished = !q || q.finished || !q.unit;
  $('v-prossima').hidden = finished;
  $('finita').hidden = !finished;
  if (finished) {
    const restano = q?.pending ?? 0;
    $('finita-titolo').textContent = restano ? 'Per ora hai finito.' : 'Hai deciso tutto.';
    $('finita-testo').textContent = restano ? 'Quelle che restano sono saltate o aspettano un altro curatore: le trovi nell\'elenco.'
      : 'In questa lingua non ci sono altre proposte da guardare. Le nuove arrivano qui da sole.';
    const vai = $<HTMLAnchorElement>('finita-vai');
    vai.textContent = restano ? 'Vai all\'elenco' : 'Torna a Traduci Macondo';
    vai.href = restano ? indirizzo('elenco') : '/traduci/';
    return;
  }
  const u = q!.unit!;
  const archivio = u.allowsVariants;
  const diQui = diFrasi(u.project);
  $('v-prossima').classList.toggle('di-frasi', diQui);
  $('frase').classList.toggle('sig-it', u.project === 'proverbi');
  $('detto-righe').hidden = u.project !== 'proverbi';
  $('sezione').textContent = diQui ? occhiello(u.project, u.section, null) : archivio ? 'Archivio · parola italiana' : `Macondo · ${u.section}`;
  renderRich($('frase'), u.text);
  if (archivio) paragrafoEsempio($('esempio'), u, [descriviCategoria(u.context)]);
  $('esempio').hidden = !archivio || diQui || !(u.example || u.context);
  // Una scheda del corso: «Lezione 1 · Verbo, al presente», che parola è e le forme che l'archivio ha già per la parola.
  const cc = haCampi(q!.card) ? q!.card : null;
  if (u.project === 'corso' && q!.card) {
    $('sezione').textContent = occhielloCorso(q!.card);
    paragrafoEsempio($('esempio'), { ...u, example: null }, [q!.card.kind === 'phrase' ? (q!.card.situation ?? '') : descriviCategoria(categoriaCorso(q!.card, u))]);
  }
  if (u.added) {
    // «Aggiungi una parola»: la parola italiana nuova, o la parola che in italiano non c'è.
    $('sezione').textContent = occhielloParola(!!u.local);
    $('esempio').replaceChildren(mk('span', 'cat', `${u.context} · aggiunta da ${q!.proposals[0]?.author ?? 'una persona'}`));
    $('esempio').hidden = false;
    $('b-sposta').textContent = testoUnisci(!!u.local);
  } else $('b-sposta').textContent = 'Sposta su un altro significato';
  $('di-macondo').hidden = archivio;
  $('nota').textContent = u.note || u.context || '—';
  $('nota-box').hidden = !(u.note || u.context);
  $('usi').textContent = `Usata in ${u.uses} ${u.uses === 1 ? 'punto' : 'punti'} dell'app.`;
  $('t-gia').textContent = diQui ? 'Già nell\'archivio per questa frase' : archivio ? 'Già nell\'archivio per questo significato' : 'Oggi nel catalogo';
  const gia = cc ? [...formeParola, ...q!.approved] : q!.approved;
  $('t-gia').hidden = gia.length === 0;
  $('gia').hidden = gia.length === 0;
  forme($('gia'), gia, 'scheda');
  $('sostituira').hidden = archivio || q!.approved.length === 0;

  const molte = q!.proposals.length > 1;
  $('dt-numeri').hidden = !molte;
  $('dd-numeri').hidden = !molte;
  const box = $('scelte');
  box.textContent = '';
  q!.proposals.forEach((p, i) => {
    // Dentro ci sono il lettore e i suoi tasti: la scheda non può essere un bottone.
    const b = mk('div', 'scelta');
    b.addEventListener('click', (e) => { if (i !== sel && !(e.target as HTMLElement).closest('button')) pick(i); });
    b.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target === b) pick(i); });
    b.setAttribute('role', 'radio');
    b.dataset.id = p.id;
    if (molte) b.append(mk('kbd', 'solo-tastiera', String(i + 1)));
    const t = mk('div', 'scelta-testo');
    if (cc && p.forms?.length) t.append(righeForme(p.forms, baseVerbo())); else renderRich(t, p.text);
    const c = mk('div', 'scelta-chi');
    if (p.fromApp) c.append(mk('span', 'bollino', 'Era già nell\'app, mai controllata'));
    else {
      c.append(p.own ? 'Tu' : p.author);
      if (p.place) c.append(` · ${p.place}`);
      c.append(' · ', linguaTag(lingua), ' · ', p.supports ? `${p.supports} d'accordo (${p.supporters.join(', ')})` : 'nessuno d\'accordo');
      if (p.suspended) c.append(' · ', mk('span', 'bollino', 'sospeso'));
    }
    b.append(t, c);
    const uguale = rigaUguale(q!.proposals, i);
    if (uguale) {
      const riga = mk('div', 'uguale', mk('span', 'uguale-segno', uguale.testo));
      if (uguale.gesto) {
        const az = bottone('link-btn uguale-az', uguale.gesto === 'aggiungi' ? `Aggiungi la voce a ${p.sameAs!.text}` : 'Chiudi come copia', () => { pick(i, false); void (uguale.gesto === 'aggiungi' ? approva() : chiudiCopia()); });
        riga.append(az);
        riga.classList.add('con-azioni');
      }
      b.append(riga);
    }
    if (p.voice) {
      b.append(lettore(p.voice.id, p.voice.seconds, p.voice.place));
      b.append(mk('div', 'dich', 'Dichiarato da chi l\'ha mandata: ',
        mk('b', '', p.voice.otherSpeaker ? 'parla un\'altra persona, d\'accordo' : 'parla chi l\'ha mandata'), ' · ', mk('b', '', 'ha almeno 18 anni')));
    }
    for (const v of p.supporterVoices ?? []) b.append(voceDiSostegno(v));
    box.append(b);
  });
  pick(Math.max(0, q!.proposals.findIndex((p) => p.id === focus)), false);
}

async function carica() {
  const p = new URLSearchParams({ language: lingua });
  if (skipped.length) p.set('exclude', skipped.join(','));
  if (cerca) p.set('q', cerca);
  if (progetto) p.set('project', progetto);
  if (focus) p.set('focus', focus);
  const r = await api<Queue>('/v1/review?' + p);
  if (r.status === 401) { entra(); return; }
  if (r.status === 403) { $('v-prossima').hidden = true; fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (!r.ok) { fail('Non riesco a leggere la coda. Riprova fra poco.'); return; }
  q = r.data;
  if (q.unit && q.proposals.length === 0) { skipped.push(q.unit.id); return carica(); }
  await caricaFormeParola();
  render();
}

/** La proposta scelta dall'elenco vale una volta: dopo si torna alla coda. */
function lasciaFocus() {
  if (!focus) return;
  focus = '';
  history.replaceState(null, '', indirizzo('prossima'));
}

function fatto(msg: string, id: string) {
  last = id;
  $('fatto-testo').textContent = '✓ ' + msg;
  $('fatto').hidden = false;
}

let me: Me;

async function decidi(path: string, body: unknown, msg: string | ((dati: any) => string)) {
  if (busy || !q?.unit || !prop() || prop().blocked) return;
  busy = true;
  try {
    const id = prop().id;
    ferma();
    const paeseVoce = prop().voice?.place;
    const unitaPrima = q.unit.id;
    const r = await api(`/v1/proposals/${id}/${path}`, { method: 'POST', body });
    if (r.ok) {
      lasciaFocus();
      const testo = typeof msg === 'string' ? msg : msg(r.data);
      fatto(testo.replace(/^✓ /, ''), (path === 'approve' || path === 'merge') && r.data?.approvedId ? r.data.approvedId : id);
      await Promise.all([carica(), testa(me)]);
      // Un'unione o una copia chiusa lasciano le altre proposte della stessa parola: lo si dice.
      if ((path === 'merge' || path === 'close-as-copy') && !$('fatto').hidden)
        $('fatto-testo').textContent += q?.unit?.id === unitaPrima ? ` Ecco le altre di «${q.unit.text}».` : ' Ecco la prossima.';
      $('fatto').scrollIntoView({ block: 'start' });        // da telefono «Annulla» deve restare in vista
    } else if (r.data?.error === 'voice_limit') fail(`Questa forma ha già tre voci da ${paeseVoce}: approva la forma e rifiuta la voce.`);
    else if (r.data?.error === 'voices_changed') { await carica(); fail('Nel frattempo è arrivata una voce nuova: ho ricaricato la scheda. Ascoltala e riprova.'); }
    else if (r.data?.error === 'not_a_copy') { await carica(); fail('Le proposte sono cambiate: ho ricaricato la scheda. Controlla le copie e riprova.'); }
    else if (r.data?.error === 'voice_decision_required') fail('Manca la scelta su una voce: «Tienila» o «Non tenerla».');
    else if (r.data?.error === 'duplicate_variant') fail('Questa forma è già nell\'archivio per lo stesso paese: aggiungi la voce o chiudila come copia.');
    else if (r.data?.error === 'own_proposal') fail('È una tua proposta: la decide un altro curatore.');
    else if (r.data?.error === 'permission_missing') fail('Manca la registrazione del permesso scritto per questo libro: la fa l\'amministratore.');
    else if (r.status === 409) { lasciaFocus(); await carica(); fail('Qualcun altro ha già deciso su questa frase. Ecco la prossima.'); }
    else if (r.status === 403) fail('Prima completa il tuo profilo (soprannome e consenso).');
    else if (r.status === 422 && campiCorr && r.data?.errors && !Array.isArray(r.data.errors)) campiCorr.mostra(r.data.errors);
    else if (r.status === 422) fail('Il testo corretto non va bene: controllalo.');
    else fail('Non sono riuscito a salvare. Riprova.');
  } finally { busy = false; }
}

/** Le correzioni a parola italiana e significato di una parola aggiunta da una persona, se ci sono. */
const parolaCorretta = () => !q?.unit?.added ? {} : correzioniParola(q.unit.local ? '' : $<HTMLInputElement>('c-italiano').value, $<HTMLTextAreaElement>('c-cosa').value,
  { italiano: q.unit.text, cosa: prop().means ?? '' });

const nome = () => (prop()?.saying ? prop().text : q?.unit?.text ?? '');
/** Il corpo di un'unione: le copie, la decisione sulla voce della scelta, quelle sui sostegni e le voci che il curatore ha davanti (una arrivata dopo ferma l'unione). */
const corpoUnione = (g: Extract<Gesto, { tipo: 'unisci' }>, p: Prop, voce: object) => ({
  copies: g.copie.map((j) => q!.proposals[j].id), ...voce, ...conSostegni(p), seenVoices: vociDelGruppo(q!.proposals, sel).map((v) => v.id),
});
const approva = () => {
  if (!q?.unit || !prop()) return;
  const p = prop();
  const g = gestoDi(q.proposals, sel);
  if (g?.tipo === 'chiudi') return;
  if (g?.tipo === 'unisci') {
    return decidi('merge', corpoUnione(g, p, p.voice ? { voice: 'approve' } : {}), (d) => `✓ ${fraseUnione(d)}`);
  }
  const voce = !!p.voice;
  if (g?.tipo === 'aggiungi') return decidi('approve', { ...(voce ? { voice: 'approve' } : {}), ...conSostegni(p) }, `Aggiunta la voce di ${chi()} a «${p.sameAs!.text}»${p.sameAs!.place ? ` per ${p.sameAs!.place}` : ''}. Ecco la prossima.`);
  return decidi('approve', { ...(voce ? { voice: 'approve' } : {}), ...conSostegni(p), ...stesso() }, `Approvata la proposta di ${chi()} per «${nome()}»${voce ? ', con la voce' : ''}. Ecco la prossima.`);
};
/** «Chiudi come copia»: la forma c'era già, nessun motivo da scrivere (lo scrive il server). */
const chiudiCopia = () => {
  if (!q?.unit || !prop()?.sameAs) return;
  return decidi('close-as-copy', undefined, (d) => `Chiusa come copia: ${d.reason}`);
};
const conferma = () => {
  if (modo === 'correggi' && campiCorr && !$<HTMLButtonElement>('ok-corr').disabled)
    return decidi('approve', { forms: campiCorr.leggi(), ...conSostegni(prop()) }, `Approvata, con la tua correzione, «${nome()}». Ecco la prossima.`);
  if (modo === 'correggi' && !$<HTMLButtonElement>('ok-corr').disabled) {
    const dice = $<HTMLInputElement>('voce-dice').checked;
    // «voice» serve se la grafia alla fine è rimasta la stessa, «voiceSays» se è cambiata.
    const resta = dice || (!!prop().saying && correzione() === prop().text);
    const voce = prop().voice ? { voiceSays: dice, voice: resta ? 'approve' : 'reject', voiceReason: resta ? null : 'Dice un\'altra parola.' } : {};
    return decidi('approve', { text: correzione(), ...conSostegni(prop()), ...voce, ...(prop().saying ? italianiCorretti() : {}), ...parolaCorretta(), ...stesso() }, `Approvata, con la tua correzione, «${nome()}». Ecco la prossima.`);
  }
  if (modo === 'voce' && !$<HTMLButtonElement>('ok-voce').disabled) {
    const rifiuto = { voice: 'reject', voiceReason: $<HTMLTextAreaElement>('motivo-voce').value.trim() };
    const g = gestoDi(q!.proposals, sel);
    if (g?.tipo === 'unisci') return decidi('merge', corpoUnione(g, prop(), rifiuto), (d) => `✓ ${fraseUnione(d)}`);
    return decidi('approve', { ...rifiuto, ...conSostegni(prop()), ...stesso() }, `Approvata ${laForma()} di ${chi()} per «${nome()}», senza voce. Ecco la prossima.`);
  }
  if (modo === 'rifiuta' && !$<HTMLButtonElement>('ok-rif').disabled && !$('scegli-motivo').hidden)
    return decidi('reject', { reason: $<HTMLTextAreaElement>('motivo').value.trim() }, `Non accettata la proposta di ${chi()} per «${nome()}». Ecco la prossima.`);
};
const salta = async () => { if (q?.unit) { skipped.push(q.unit.id); lasciaFocus(); await carica(); } };

function ascoltaProssima() {
  $('b-approva').addEventListener('click', approva);
  $('b-correggi').addEventListener('click', () => setMode('correggi'));
  $('b-copia').addEventListener('click', () => void chiudiCopia());
  $('b-rifiuta').addEventListener('click', () => setMode('rifiuta'));
  $('b-salta').addEventListener('click', salta);
  $('b-senza-voce').addEventListener('click', () => setMode('voce'));
  $('ok-voce').addEventListener('click', conferma);
  $('voce-dice').addEventListener('change', controllaCorrezione);
  $('motivo-voce').addEventListener('input', () => { $<HTMLButtonElement>('ok-voce').disabled = !$<HTMLTextAreaElement>('motivo-voce').value.trim(); });
  document.querySelectorAll('[data-annulla]').forEach((b) => b.addEventListener('click', () => setMode('decidi')));
  $('ok-corr').addEventListener('click', conferma);
  $('ok-rif').addEventListener('click', conferma);
  $('correzione').addEventListener('input', controllaCorrezione);
  $('b-sposta').addEventListener('click', () => setMode('sposta'));
  $('motivo').addEventListener('input', () => { $<HTMLButtonElement>('ok-rif').disabled = !$<HTMLTextAreaElement>('motivo').value.trim(); });
  $('modifica-motivi').addEventListener('click', () => scriviMotivi(true));
  $('lascia-motivi').addEventListener('click', () => scriviMotivi(false));
  $('altro-motivo').addEventListener('click', () => { if ($('righe-motivi').children.length < 8) $('righe-motivi').append(rigaMotivo({ label: '', text: '' })); });
  $('salva-motivi').addEventListener('click', salvaMotivi);
  $('annulla-decisione').addEventListener('click', async () => {
    if (!last) return;
    const r = await api(`/v1/proposals/${last}/undo`, { method: 'POST' });
    $('fatto').hidden = true;
    if (r.ok) { skipped.length = 0; await Promise.all([carica(), testa(me)]); }
    else fail('Non si può più annullare: sono passati più di 10 minuti o la frase è cambiata.');
    last = null;
  });
  document.addEventListener('keydown', (e) => {
    if (!q?.unit || $('v-prossima').hidden || e.repeat || e.isComposing) return;
    const typing = (e.target as HTMLElement).matches('textarea, input, select');
    if (e.key === 'Escape' && modo !== 'decidi') { e.preventDefault(); return setMode('decidi'); }
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey) && modo !== 'decidi') { e.preventDefault(); return void conferma(); }
    if (typing || e.ctrlKey || e.metaKey || e.altKey || modo !== 'decidi') return;
    const k = e.key.toLowerCase();
    // Lo spazio su un tasto o un collegamento fa quello che fa sempre.
    if (k === ' ' && prop().voice && !(e.target as HTMLElement).closest('button, a')) {
      e.preventDefault();
      return $('scelte').children[sel].querySelector<HTMLButtonElement>('.lettore .play')?.click();
    }
    if (k === 'v' && prop().voice && !prop().blocked && [undefined, 'unisci'].includes(gestoDi(q.proposals, sel)?.tipo)) { e.preventDefault(); return setMode('voce'); }
    if (/^[1-9]$/.test(k)) { e.preventDefault(); pick(Number(k) - 1); }
    else if (k === 'a') { e.preventDefault(); void approva(); }
    else if (k === 'u' && !prop().blocked) { e.preventDefault(); void chiudiCopia(); }
    else if (k === 'c' && !prop().blocked) { e.preventDefault(); setMode('correggi'); }
    else if (k === 'r' && !prop().blocked) { e.preventDefault(); setMode('rifiuta'); }
    else if (k === 's') { e.preventDefault(); void salta(); }
  });
}

// ---- l'elenco ---------------------------------------------------------------------------------------

const STATI: [string, string][] = [['pending', 'In attesa'], ['reported', 'Segnalate'], ['approved', 'Approvate'], ['rejected', 'Rifiutate'], ['withdrawn', 'Ritirate'], ['removed', 'Tolte']];
let stato = STATI.some(([k]) => k === params.get('stato')) ? params.get('stato')! : 'pending';
let paese = params.get('paese') ?? '';
let autore = params.get('chi') ?? '';
let ordine = params.get('ordine') === 'newest' ? 'newest' : 'oldest';
let voce = ['with', 'without'].includes(params.get('voce') ?? '') ? params.get('voce')! : '';
let mostrate = 0;
let turno = 0;

const filtriElenco = () => ({ stato: stato === 'pending' ? '' : stato, voce, paese, chi: autore, ordine: ordine === 'oldest' ? '' : ordine });

const SVG = 'http://www.w3.org/2000/svg';
/** L'onda accanto alla durata, nella colonna «Voce». */
function onda() {
  const s = document.createElementNS(SVG, 'svg');
  for (const [k, v] of Object.entries({ width: '14', height: '14', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'aria-hidden': 'true' })) s.setAttribute(k, v);
  const p = document.createElementNS(SVG, 'path');
  p.setAttribute('d', 'M4 10v4M8 7v10M12 4v16M16 8v8M20 11v2');
  s.append(p);
  return s;
}

/** «Progetto Tutti»: si vede il valore, e sopra c'è una tendina vera. */
function filtro(nomeF: string, valore: string, scelte: [string, string][], fn: (v: string) => void) {
  const s = mk('select');
  s.setAttribute('aria-label', nomeF);
  for (const [v, t] of scelte) s.add(new Option(t, v, false, v === valore));
  s.addEventListener('change', () => fn(s.value));
  return mk('span', '', `${nomeF} `, mk('b', '', scelte.find(([v]) => v === valore)?.[1] ?? scelte[0][1]), s);
}

function cambiaFiltro() {
  history.replaceState(null, '', indirizzo('elenco', filtriElenco()));
  schede();
  void caricaElenco(true);
}

function rigaElenco(i: Item) {
  const forma = mk('span', 'forma');
  renderRich(forma, i.text);
  const parolaIt = mk('span', 'it');
  if (diFrasi(i.project)) parolaIt.append(i.unitText, mk('small', '', i.project === 'frasi' ? `Frase · ${i.section}` : TIPO[i.section ?? ''] ?? ''));
  else if (i.project === 'corso') parolaIt.append(i.unitText, mk('small', '', `Corso · ${i.section ?? ''}`));
  else if (i.allowsVariants) parolaIt.append(i.unitText, mk('small', '', i.project === 'locali' ? `${i.context} · senza italiano` : i.context), ...(i.means ? [mk('small', '', `«${i.means}»`)] : []));
  else parolaIt.append(`«${i.unitText}»`, mk('small', '', `${i.project === 'macondo' ? 'Macondo' : i.project} · ${i.section ?? 'Altro'}`));
  const luogo = i.place ? mk('span', '', i.place) : mk('span', '', mk('span', 'nessuna', '—'));
  const persona = mk('span', '', i.fromSource ? (i.wikimedia ? 'Wikizionario, non rivista' : 'fonte scritta') : i.own ? `${i.author} (tu)` : i.author);
  if (i.suspended) persona.append(mk('span', 'segno', 'sospeso'));
  else if (i.blocked) persona.append(mk('span', 'segno grigio', 'la decide un altro curatore'));
  const vecchia = stato === 'pending' && giorniDa(i.createdAt) >= 14;
  const quando = mk('span', vecchia ? 'att vecchia' : 'att', stato === 'pending' ? giorni(giorniDa(i.createdAt)) : dataCorta(i.decidedAt ?? i.createdAt));
  const conVoce = i.voiceSeconds === null ? mk('span', '', mk('span', 'nessuna', '—')) : mk('span', '', mk('span', 'voce-c', onda(), ` ${durata(i.voiceSeconds)}`));
  const a = mk('a', 'el-riga', forma, parolaIt, mk('span', 'meta', luogo, conVoce, persona), quando);
  a.href = stato === 'pending' ? indirizzo('prossima', { focus: i.id })
    : indirizzo(stato === 'reported' ? 'segnalazioni' : 'storia', { proposta: i.id, ...filtriElenco() });
  colore(a);
  return a;
}

async function caricaElenco(daCapo: boolean) {
  const mio = ++turno;
  if (daCapo) mostrate = 0;
  const p = new URLSearchParams({ language: lingua, status: stato, order: ordine, skip: String(mostrate) });
  if (progetto) p.set('project', progetto);
  if (paese) p.set('place', paese);
  if (autore) p.set('author', autore);
  if (voce) p.set('voice', voce);
  if (cerca) p.set('q', cerca);
  const r = await api<Elenco>('/v1/review/list?' + p);
  if (mio !== turno) return;
  if (r.status === 401) { entra(); return; }
  if (r.status === 403) { $('v-elenco').hidden = true; fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (!r.ok) { fail('Non riesco a leggere l\'elenco. Riprova fra poco.'); return; }
  fail('');
  const d = r.data;

  const stati = $('stati');
  stati.textContent = '';
  for (const [k, t] of STATI) {
    const b = bottone('filtro', t, () => { stato = k; cambiaFiltro(); });
    b.setAttribute('aria-pressed', String(k === stato));
    b.append(mk('b', '', String(d.counts[k] ?? 0)));
    stati.append(b);
  }
  $('filtri2').replaceChildren(
    filtro('Progetto', progetto, [['', 'Tutti'], ['archivio', 'Archivio'], ['macondo', 'Macondo'], ['corso', 'Corso'], ['proverbi', 'Proverbi e modi di dire'], ['frasi', 'Frasi di tutti i giorni']], (v) => { progetto = v; cambiaFiltro(); }),
    filtro('Voce', voce, [['', 'Con e senza'], ['with', 'Con la voce'], ['without', 'Senza voce']], (v) => { voce = v; cambiaFiltro(); }),
    filtro('Paese', paese, [['', 'Tutti'], ...d.places.map((x): [string, string] => [x, x])], (v) => { paese = v; cambiaFiltro(); }),
    filtro('Chi', autore, [['', 'Tutti'], ['me', 'Io'], ...d.authors.map((x): [string, string] => [x.id, x.name])], (v) => { autore = v; cambiaFiltro(); }),
    filtro('Ordine', ordine, [['oldest', 'Le più vecchie prima'], ['newest', 'Le più recenti prima']], (v) => { ordine = v; cambiaFiltro(); }),
  );
  $('t-quando').textContent = stato === 'pending' ? 'Aspetta da' : 'Quando';

  const box = $('righe');
  if (daCapo) box.textContent = '';
  for (const i of d.items) box.append(rigaElenco(i));
  mostrate += d.items.length;
  $('nessuna-riga').hidden = mostrate > 0;
  const restano = d.total - mostrate;
  $('altre').hidden = restano <= 0 || d.items.length === 0;
  $('altre').textContent = restano === 1 ? 'Mostra l\'ultima' : `Mostra le altre ${restano}`;
}

// ---- la storia di una forma -----------------------------------------------------------------------------

let storia: Storia;

const MOTIVI_SEGNALAZIONE: Record<string, string> = {
  spelling: 'Grafia sbagliata', place: 'Paese sbagliato', unwanted_voice: 'Voce di una persona che non vuole esserci', offensive: 'Contenuto offensivo', other: 'Altro',
};
const dalla = (f: string) => (f.startsWith('standard') ? `dallo ${f}` : `da ${f}`);

function fraseEvento(e: Evento): (Node | string)[] {
  const da = e.place ? ` da ${e.place}` : '';
  const forma = `«${e.text}»` + da;
  // Con una voce di mezzo si dice «la forma» e «la voce»; la grafia si ripete solo se è un'altra.
  const laForma = e.text.toLowerCase() === storia.text.toLowerCase() ? 'la forma' : `«${e.text}»`;
  const parola = (cls: string, t: string) => mk('span', cls, t);
  switch (e.what) {
    case 'moved': return [`Spostata qui ${forma}` + (e.from ? `: prima era in «${e.from}»` : '')];
    case 'imported': return [`Importata ${libera(storia.credit) ? `da ${nomiFonti(storia.credit)}` : storia.source ? dalla(storia.source) : 'da una fonte scritta'}: ${forma}. Senza autore.`];
    case 'in_app': return [parola('s-att', 'Proposta'), `: ${forma} era già nell'app`];
    case 'proposed': return [parola('s-att', 'Proposta'), e.voice ? ` ${laForma} con la voce${da}` : ` ${forma}`];
    case 'voice_added': return [e.voice === 'rejected' ? parola('s-no', 'Rifiutata') : parola('s-ok', 'Approvata'), ` la voce${da}`];
    case 'approved':
    case 'corrected': {
      const come = parola('s-ok', e.what === 'approved' ? 'Approvata' : 'Corretta e approvata');
      const self = e.self ? ' · decisa da chi l\'aveva proposta' : '';
      if (e.voice === 'approved') return [come, ` ${laForma} con la voce${da}${self}`];
      if (e.voice === 'rejected') return [come, ` ${laForma}${da} · `, parola('s-no', 'rifiutata'), ` la voce${self}`];
      return [come, (e.what === 'corrected' ? ': ' : ' ') + forma + self];
    }
    case 'rejected': return [parola('s-no', 'Rifiutata'), e.voice ? ` ${laForma} con la voce${da}` : ` ${forma}`];
    case 'removed': return [parola('s-no', 'Tolta'), ` ${forma}`];
    case 'voice_removed': return [parola('s-no', 'Tolta'), ` la voce${da}`];
    case 'reported': return [parola('s-att', 'Segnalata'), `: ${(MOTIVI_SEGNALAZIONE[e.report ?? ''] ?? 'Altro').toLowerCase()}`];
    case 'reports_closed': return ['Segnalazione chiusa, lasciata com\'è'];
    case 'joined': return ['Spostata su un altro proverbio dal curatore che ha approvato'];
    case 'merged': return [parola('s-ok', 'Approvata e unita'), ` ${forma}, con le proposte di ${(e.people ?? []).join(', ') || 'altre persone'}${e.voice === 'approved' ? ', con la voce' : ''}`];
    case 'copy_closed': return [parola('s-no', 'Chiusa come copia'), ` ${forma}`];
    case 'supported': return [parola('s-att', 'Sostenuta'), e.voice === 'sent' ? ` ${forma}, con la voce` : ` ${forma}`];
    case 'handed_over': return [`Passata a chi la sosteneva: ${forma}`];
    case 'withdrawn': return [`Ritirata ${forma}`];
    case 'undone': return [`Decisione annullata su ${forma}`];
    case 'correction_undone': return [`Correzione annullata: ${forma}`];
    default: return [`Messa da parte ${forma}`];
  }
}

async function caricaStoria() {
  const r = await api<Storia>(`/v1/proposals/${encodeURIComponent(params.get('proposta') ?? '')}/history`);
  if (r.status === 401) { entra(); return; }
  if (!r.ok) { $('v-storia').hidden = true; fail(r.status === 403 ? 'Questa pagina è per i curatori di questa lingua.' : 'Non trovo questa forma.'); return; }
  storia = r.data;
  const u = storia.unit;
  $('v-storia').hidden = false;
  const cc = haCampi(storia.card) ? storia.card : null;
  if (cc) $('st-forma').textContent = u.text; else renderRich($('st-forma'), storia.text);
  $('st-forma').style.color = COLORE_LINGUA[storia.language] ?? '';
  const coda: (Node | string)[] = diFrasi(u.project) ? ['«', u.text, '» · ', linguaTag(storia.language)] : u.allowsVariants ? [u.context ? `${u.context} · ` : '', linguaTag(storia.language)] : ['Macondo · «', u.text, '» · ', linguaTag(storia.language)];
  paragrafoEsempio($('st-esempio'), u, coda);
  const qui = storia.approved.filter((a) => a.text.toLowerCase() === storia.text.toLowerCase());
  $('st-t-archivio').textContent = u.allowsVariants ? 'Nell\'archivio' : 'Nel catalogo';
  forme($('st-gia'), qui, 'storia');
  // Una scheda con più forme: le forme della proposta a righe, come nella coda.
  if (cc && qui[0]?.forms?.length) $('st-gia').replaceChildren(mk('li', '', righeForme(qui[0].forms, null)));
  if (!qui.length) $('st-gia').append(mk('li', '', u.allowsVariants ? 'Non è nell\'archivio.' : 'Non è nel catalogo.'));
  if (libera(storia.credit)) $('st-fonte').replaceChildren(rigaFonte(storia.credit, true));
  else $('st-fonte').textContent = storia.source ? `Fonte: ${storia.source}${(storia.credit as Credito | null)?.license === 'riservata' ? ` · ${PERMESSO}` : ''}.` : 'Importata da una fonte scritta, senza autore.';
  $('st-fonte').hidden = !libera(storia.credit) && !storia.source && !storia.fromSource;
  $('st-p-togli').hidden = true;
  azioniStoria(true);
  $('st-pannello').hidden = true;
  $('st-p-sposta').hidden = true;
  const ul = $('st-storia');
  ul.textContent = '';
  for (const e of storia.events) {
    const testo = mk('span', '', ...fraseEvento(e));
    const motivo = e.reason ?? e.voiceReason;
    if (motivo) testo.append(mk('span', 'mot', `«${motivo}»`));
    ul.append(mk('li', '', mk('span', 'q', dataLunga(e.at)), testo, mk('span', 'chi', e.curator ? `${e.who}, curatore` : e.who)));
  }
}

/** Le azioni in fondo alla forma: correggere la grafia e spostare sul significato giusto, se si può. */
function azioniStoria(si: boolean) {
  const sposta = !!storia.movableId && storia.unit.meanings.length > 0;
  $('st-correggi').hidden = !storia.canCorrect;
  $('st-sposta').hidden = !sposta;
  const togliere = daTogliere().length > 0;
  $('st-togli').hidden = !togliere;
  $('st-azioni').hidden = !si || !(storia.canCorrect || sposta || togliere);
}

// ---- «Togli…»: dalla storia e dalle segnalazioni ------------------------------------------------------------

type DaTogliere = { proposalId: string; recordingId: string | null; nome: string; bottone: string };

function scelteTogli(proposalId: string, paese: string | null, voci: Voce[]): DaTogliere[] {
  const da = paese ? ` da ${paese}` : '';
  return [
    ...voci.map((v) => ({ proposalId, recordingId: v.id, nome: `La voce da ${v.place}`, bottone: 'Togli la voce' })),
    { proposalId, recordingId: null, nome: `La forma${da}${voci.length ? ', con la voce' : ''}`, bottone: 'Togli la forma' },
  ];
}

const daTogliere = () => storia.approved.filter((a) => a.text.toLowerCase() === storia.text.toLowerCase()).flatMap((a) => scelteTogli(a.id, a.place, a.voices));

function pannelloTogli(box: HTMLElement, opts: { scelte: DaTogliere[]; scelta: number; autore: string | null; annulla: () => void; tolto: () => void }) {
  let n = Math.max(0, opts.scelta);
  const motivo = mk('textarea', 'campo-motivo');
  motivo.maxLength = 500;
  motivo.id = box.id + '-motivo';
  const errore = mk('div', 'errore');
  errore.setAttribute('role', 'alert');
  errore.style.marginTop = '12px';
  errore.hidden = true;
  const ok = bottone('btn btn-rosso', opts.scelte[n].bottone, async () => {
    const s = opts.scelte[n];
    ok.disabled = true;
    const r = await api(`/v1/proposals/${s.proposalId}/remove`, { body: { recordingId: s.recordingId, reason: motivo.value.trim() } });
    if (r.ok) return opts.tolto();
    ok.disabled = false;
    errore.textContent = r.status === 409 ? 'È già stata tolta: ricarica la pagina.' : 'Non sono riuscito a toglierla. Riprova.';
    errore.hidden = false;
  });
  ok.style.flex = '1';
  ok.disabled = true;
  motivo.addEventListener('input', () => { ok.disabled = !motivo.value.trim(); });
  const tipi = mk('div', 'scelta-tipo');
  tipi.setAttribute('role', 'radiogroup');
  tipi.setAttribute('aria-label', 'Cosa togli');
  opts.scelte.forEach((s, i) => {
    const radio = mk('input');
    radio.type = 'radio';
    radio.name = box.id + '-cosa';
    radio.checked = i === n;
    const riga = mk('label', i === n ? 'on' : '', radio, mk('span', 'dot'), s.nome);
    radio.addEventListener('change', () => {
      n = i;
      [...tipi.children].forEach((r, j) => r.classList.toggle('on', i === j));
      ok.textContent = s.bottone;
    });
    tipi.append(riga);
  });
  const t = mk('label', 'etichetta', opts.autore ? `Motivo · ${opts.autore} lo leggerà` : 'Motivo · resta nella storia');
  t.htmlFor = motivo.id;
  const nota = mk('p', 'piccolo', 'Sparisce subito dalle pagine pubbliche. Nella storia resta la riga, con il motivo.');
  nota.style.margin = '10px 0 0';
  const annulla = bottone('btn btn-vuoto', 'Annulla', opts.annulla);
  const pannello = mk('div', 'pannello', mk('span', 'etichetta', 'Cosa togli'), tipi, t, motivo, errore, nota, mk('div', 'pannello-azioni', annulla, ok));
  box.replaceChildren(pannello);
  box.hidden = false;
  if (wide()) motivo.focus(); else pannello.scrollIntoView({ block: 'nearest' });
}

function togliStoria() {
  azioniStoria(false);
  pannelloTogli($('st-p-togli'), {
    scelte: daTogliere(), scelta: 0, autore: null,
    annulla: () => { $('st-p-togli').hidden = true; azioniStoria(true); },
    tolto: () => { void caricaStoria(); void testa(me); },
  });
}

// ---- le segnalazioni ----------------------------------------------------------------------------------------

let segnalata: Segnalata | null = null;

async function caricaSegnalazioni() {
  const r = await api<{ items: Segnalata[] }>(`/v1/review/reports?language=${encodeURIComponent(lingua)}`);
  if (r.status === 401) { entra(); return; }
  if (!r.ok) { $('v-segnalazioni').hidden = true; fail(r.status === 403 ? 'Questa pagina è per i curatori di questa lingua.' : 'Non riesco a leggere le segnalazioni. Riprova fra poco.'); return; }
  fail('');
  const cultura = await caricaSegnalazioniCultura();
  const cercata = params.get('proposta');
  const s = segnalata = r.data.items.find((x) => x.proposalId === cercata) ?? r.data.items[0] ?? null;
  $('v-segnalazioni').hidden = !s;
  $('finita').hidden = !!s || cultura > 0;
  if (!s) {
    $('finita-titolo').textContent = 'Nessuna segnalazione aperta.';
    $('finita-testo').textContent = 'Quando qualcuno segnala una forma o una voce di questa lingua, arriva qui.';
    const vai = $<HTMLAnchorElement>('finita-vai');
    vai.textContent = 'Torna alla prossima';
    vai.href = indirizzo('prossima');
    vai.hidden = !me.curatorLanguages.includes(lingua);
    return;
  }
  const voceSua = !!s.recordingId;
  $('sg-occhiello').textContent = `${voceSua ? 'Voce approvata' : 'Forma approvata'} il ${dataLunga(s.approvedAt)} · ${nomeLingua(lingua)}`;
  renderRich($('sg-forma'), s.text);
  $('sg-forma').style.color = COLORE_LINGUA[lingua] ?? '';
  const u = { example: s.example, context: s.context } as Unit;
  paragrafoEsempio($('sg-esempio'), u, [s.example ? descriviCategoria(s.context) : [`«${s.unitText}»`, descriviCategoria(s.context)].filter(Boolean).join(' · ')]);
  const riga = mk('li');
  const sue = s.recordingId ? s.voices.filter((x) => x.id === s.recordingId) : s.voices;
  for (const v of sue) riga.append(tastoVoce(v.id, v.place));
  const chiHa = s.author ? `proposta da ${s.author}` : 'da una fonte scritta';
  riga.append(mk('span', '', [sue.length ? null : s.place, chiHa, s.supports ? `d'accordo in ${s.supports}` : null].filter(Boolean).join(' · ')));
  if (libera(s.credit)) riga.append(rigaFonte(s.credit));
  colore(riga);
  $('sg-gia').replaceChildren(riga);
  const storiaLink = $<HTMLAnchorElement>('sg-storia');
  storiaLink.href = indirizzo('storia', { proposta: s.proposalId });
  storiaLink.textContent = `Storia di «${s.text}» →`;
  storiaLink.hidden = !me.curatorLanguages.includes(lingua);        // la storia è dei curatori di quella lingua
  const n = s.items.length;
  const su = voceSua ? 'questa voce' : 'questa forma';
  $('sg-conto').textContent = n === 1 ? `1 segnalazione aperta su ${su}` : `${n} segnalazioni aperte su ${su}`;
  $('sg-righe').replaceChildren(...s.items.map((x) => mk('div', 'segnalazione',
    mk('div', 'mot-t', MOTIVI_SEGNALAZIONE[x.reason] ?? 'Altro', mk('span', 'q', dataCorta(x.at))),
    mk('p', '', x.note ? `«${x.note}» — una persona` : 'Senza note — una persona'))));
  $('sg-nota').textContent = (n === 1 ? '' : n === 2 ? 'Chi decide chiude entrambe. ' : 'Chi decide le chiude tutte. ') + 'Chi ha segnalato non vede il nome di chi ha proposto.';
  $('sg-azioni').hidden = false;
  $('sg-p-togli').hidden = true;
}

// Le segnalazioni su poesie, filastrocche, indovinelli e il resto di «Cultura»: una voce per pezzo, con «Lascia com'è» e «Togli».
const MOTIVI_CULTURA: Record<string, string> = {
  spelling: 'Errore nel testo o nella traduzione', rights: 'I diritti non tornano', offensive: 'Contenuto offensivo', other: 'Altro',
};
type SegnalataCultura = { id: string; title: string; kind: string; items: { reason: string; note: string | null; at: string }[] };

async function caricaSegnalazioniCultura(): Promise<number> {
  const r = await api<{ items: SegnalataCultura[] }>(`/v1/review/culture/reports?language=${encodeURIComponent(lingua)}`);
  if (!r.ok) { fail('Non riesco a leggere le segnalazioni di Cultura. Riprova fra poco.'); }
  const elenco = r.ok ? r.data.items : [];
  $('v-sg-cultura').hidden = !elenco.length;
  $('sg-cultura').replaceChildren(...elenco.map((x) => {
    const titolo = mk('a', '', x.title);
    titolo.href = x.kind === 'indovinelli' ? '/cultura/indovinelli/' : indirizzoPezzo(x.id);
    const lascia = bottone('btn btn-vuoto', 'Lascia com\'è', async () => {
      lascia.disabled = true;
      const chiusa = await api(`/v1/review/culture/${encodeURIComponent(x.id)}/reports/close`, { method: 'POST' });
      if (chiusa.ok || chiusa.status === 409) await prossimaSegnalazione(chiusa.ok ? `«${x.title}» resta com'è.` : 'Qualcun altro ha già chiuso la segnalazione.');
      else { lascia.disabled = false; fail('Non sono riuscito a salvare. Riprova.'); }
    });
    const via = togli({
      tasto: 'Togli dal sito…', domanda: `Togliere «${x.title}» dal sito?`,
      scelte: [{ nome: x.title, richieste: [{ percorso: `/v1/review/culture/${encodeURIComponent(x.id)}/remove` }] }],
      fatto: () => void prossimaSegnalazione(`«${x.title}» non è più sul sito.`),
    });
    return mk('li', '', mk('h2', 'sg-titolo', titolo), ...x.items.map((i) => mk('div', 'segnalazione',
      mk('div', 'mot-t', MOTIVI_CULTURA[i.reason] ?? 'Altro', mk('span', 'q', dataCorta(i.at))),
      mk('p', '', i.note ? `«${i.note}» — una persona` : 'Senza note — una persona'))), mk('div', 'sg-azioni', lascia, via));
  }));
  return elenco.length;
}

/** Dopo una decisione si passa alla segnalazione successiva. */
async function prossimaSegnalazione(msg: string) {
  params.delete('proposta');
  history.replaceState(null, '', indirizzo('segnalazioni'));
  $('fatto-testo').textContent = '✓ ' + msg;
  $('annulla-decisione').hidden = true;
  $('fatto').hidden = false;
  await Promise.all([caricaSegnalazioni(), testa(me)]);
  $('fatto').scrollIntoView({ block: 'start' });
}

function ascoltaSegnalazioni() {
  $('sg-lascia').addEventListener('click', async () => {
    const s = segnalata!;
    const r = await api('/v1/review/reports/close', { body: { proposalId: s.proposalId, recordingId: s.recordingId } });
    if (r.ok || r.status === 409) await prossimaSegnalazione(r.ok ? `«${s.text}» resta com'è.` : 'Qualcun altro ha già chiuso la segnalazione.');
    else fail('Non sono riuscito a salvare. Riprova.');
  });
  $('sg-togli').addEventListener('click', () => {
    const s = segnalata!;
    const scelte = scelteTogli(s.proposalId, s.place, s.voices);
    $('sg-azioni').hidden = true;
    pannelloTogli($('sg-p-togli'), {
      scelte, scelta: scelte.findIndex((x) => x.recordingId === s.recordingId), autore: s.author && s.author !== 'una persona' ? s.author : null,
      annulla: () => { $('sg-p-togli').hidden = true; $('sg-azioni').hidden = false; },
      tolto: () => void prossimaSegnalazione(`Tolta da «${s.text}».`),
    });
  });
}

function spostaStoria() {
  azioniStoria(false);
  const id = storia.movableId!;
  pannelloSposta($('st-p-sposta'), {
    proposta: id, testo: storia.text, italiano: storia.unit.text, significati: storia.unit.meanings,
    annulla: () => { $('st-p-sposta').hidden = true; azioniStoria(true); },
    spostata: () => { location.href = indirizzo('storia', { proposta: id, ...filtriElenco() }); },
  });
}

function correggiApprovata(si: boolean) {
  $('st-pannello').hidden = !si;
  azioniStoria(!si);
  $('st-p-sposta').hidden = true;
  if (!si) return;
  $('st-t-testo').textContent = `Correggi la grafia di «${storia.text}»`;
  $<HTMLTextAreaElement>('st-testo').value = storia.text;
  // Le caselle di una scheda con più forme: tutte, le vuote comprese, e il verbo.
  campiSt = null;
  $('st-campi').textContent = '';
  const attuale = storia.approved.find((a) => a.id === storia.approvedId);
  const conForme = haCampi(storia.card) && !!attuale?.forms?.length;
  $('st-campi').hidden = !conForme;
  $('st-testo').hidden = conForme;
  if (conForme) {
    const dette = Object.fromEntries(attuale!.forms!.map((f) => [f.key, f.text]));
    campiSt = creaCampi({ scheda: storia.card!, parolaIt: storia.unit.text, iniziali: dette, verbo: dette[INF] ?? null, verboAperto: true, fine: () => void salvaGrafia() });
    $('st-campi').append(campiSt.radice);
    $('st-t-testo').textContent = `Correggi le forme di «${storia.unit.text}»`;
    campiSt.primo();
    return;
  }
  $('st-err').hidden = true;
  // Una parola aggiunta da una persona: anche la parola italiana (se c'è) e cosa vuol dire.
  $('st-parola').hidden = !storia.unit.added;
  $('r-st-italiano').hidden = !!storia.unit.local;
  $<HTMLInputElement>('st-italiano').value = storia.unit.text;
  $<HTMLTextAreaElement>('st-cosa').value = storia.means ?? '';
  $('st-corr-voce').hidden = !haVoci();
  $<HTMLInputElement>('st-voce-dice').checked = false;
  scriviSpuntaStoria();
  $('st-testo').focus();
}

const haVoci = () => daTogliere().some((s) => s.recordingId);
const scriviSpuntaStoria = () => { $('st-t-voce-dice').textContent = `Le voci dicono proprio «${$<HTMLTextAreaElement>('st-testo').value.trim()}».`; };

let campiSt: Campi | null = null;

async function salvaGrafia() {
  if (campiSt) {
    const r = await api<{ approvedId: string }>(`/v1/proposals/${storia.approvedId}/correct`, { body: { forms: campiSt.leggi() } });
    if (r.ok) { location.href = indirizzo('storia', { proposta: r.data.approvedId, ...filtriElenco() }); return; }
    const dati = r.data as any;
    if (r.status === 422 && dati?.errors && !Array.isArray(dati.errors)) campiSt.mostra(dati.errors);
    else if (dati?.error === 'unchanged') { $('st-err').textContent = 'Le forme sono le stesse di prima.'; $('st-err').hidden = false; }
    else if (dati?.error === 'own_proposal') { $('st-err').textContent = 'È una tua proposta: la corregge un altro curatore.'; $('st-err').hidden = false; }
    else { $('st-err').textContent = 'Non sono riuscito a salvare. Riprova.'; $('st-err').hidden = false; }
    return;
  }
  const text = $<HTMLTextAreaElement>('st-testo').value.trim();
  const parola = storia.unit.allowsVariants;
  const lunga = diFrasi(storia.unit.project);
  const errs = lunga ? checkPhrase(text) : checkFor(parola, storia.unit.text, text);
  const errore = (m: string) => { $('st-err').textContent = m; $('st-err').hidden = false; };
  if (errs.length) return errore(lunga && errs[0] === 'too_long' ? `Troppo lunga: al massimo ${MAX_FRASE} caratteri.` : errorMessage(errs[0], storia.unit.text, text, parola));
  const voiceSays = haVoci() ? $<HTMLInputElement>('st-voce-dice').checked : null;
  const parolaNuova = !storia.unit.added ? {} : correzioniParola(storia.unit.local ? '' : $<HTMLInputElement>('st-italiano').value, $<HTMLTextAreaElement>('st-cosa').value,
    { italiano: storia.unit.text, cosa: storia.means ?? '' });
  const r = await api<{ approvedId: string }>(`/v1/proposals/${storia.approvedId}/correct`, { body: { text, voiceSays, ...parolaNuova } });
  if (r.ok) { location.href = indirizzo('storia', { proposta: r.data.approvedId, ...filtriElenco() }); return; }
  const codice = (r.data as any)?.error;
  errore(codice === 'unchanged' ? 'È la stessa grafia di prima.' : codice === 'unit_exists' ? 'Questa parola italiana c\'è già: usa «Uniscila a un\'altra parola».' : codice === 'duplicate_variant' ? 'Questa grafia c\'è già per lo stesso paese.'
    : codice === 'own_proposal' ? 'È una tua proposta: la corregge un altro curatore.' : 'Non sono riuscito a salvare. Riprova.');
}

function ascoltaStoria() {
  $<HTMLAnchorElement>('torna').href = indirizzo('elenco', filtriElenco());
  $('st-correggi').addEventListener('click', () => correggiApprovata(true));
  $('st-sposta').addEventListener('click', spostaStoria);
  $('st-annulla').addEventListener('click', () => correggiApprovata(false));
  $('st-ok').addEventListener('click', salvaGrafia);
  $('st-togli').addEventListener('click', togliStoria);
  $('st-testo').addEventListener('input', scriviSpuntaStoria);
  $('st-testo').addEventListener('keydown', (e) => {
    if (e.key === 'Escape') { e.preventDefault(); correggiApprovata(false); }
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); void salvaGrafia(); }
  });
}

// ---- avvio ------------------------------------------------------------------------------------------

(async () => {
  const chiSono = await initChrome();
  if (!chiSono) { entra(); return; }
  me = chiSono;
  const mie = LINGUE.map((l) => l.code as string).filter((c) => me.curatorLanguages.includes(c));
  if (!mie.length && !me.isAdmin) { fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (!lingua && !mie.length) {
    const r = await api<{ languages: { code: string }[] }>('/v1/review/summary');
    lingua = (r.ok && r.data.languages[0]?.code) || 'sdc';
  }
  lingua ||= mie[0];
  // Chi amministra, di una lingua che non cura, vede le segnalazioni e basta.
  if (me.isAdmin && !mie.includes(lingua) && vista !== 'segnalazioni') { location.replace(indirizzo('segnalazioni')); return; }
  if (vista === 'elenco' || vista === 'corso') $('pagina').classList.add('p-contrib');
  schede();
  await testa(me);
  if (!mie.includes(lingua) && !me.isAdmin) { fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (vista === 'elenco') {
    $('v-elenco').hidden = false;
    $('altre').addEventListener('click', () => caricaElenco(false));
    await caricaElenco(true);
  } else if (vista === 'corso') {
    await vistaCorso({ lingua, lezione: params.get('lezione'), fail, entra });
  } else if (vista === 'storia') {
    ascoltaStoria();
    await caricaStoria();
  } else if (vista === 'segnalazioni') {
    ascoltaSegnalazioni();
    await caricaSegnalazioni();
  } else {
    ascoltaProssima();
    await caricaMotivi();
    await carica();
  }
})();
