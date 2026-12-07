// SPDX-License-Identifier: AGPL-3.0-or-later
// La revisione: la prossima proposta, l'elenco e la storia di una forma. Lo stato della vista sta nell'indirizzo.
// Solo createElement e textContent: niente di ciò che arriva dal server passa da innerHTML.
import { api, initChrome, renderRich, checkFor, errorMessage, type Me } from './traduci';
import { pannelloSposta, type Significato } from './sposta';
import { LINGUE, COLORE_LINGUA } from './lingue';
import { descriviCategoria, pezziEsempio } from './categorie';
import { $, mk, bottone, nomeLingua, linguaTag, delParlato, giorni, daQuando, giorniDa, dataCorta, dataLunga, entra, delNome } from './staff';

type Unit = { id: string; text: string; context: string; section: string; note: string; uses: number; project: string; allowsVariants: boolean; example: string | null; meanings: Significato[] };
type Prop = {
  id: string; place: string | null; text: string; fromApp: boolean; createdAt: string; author: string; suspended: boolean; own: boolean; blocked: boolean;
  supports: number; supporters: string[]; muchLonger: boolean; check: string[];
  warnings: string[]; near: string[]; placeLanguage: string | null; placeUnknown: boolean;
};
type Form = { text: string; place: string | null; fromSource: boolean };
type Queue = { unit: Unit | null; proposals: Prop[]; approved: Form[]; pending: number; before: number; finished: boolean };
type Item = {
  id: string; text: string; place: string | null; createdAt: string; decidedAt: string | null; unitText: string; context: string; section: string | null;
  project: string; allowsVariants: boolean; fromImport: boolean; fromSource: boolean; author: string; own: boolean; blocked: boolean; suspended: boolean;
};
type Elenco = { counts: Record<string, number>; total: number; places: string[]; authors: { id: string; name: string }[]; items: Item[] };
type Evento = { at: string; what: string; who: string; curator: boolean; text: string; place: string | null; reason: string | null; self: boolean; from: string | null };
type Storia = { language: string; text: string; unit: Unit; approved: Form[]; approvedId: string | null; fromSource: boolean; canCorrect: boolean; movableId: string | null; events: Evento[] };
type Motivo = { label: string; text: string };

const params = new URLSearchParams(location.search);
const vista = ['elenco', 'storia'].includes(params.get('vista') ?? '') ? params.get('vista')! : 'prossima';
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

/** Le forme di un significato, una riga per grafia con i suoi paesi. */
function forme(ul: HTMLElement, approvate: Form[]) {
  ul.textContent = '';
  const righe = new Map<string, { paesi: string[]; fonte: boolean }>();
  for (const f of approvate) {
    const r = righe.get(f.text) ?? { paesi: [], fonte: false };
    if (f.place && !r.paesi.includes(f.place)) r.paesi.push(f.place);
    r.fonte ||= f.fromSource;
    righe.set(f.text, r);
  }
  for (const [testo, r] of righe) {
    const b = mk('b');
    renderRich(b, testo);
    const dove = [...r.paesi, ...(r.fonte ? ['da una fonte scritta'] : [])].join(', ');
    const li = mk('li', '', b);
    if (dove) li.append(mk('span', '', dove));
    colore(li);
    ul.append(li);
  }
}

// ---- testa: lingue e schede -------------------------------------------------------------------------

async function testa(me: Me) {
  const r = await api<{ decidedToday: number; languages: { code: string; pending: number; oldest: string | null }[] }>('/v1/review/summary');
  if (!r.ok) return;
  const ordine = (c: string) => LINGUE.findIndex((l) => l.code === c);
  const mie = r.data.languages.sort((a, b) => ordine(a.code) - ordine(b.code));
  const box = $('lingue');
  box.textContent = '';
  for (const l of mie) {
    const on = l.code === lingua;
    const b = bottone('chip-comune', nomeLingua(l.code), () => { lingua = l.code; location.href = indirizzo(vista === 'storia' ? 'elenco' : vista); });
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String(on));
    b.dataset.selected = String(on);
    b.style.setProperty('--chip-color', COLORE_LINGUA[l.code] ?? '#6B655C');
    b.append(mk('b', '', String(l.pending)));
    box.append(b);
  }
  const qui = mie.find((l) => l.code === lingua);
  const pezzi = qui ? [`${qui.pending} in attesa`] : [];
  if (qui?.oldest) pezzi.push(`la più vecchia ${daQuando(giorniDa(qui.oldest))}`);
  pezzi.push(`ne hai decise ${r.data.decidedToday} oggi`);
  $('conteggi').textContent = pezzi.join(' · ');
  $('testa').hidden = me.curatorLanguages.length === 0;
}

function schede() {
  for (const [id, v] of [['s-prossima', 'prossima'], ['s-elenco', 'elenco']]) {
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
let modo: 'decidi' | 'correggi' | 'rifiuta' | 'sposta' = 'decidi';
/** La proposta appena spostata: sul nuovo significato lo si dice. */
let appenaSpostata = '';
let busy = false;
let last: string | null = null;
let motivi: Motivo[] = [];
let motiviPropri = false;

const prop = () => q!.proposals[sel];
const chi = () => (prop().own ? 'te' : prop().fromApp ? 'l\'app' : prop().author);

function setMode(m: typeof modo) {
  modo = m;
  const p = prop();
  $('p-correggi').hidden = m !== 'correggi';
  $('p-rifiuta').hidden = m !== 'rifiuta';
  $('p-sposta').hidden = m !== 'sposta';
  $('b-sposta').hidden = m === 'sposta' || !q!.unit!.meanings.length;
  if (m === 'sposta') pannelloSposta($('p-sposta'), {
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
  if (m === 'correggi') {
    $('t-correggi').textContent = p.own ? 'Correggi e approva la tua proposta' : `Correggi e approva la proposta di ${chi()}`;
    $('nota-correggi').textContent = (p.own || p.fromApp ? '' : `Nei ringraziamenti compariranno sia ${p.author} sia tu.`)
      + (q!.unit!.allowsVariants ? ' Se la grafia diversa è una variante vera e non un errore, usa «Approva».' : '');
    $<HTMLTextAreaElement>('correzione').value = p.text;
    controllaCorrezione();
    if (wide()) $('correzione').focus(); else $('p-correggi').scrollIntoView({ block: 'nearest' });
  }
  if (m === 'rifiuta') {
    $('t-rifiuta').textContent = p.own || p.fromApp ? 'Perché la rifiuti?' : `Perché la rifiuti? ${p.author} lo leggerà`;
    $<HTMLTextAreaElement>('motivo').value = '';
    $<HTMLButtonElement>('ok-rif').disabled = true;
    $('scegli-motivo').hidden = false;
    $('scrivi-motivi').hidden = true;
    $('modifica-motivi').hidden = false;
    disegnaMotivi();
    if (wide()) $('motivo').focus(); else $('p-rifiuta').scrollIntoView({ block: 'nearest' });
  }
}

// Attorno a una parola gli spazi non contano.
const correzione = () => { const v = $<HTMLTextAreaElement>('correzione').value; return q?.unit?.allowsVariants ? v.trim() : v; };

function controllaCorrezione() {
  const v = correzione();
  const errs = checkFor(q!.unit!.allowsVariants, q!.unit!.text, v);
  $('err-corr').hidden = errs.length === 0;
  $('err-corr').textContent = errs.length ? errorMessage(errs[0], q!.unit!.text, v, q!.unit!.allowsVariants) : '';
  $<HTMLButtonElement>('ok-corr').disabled = errs.length > 0;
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
  const uguale = q!.approved.find((a) => a.text.toLowerCase() === p.text.toLowerCase());
  if (u.allowsVariants && uguale) {
    const doppia = q!.approved.some((a) => a.text.toLowerCase() === p.text.toLowerCase() && (a.place ?? '') === (p.place ?? ''));
    if (doppia) avviso(p.place ? `Questa forma è già nell'archivio per ${p.place}: è un doppione.` : 'Questa forma è già nell\'archivio, senza paese: è un doppione.');
    else if (p.place) avviso('Stessa grafia già nell\'archivio: approvando, ', mk('b', '', p.place), ` si aggiunge alla riga di «${uguale.text}».`);
    else avviso(`Stessa grafia già nell'archivio: «${uguale.text}».`);
  }
  if (appenaSpostata === p.id) avviso('Spostata su questo significato: controlla la frase d\'esempio e decidi.');
  if (p.near.length) avviso('Quasi uguale a ', p.near.map((n) => `«${n}»`).join(', '), ': cambia solo per accenti, apostrofi, trattini o spazi. Controlla se è un doppione.');
  if (p.placeLanguage && p.place)
    avviso(mk('b', '', p.place), ` è fra i paesi ${delNome(nomeLingua(p.placeLanguage))}, e la proposta è in ${nomeLingua(lingua)}: controlla il paese.`);
  if (p.placeUnknown) avviso(`«${p.place}» non è nell'elenco dei comuni: è un nome scritto a mano.`);
  for (const w of p.warnings) if (AVVISI_PAROLA[w]) avviso(AVVISI_PAROLA[w]);
  if (p.muchLonger && !u.allowsVariants) avviso('Molto più lunga dell\'italiano: controlla che stia nello spazio.');
  if (p.check.length) avviso('Attenzione: ' + errorMessage(p.check[0], u.text, p.text, u.allowsVariants));
}

function pick(i: number, fuoco = true) {
  if (!q?.proposals[i]) return;
  sel = i;
  const p = prop();
  [...$('scelte').children].forEach((b, j) => b.setAttribute('aria-checked', String(i === j)));
  if (fuoco) ($('scelte').children[i] as HTMLElement).focus();
  $('t-proposte').textContent = `Proposta ${q.before + i + 1} di ${q.pending} · aspetta da ${giorni(giorniDa(p.createdAt))}`;
  $('tua').hidden = !p.own;
  $('tua').textContent = p.blocked ? 'È una tua proposta: la decide un altro curatore.'
    : `È una tua proposta. Sei l'unico curatore ${delParlato(lingua)}: puoi deciderla tu, e resta segnato.`;
  const storia = $<HTMLAnchorElement>('link-storia');
  storia.href = indirizzo('storia', { proposta: p.id });
  storia.textContent = `Storia di «${p.text}» →`;
  avvisi();
  setMode('decidi');
}

function render() {
  fail('');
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
  $('sezione').textContent = archivio ? 'Archivio · parola italiana' : `Macondo · ${u.section}`;
  renderRich($('frase'), u.text);
  if (archivio) paragrafoEsempio($('esempio'), u, [descriviCategoria(u.context)]);
  $('esempio').hidden = !archivio || !(u.example || u.context);
  $('di-macondo').hidden = archivio;
  $('nota').textContent = u.note || u.context || '—';
  $('nota-box').hidden = !(u.note || u.context);
  $('usi').textContent = `Usata in ${u.uses} ${u.uses === 1 ? 'punto' : 'punti'} dell'app.`;
  $('t-gia').textContent = archivio ? 'Già nell\'archivio per questo significato' : 'Oggi nel catalogo';
  $('t-gia').hidden = q!.approved.length === 0;
  $('gia').hidden = q!.approved.length === 0;
  forme($('gia'), q!.approved);
  $('sostituira').hidden = archivio || q!.approved.length === 0;

  const molte = q!.proposals.length > 1;
  $('dt-numeri').hidden = !molte;
  $('dd-numeri').hidden = !molte;
  const box = $('scelte');
  box.textContent = '';
  q!.proposals.forEach((p, i) => {
    const b = bottone('scelta', '', () => pick(i));
    b.setAttribute('role', 'radio');
    b.dataset.id = p.id;
    if (molte) b.append(mk('kbd', 'solo-tastiera', String(i + 1)));
    const t = mk('div', 'scelta-testo');
    renderRich(t, p.text);
    const c = mk('div', 'scelta-chi');
    if (p.fromApp) c.append(mk('span', 'bollino', 'Era già nell\'app, mai controllata'));
    else {
      c.append(p.own ? 'Tu' : p.author);
      if (p.place) c.append(` · ${p.place}`);
      c.append(' · ', linguaTag(lingua), ' · ', p.supports ? `${p.supports} d'accordo (${p.supporters.join(', ')})` : 'nessuno d\'accordo');
      if (p.suspended) c.append(' · ', mk('span', 'bollino', 'sospeso'));
    }
    b.append(t, c);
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

async function decidi(path: string, body: unknown, msg: string) {
  if (busy || !q?.unit || !prop() || prop().blocked) return;
  busy = true;
  try {
    const id = prop().id;
    const r = await api(`/v1/proposals/${id}/${path}`, { method: 'POST', body });
    if (r.ok) {
      lasciaFocus();
      fatto(msg, path === 'approve' && r.data?.approvedId ? r.data.approvedId : id);
      await Promise.all([carica(), testa(me)]);
      $('fatto').scrollIntoView({ block: 'start' });        // da telefono «Annulla» deve restare in vista
    } else if (r.data?.error === 'duplicate_variant') fail('Questa forma è già nell\'archivio per lo stesso paese: puoi rifiutare il doppione.');
    else if (r.data?.error === 'own_proposal') fail('È una tua proposta: la decide un altro curatore.');
    else if (r.status === 409) { lasciaFocus(); await carica(); fail('Qualcun altro ha già deciso su questa frase. Ecco la prossima.'); }
    else if (r.status === 403) fail('Prima completa il tuo profilo (soprannome e consenso).');
    else if (r.status === 422) fail('Il testo corretto non va bene: controllalo.');
    else fail('Non sono riuscito a salvare. Riprova.');
  } finally { busy = false; }
}

const nome = () => q?.unit?.text ?? '';
const approva = () => decidi('approve', {}, `Approvata la proposta di ${chi()} per «${nome()}». Ecco la prossima.`);
const conferma = () => {
  if (modo === 'correggi' && !$<HTMLButtonElement>('ok-corr').disabled)
    return decidi('approve', { text: correzione() }, `Approvata, con la tua correzione, «${nome()}». Ecco la prossima.`);
  if (modo === 'rifiuta' && !$<HTMLButtonElement>('ok-rif').disabled && !$('scegli-motivo').hidden)
    return decidi('reject', { reason: $<HTMLTextAreaElement>('motivo').value.trim() }, `Non accettata la proposta di ${chi()} per «${nome()}». Ecco la prossima.`);
};
const salta = async () => { if (q?.unit) { skipped.push(q.unit.id); lasciaFocus(); await carica(); } };

function ascoltaProssima() {
  $('b-approva').addEventListener('click', approva);
  $('b-correggi').addEventListener('click', () => setMode('correggi'));
  $('b-rifiuta').addEventListener('click', () => setMode('rifiuta'));
  $('b-salta').addEventListener('click', salta);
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
    if (/^[1-9]$/.test(k)) { e.preventDefault(); pick(Number(k) - 1); }
    else if (k === 'a') { e.preventDefault(); void approva(); }
    else if (k === 'c' && !prop().blocked) { e.preventDefault(); setMode('correggi'); }
    else if (k === 'r' && !prop().blocked) { e.preventDefault(); setMode('rifiuta'); }
    else if (k === 's') { e.preventDefault(); void salta(); }
  });
}

// ---- l'elenco ---------------------------------------------------------------------------------------

const STATI: [string, string][] = [['pending', 'In attesa'], ['approved', 'Approvate'], ['rejected', 'Rifiutate'], ['withdrawn', 'Ritirate']];
let stato = STATI.some(([k]) => k === params.get('stato')) ? params.get('stato')! : 'pending';
let paese = params.get('paese') ?? '';
let autore = params.get('chi') ?? '';
let ordine = params.get('ordine') === 'newest' ? 'newest' : 'oldest';
let mostrate = 0;
let turno = 0;

const filtriElenco = () => ({ stato: stato === 'pending' ? '' : stato, paese, chi: autore, ordine: ordine === 'oldest' ? '' : ordine });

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
  if (i.allowsVariants) parolaIt.append(i.unitText, mk('small', '', i.context));
  else parolaIt.append(`«${i.unitText}»`, mk('small', '', `${i.project === 'macondo' ? 'Macondo' : i.project} · ${i.section ?? 'Altro'}`));
  const luogo = i.place ? mk('span', '', i.place) : mk('span', '', mk('span', 'nessuna', '—'));
  const persona = mk('span', '', i.fromSource ? 'fonte scritta' : i.own ? `${i.author} (tu)` : i.author);
  if (i.suspended) persona.append(mk('span', 'segno', 'sospeso'));
  else if (i.blocked) persona.append(mk('span', 'segno grigio', 'la decide un altro curatore'));
  const vecchia = stato === 'pending' && giorniDa(i.createdAt) >= 14;
  const quando = mk('span', vecchia ? 'att vecchia' : 'att', stato === 'pending' ? giorni(giorniDa(i.createdAt)) : dataCorta(i.decidedAt ?? i.createdAt));
  const a = mk('a', 'el-riga', forma, parolaIt, mk('span', 'meta', luogo, mk('span'), persona), quando);
  a.href = stato === 'pending' ? indirizzo('prossima', { focus: i.id }) : indirizzo('storia', { proposta: i.id, ...filtriElenco() });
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
    filtro('Progetto', progetto, [['', 'Tutti'], ['archivio', 'Archivio'], ['macondo', 'Macondo']], (v) => { progetto = v; cambiaFiltro(); }),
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

function fraseEvento(e: Evento): (Node | string)[] {
  const forma = `«${e.text}»` + (e.place ? ` da ${e.place}` : '');
  const parola = (cls: string, t: string) => mk('span', cls, t);
  switch (e.what) {
    case 'moved': return [`Spostata qui ${forma}` + (e.from ? `: prima era in «${e.from}»` : '')];
    case 'imported': return [`Importata da una fonte scritta: ${forma}. Senza autore.`];
    case 'in_app': return [parola('s-att', 'Proposta'), `: ${forma} era già nell'app`];
    case 'proposed': return [parola('s-att', 'Proposta'), ` ${forma}`];
    case 'approved': return [parola('s-ok', 'Approvata'), ` ${forma}` + (e.self ? ' · decisa da chi l\'aveva proposta' : '')];
    case 'corrected': return [parola('s-ok', 'Corretta e approvata'), `: ${forma}`];
    case 'rejected': return [parola('s-no', 'Rifiutata'), ` ${forma}`];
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
  renderRich($('st-forma'), storia.text);
  $('st-forma').style.color = COLORE_LINGUA[storia.language] ?? '';
  const coda: (Node | string)[] = u.allowsVariants ? [u.context ? `${u.context} · ` : '', linguaTag(storia.language)] : ['Macondo · «', u.text, '» · ', linguaTag(storia.language)];
  paragrafoEsempio($('st-esempio'), u, coda);
  const qui = storia.approved.filter((a) => a.text.toLowerCase() === storia.text.toLowerCase());
  $('st-t-archivio').textContent = u.allowsVariants ? 'Nell\'archivio' : 'Nel catalogo';
  forme($('st-gia'), qui.map((a) => ({ ...a, fromSource: false })));
  if (!qui.length) $('st-gia').append(mk('li', '', u.allowsVariants ? 'Non è nell\'archivio.' : 'Non è nel catalogo.'));
  $('st-fonte').hidden = !storia.fromSource;
  azioniStoria(true);
  $('st-pannello').hidden = true;
  $('st-p-sposta').hidden = true;
  const ul = $('st-storia');
  ul.textContent = '';
  for (const e of storia.events) {
    const testo = mk('span', '', ...fraseEvento(e));
    if (e.reason) testo.append(mk('span', 'mot', `«${e.reason}»`));
    ul.append(mk('li', '', mk('span', 'q', dataLunga(e.at)), testo, mk('span', 'chi', e.curator ? `${e.who}, curatore` : e.who)));
  }
}

/** Le azioni in fondo alla forma: correggere la grafia e spostare sul significato giusto, se si può. */
function azioniStoria(si: boolean) {
  const sposta = !!storia.movableId && storia.unit.meanings.length > 0;
  $('st-correggi').hidden = !storia.canCorrect;
  $('st-sposta').hidden = !sposta;
  $('st-azioni').hidden = !si || !(storia.canCorrect || sposta);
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
  $('st-err').hidden = true;
  $('st-testo').focus();
}

async function salvaGrafia() {
  const text = $<HTMLTextAreaElement>('st-testo').value.trim();
  const parola = storia.unit.allowsVariants;
  const errs = checkFor(parola, storia.unit.text, text);
  const errore = (m: string) => { $('st-err').textContent = m; $('st-err').hidden = false; };
  if (errs.length) return errore(errorMessage(errs[0], storia.unit.text, text, parola));
  const r = await api<{ approvedId: string }>(`/v1/proposals/${storia.approvedId}/correct`, { body: { text } });
  if (r.ok) { location.href = indirizzo('storia', { proposta: r.data.approvedId, ...filtriElenco() }); return; }
  const codice = (r.data as any)?.error;
  errore(codice === 'unchanged' ? 'È la stessa grafia di prima.' : codice === 'duplicate_variant' ? 'Questa grafia c\'è già per lo stesso paese.'
    : codice === 'own_proposal' ? 'È una tua proposta: la corregge un altro curatore.' : 'Non sono riuscito a salvare. Riprova.');
}

function ascoltaStoria() {
  $<HTMLAnchorElement>('torna').href = indirizzo('elenco', filtriElenco());
  $('st-correggi').addEventListener('click', () => correggiApprovata(true));
  $('st-sposta').addEventListener('click', spostaStoria);
  $('st-annulla').addEventListener('click', () => correggiApprovata(false));
  $('st-ok').addEventListener('click', salvaGrafia);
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
  if (!lingua) lingua = mie[0] ?? 'sdc';
  if (!mie.length) { fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (vista === 'elenco') $('pagina').classList.add('p-contrib');
  schede();
  await testa(me);
  if (!mie.includes(lingua)) { fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (vista === 'elenco') {
    $('v-elenco').hidden = false;
    $('altre').addEventListener('click', () => caricaElenco(false));
    await caricaElenco(true);
  } else if (vista === 'storia') {
    ascoltaStoria();
    await caricaStoria();
  } else {
    ascoltaProssima();
    await caricaMotivi();
    await carica();
  }
})();
