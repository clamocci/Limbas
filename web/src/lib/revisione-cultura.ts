// SPDX-License-Identifier: AGPL-3.0-or-later
// Revisione dei contributi di Cultura (S2): la coda di una lingua, il dettaglio, Approva (con correzioni o unendo all'autore esistente) e Rifiuta con un motivo.
// Solo createElement e textContent. Rotte e forme: docs/Da fare/2026-12-10-cultura/contratto-sezioni.md, «Curatore».
import { api, initChrome, type Me } from './traduci';
import { $, mk, bottone, nomeLingua, dataCorta, dataLunga, entra } from './staff';
import { COLORE_LINGUA, LINGUE } from './lingue';
import { ARGOMENTI, ROTTE, TIPO_TESTO, annoDa, origineTesto } from './cultura-contributi';
import { anni } from './cultura-sezioni';
import { disaccordoDelServer } from './paese-lingua.ts';
import { tastoLettura } from './ascolta';

type Riga = { text: string; translation: string };
type Omonimo = { id: string; name: string; place: string; born: number; died?: number | null; poemCount?: number; visible?: boolean };
type InCoda = { id: string; kind: string; title: string; place: string | null; submittedAt: string; mine: boolean; by: string };
type Coda = { remaining: number; items: InCoda[] };
type Dettaglio = {
  id: string; kind: string; title: string; language: { code: string; name: string }; place: string | null; when: string | null;
  topics?: { key: string; label: string }[]; verses?: Riga[]; riddles?: { question: string; italian?: string; translation?: string; answer: string; answerItalian?: string; answerTranslation?: string }[];
  author?: { id: string; name: string; place: string; born: number; bornApprox?: boolean; died?: number | null; bio?: string | null; bioBy?: string | null; isNew?: boolean; sameName?: Omonimo[] } | null;
  origin?: { kind: string; note: string | null } | null; rights?: { text?: string; free?: boolean | null; protectedUntil?: number | null } | null;
  status: string; updatedAt: string; reason?: string | null; mine: boolean; by: string; submittedAt: string; relation?: string | null; relationWord?: string | null;
  consentAt?: string | null; consentVersion?: string | null; showBio?: boolean; openReports?: number;
  note?: string | null;
  /** La registrazione di chi legge la poesia, in attesa o approvata. */
  reading?: { id: string; seconds: number; status: string; otherSpeaker: boolean; consentAt: string; consentVersion: string } | null;
};

const params = new URLSearchParams(location.search);
let lingua = params.get('lingua') ?? '';
let apertoId = params.get('id') ?? '';
let me: Me;
let occupato = false;

const fail = (m: string) => { $('errore').textContent = m; $('errore').hidden = !m; if (m) $('errore').scrollIntoView({ block: 'center' }); };
const fatto = (m: string) => { $('fatto-testo').textContent = '✓ ' + m; $('fatto').hidden = false; $('fatto').scrollIntoView({ block: 'start' }); };
const indirizzo = (extra: Record<string, string> = {}) => '/revisione/cultura/?' + new URLSearchParams({ lingua, ...extra });
const RELAZIONE: Record<string, string> = { autore: 'È l\'autore', erede: 'È un erede', permesso: 'Ha il permesso scritto degli eredi', altro: 'Un\'altra persona (poesia libera)' };

// ---- testa: lingue e schede ---------------------------------------------------------------------------
async function testa() {
  const r = await api<{ languages: { code: string; curator?: boolean; pending: number }[] }>('/v1/review/summary');
  const ordine = (c: string) => LINGUE.findIndex((l) => l.code === c);
  const mie = (r.ok ? r.data.languages.filter((l) => l.curator !== false) : me.curatorLanguages.map((code) => ({ code, pending: 0 }))).sort((a, b) => ordine(a.code) - ordine(b.code));
  if (!lingua || !mie.some((l) => l.code === lingua)) lingua = mie[0]?.code ?? '';
  const box = $('lingue');
  box.textContent = '';
  for (const l of mie) {
    const on = l.code === lingua;
    const b = bottone('chip-comune', nomeLingua(l.code), () => { location.href = '/revisione/cultura/?lingua=' + encodeURIComponent(l.code); });
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String(on));
    b.dataset.selected = String(on);
    b.style.setProperty('--chip-color', COLORE_LINGUA[l.code] ?? '#6B655C');
    box.append(b);
  }
  for (const [id, v] of [['s-prossima', ''], ['s-elenco', 'elenco'], ['s-segnalazioni', 'segnalazioni'], ['s-corso', 'corso']]) {
    const p = new URLSearchParams({ lingua });
    if (v) p.set('vista', v);
    $<HTMLAnchorElement>(id).href = '/revisione/?' + p;
  }
  $('testa').hidden = mie.length === 0;
}

// ---- la coda ------------------------------------------------------------------------------------------
async function caricaCoda() {
  $('v-dettaglio').hidden = true;
  const r = await api<Coda>(ROTTE.coda(lingua));
  if (r.status === 401) { entra(); return; }
  if (r.status === 403) { fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (!r.ok) { fail('Non riesco a leggere la coda. Riprova fra poco.'); return; }
  fail('');
  $('v-coda').hidden = false;
  $('conteggi').textContent = `${r.data.remaining} di Cultura in attesa`;
  $('coda-nota').textContent = 'Poesie, filastrocche, canti, ninne nanne e indovinelli mandati dalle persone, i più vecchi prima.';
  $('coda-vuota').hidden = r.data.items.length > 0;
  $('coda').replaceChildren(...r.data.items.map((i) => {
    const a = mk('a', '', mk('b', '', i.title), mk('span', '', [TIPO_TESTO[i.kind] ?? i.kind, i.place].filter(Boolean).join(' · ')),
      mk('span', i.mine ? 'tua' : '', i.mine ? `${i.by} (tu)` : i.by), mk('span', '', dataCorta(i.submittedAt)));
    a.href = indirizzo({ id: i.id });
    a.addEventListener('click', (e) => { e.preventDefault(); apertoId = i.id; history.pushState(null, '', a.href); void caricaDettaglio(); });
    return mk('li', '', a);
  }));
}

// ---- il dettaglio -------------------------------------------------------------------------------------
async function caricaDettaglio() {
  $('v-coda').hidden = true;
  const r = await api<{ item: Dettaglio } & Omit<Dettaglio, 'item'>>(ROTTE.dettaglio(apertoId));
  if (r.status === 401) { entra(); return; }
  if (!r.ok) { fail(r.status === 404 ? 'Questo contributo non c\'è più.' : r.status === 403 ? 'Questo contributo non è di una tua lingua.' : 'Non riesco a leggere il contributo. Riprova fra poco.'); return tornaAllaCoda(); }
  fail('');
  // il server annida il dettaglio pubblico in `item` e ci affianca ciò che serve a decidere (stato, chi, diritti, autore con gli omonimi): qui si uniscono
  const { item, ...decidere } = r.data;
  disegnaDettaglio({ ...item, ...decidere } as Dettaglio);
}

function tornaAllaCoda() {
  apertoId = '';
  history.pushState(null, '', indirizzo());
  $('v-dettaglio').hidden = true;
  void caricaCoda();
}

const riga = (nome: string, ...dd: (Node | string)[]) => mk('div', '', mk('dt', '', nome), mk('dd', '', ...dd));
const campo = (etichetta: string, el: HTMLInputElement | HTMLTextAreaElement) => mk('label', 'rc-campo', etichetta, el);
function input(valore: string, max: number) { const i = mk('input'); i.value = valore; i.maxLength = max; i.autocomplete = 'off'; return i; }
function area(valore: string, righe: number, max?: number) { const a = mk('textarea'); a.value = valore; a.rows = righe; if (max) a.maxLength = max; a.spellcheck = false; return a; }

function disegnaDettaglio(d: Dettaglio) {
  const box = $('v-dettaglio');
  const col = COLORE_LINGUA[d.language.code] ?? '#6B655C';
  box.style.setProperty('--c', col);
  const indietro = mk('a', 'link-piccolo', '← Torna alla coda');
  indietro.href = indirizzo();
  indietro.addEventListener('click', (e) => { e.preventDefault(); tornaAllaCoda(); });
  const decisa = d.status !== 'pending';
  const daTogliere = d.status === 'approved';          // già pubblicato: al curatore resta solo «Togli dal sito», con un motivo

  // --- colonna del testo
  const sx = mk('section');
  sx.setAttribute('aria-labelledby', 'rc-titolo');
  const tit = mk('h1', 'frase-it', d.title);
  tit.id = 'rc-titolo';
  tit.style.marginBottom = '12px';
  sx.append(mk('div', 'occhiello', `Cultura · ${TIPO_TESTO[d.kind] ?? d.kind} · ${d.language.name}${d.place ? ` · ${d.place}` : ''}`), tit);
  const testo = mk('div', 'rc-testo');
  if (d.riddles?.length) for (const r of d.riddles) testo.append(mk('p', '', mk('i', '', r.question), mk('span', '', r.italian ?? r.translation ?? '')), mk('p', '', mk('i', '', r.answer), mk('span', '', r.answerItalian ?? r.answerTranslation ?? '')));
  else for (const v of d.verses ?? []) testo.append(mk('p', '', mk('i', '', v.text), mk('span', '', v.translation)));
  sx.append(testo);
  const dati = mk('dl', 'rc-dati');
  if (d.note) { const n = riga('Note', d.note); n.querySelector('dd')!.style.whiteSpace = 'pre-line'; dati.append(n); }
  if (d.when) dati.append(riga('Quando si diceva', d.when));
  if (d.topics?.length) dati.append(riga('Argomenti', d.topics.map((t) => t.label).join(', ')));
  dati.append(riga('Inserito da', d.mine ? `${d.by} (tu)` : d.by, ...(d.relation ? [` · ${RELAZIONE[d.relation] ?? d.relation}${d.relation === 'erede' && d.relationWord ? `, ${d.relationWord}` : ''}`] : []),
    mk('small', '', ` · mandato il ${dataLunga(d.submittedAt)}`)));
  if (d.origin) dati.append(riga('Da dove viene', origineTesto(d.origin.kind, d.origin.note)));
  if (d.rights?.text) dati.append(riga('I diritti', d.rights.text));
  if (d.consentAt) dati.append(riga('Consenso', `CC BY-SA 4.0 e nome dell'autore, dato il ${dataLunga(d.consentAt)}${d.consentVersion ? ` (testo ${d.consentVersion})` : ''}.`));
  if (d.openReports) dati.append(riga('Segnalazioni', `${d.openReports} ${d.openReports === 1 ? 'aperta' : 'aperte'}.`));
  if (decisa) dati.append(riga('Stato', d.status === 'approved' ? 'Già pubblicato.' : d.status === 'rejected' || d.status === 'removed' ? `Non pubblicato${d.reason ? `: ${d.reason}` : ''}.` : 'Ritirato da chi l\'ha mandato.'));
  sx.append(dati);

  // --- la registrazione: si ascolta qui; se la poesia è in attesa si decide insieme al testo
  const lett = d.reading ?? null;
  let esitoLettura: boolean | null = null;
  const motivoLettura = area('', 2, 500);
  motivoLettura.id = 'rc-motivo-lettura';
  const boxMotivoLettura = campo('Perché non si pubblica la registrazione (lo legge chi l\'ha mandata)', motivoLettura);
  boxMotivoLettura.hidden = true;
  const errLettura = mk('p', 'errore');
  errLettura.setAttribute('role', 'alert');
  errLettura.hidden = true;
  const dettoLettura = (t: string) => { errLettura.textContent = t; errLettura.hidden = !t; if (t) errLettura.scrollIntoView({ block: 'center' }); };
  if (lett) {
    const blocco = mk('div', 'riquadro rc-lettura');
    blocco.style.marginTop = '22px';
    blocco.setAttribute('role', 'group');
    blocco.setAttribute('aria-label', 'La registrazione');
    blocco.append(mk('span', 'etichetta', 'La registrazione'), mk('p', '', tastoLettura(lett.id, lett.seconds)),
      mk('p', 'piccolo', `${lett.otherSpeaker ? 'La legge un\'altra persona: chi l\'ha mandata dichiara che è d\'accordo e ha almeno 18 anni.' : 'La legge chi l\'ha mandata, che dichiara di avere almeno 18 anni.'} Consenso dato il ${dataLunga(lett.consentAt)} (testo ${lett.consentVersion}).`));
    if (d.status === 'pending' && !d.mine) {
      const scelte = mk('div', 'rc-unisci');
      scelte.setAttribute('role', 'radiogroup');
      scelte.setAttribute('aria-label', 'Pubblicare la registrazione?');
      for (const [v, t] of [['si', 'Va bene: pubblicala con la poesia'], ['no', 'Non pubblicarla: la poesia esce senza']] as const) {
        const r = mk('input');
        r.type = 'radio'; r.name = 'lettura'; r.value = v;
        r.addEventListener('change', () => { esitoLettura = v === 'si'; boxMotivoLettura.hidden = esitoLettura; dettoLettura(''); });
        scelte.append(mk('label', '', r, t));
      }
      blocco.append(scelte, boxMotivoLettura, errLettura);
    }
    if (d.status === 'approved' && lett.status === 'approved') {
      const perche = area('', 2, 500);
      const conferma = mk('div', 'pannello');
      conferma.hidden = true;
      const si = bottone('btn btn-vuoto btn-rifiuta', 'Togli la registrazione', async () => {
        const r = await api(`/v1/culture/readings/${lett.id}/remove`, { method: 'POST', body: { reason: perche.value.trim() } });
        if (r.ok) { await caricaDettaglio(); fatto('La registrazione non si ascolta più. Il motivo arriva a chi l\'ha mandata.'); }
        else dettoLettura('Non sono riuscito a toglierla: forse è già stata tolta.');
      });
      si.disabled = true;
      perche.addEventListener('input', () => { si.disabled = !perche.value.trim(); });
      conferma.append(campo('Perché la togli (lo legge chi l\'ha mandata)', perche), mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', () => { conferma.hidden = true; }), si));
      blocco.append(bottone('btn btn-vuoto btn-rifiuta', 'Togli la registrazione…', () => { conferma.hidden = !conferma.hidden; }), conferma, errLettura);
    }
    sx.append(blocco);
  }

  // --- l'autore, con gli omonimi per decidere un'unione
  let unisciA = '';
  let nomeCampi: Record<string, HTMLInputElement | HTMLTextAreaElement> = {};
  const a = d.author;
  if (a) {
    const blocco = mk('div', 'riquadro');
    blocco.style.marginTop = '22px';
    blocco.append(mk('span', 'etichetta', 'L\'autore'), mk('b', '', a.name), ` · ${a.place} · ${anni(a.born, a.died, a.bornApprox)}`);
    blocco.append(mk('p', 'piccolo', a.isNew ? 'Autore nuovo: nessuna sua poesia è ancora pubblicata.' : 'Ha già poesie pubblicate.'));
    if (a.bio) blocco.append(mk('p', '', a.bio), mk('p', 'piccolo', d.showBio ? 'Chi l\'ha inserita ha dato il permesso di mostrarlo. Lo leggi tu: togli notizie su persone vive e indirizzi.' : 'Chi l\'ha inserita non ha dato il permesso di mostrarlo: non esce.'));
    const uguali = (a.sameName ?? []).filter((o) => o.id !== a.id);
    if (uguali.length && !decisa) {
      blocco.append(mk('p', 'piccolo', `Altri autori con lo stesso nome (${uguali.length}). È la stessa persona? Allora uniscila: la poesia va sotto di lui.`));
      const lista = mk('div', 'rc-unisci');
      lista.setAttribute('role', 'radiogroup');
      lista.setAttribute('aria-label', 'Unisci all\'autore');
      const scelte: [string, string, boolean][] = [['', 'No, è un\'altra persona: resta un autore a parte', true], ...uguali.map((o): [string, string, boolean] => [o.id, `${o.name} · ${o.place} · ${anni(o.born, o.died)} · ${o.poemCount ?? 0} ${o.poemCount === 1 ? 'poesia' : 'poesie'}${o.visible === false ? ' (non ancora pubblico)' : ''}`, o.visible !== false])];
      for (const [id, t, ammessa] of scelte) {
        const r = mk('input');
        r.type = 'radio'; r.name = 'unisci'; r.value = id; r.checked = id === ''; r.disabled = !ammessa;
        r.addEventListener('change', () => { unisciA = id; approva.textContent = id ? 'Approva e unisci' : 'Approva'; });
        lista.append(mk('label', '', r, t));
      }
      blocco.append(lista);
    }
    sx.append(blocco);
  }

  // --- colonna delle decisioni
  const dx = mk('section');
  dx.setAttribute('aria-label', 'Decisione');
  const approva = mk('button', 'btn btn-pieno', 'Approva');
  approva.type = 'button';
  const correggi = bottone('btn btn-vuoto', 'Correggi e approva', () => { errPaese.hidden = true; errPaese.textContent = ''; pannelloCorr.hidden = !pannelloCorr.hidden; correggi.setAttribute('aria-expanded', String(!pannelloCorr.hidden)); });
  correggi.setAttribute('aria-expanded', 'false');
  const rifiuta = bottone('btn btn-vuoto btn-rifiuta', daTogliere ? 'Togli dal sito' : 'Rifiuta', () => { pannelloRif.hidden = !pannelloRif.hidden; rifiuta.setAttribute('aria-expanded', String(!pannelloRif.hidden)); if (!pannelloRif.hidden) motivo.focus(); });
  rifiuta.setAttribute('aria-expanded', 'false');
  const decisioni = mk('div', 'decisioni', approva, correggi, rifiuta);
  decisioni.hidden = decisa && !daTogliere;
  if (daTogliere) { approva.hidden = true; correggi.hidden = true; }
  if (d.mine) dx.append(mk('p', 'avviso', mk('b', '', 'È un tuo contributo. '), 'Lo decide un altro curatore.'));
  if (d.mine) for (const b of [approva, correggi, rifiuta]) b.disabled = true;

  // correzioni: solo ciò che il curatore cambia viene mandato
  const pannelloCorr = mk('div', 'pannello');
  pannelloCorr.hidden = true;
  const titolo = input(d.title, 120);
  const paese = input(d.place ?? '', 120);
  const errPaese = mk('p', 'errore');
  errPaese.setAttribute('role', 'alert');
  errPaese.id = 'rc-err-paese';
  errPaese.hidden = true;
  paese.addEventListener('input', () => { errPaese.hidden = true; paese.removeAttribute('aria-invalid'); });
  const argomenti = mk('div', 'rc-argomenti');
  for (const [k, n] of ARGOMENTI) {
    const c = mk('input');
    c.type = 'checkbox'; c.value = k; c.checked = !!d.topics?.some((t) => t.key === k);
    argomenti.append(mk('label', '', c, n));
  }
  const note = area(d.note ?? '', 4, 2000);
  pannelloCorr.append(mk('p', 'piccolo', 'Cambia solo quello che non va. Il resto resta com\'era.'), campo('Titolo', titolo), campo('Paese', paese), errPaese, campo('Note (lascia vuoto per toglierle)', note));
  if (!d.riddles?.length) {
    pannelloCorr.append(mk('span', 'rc-campo', 'Argomenti (da uno a tre)'), argomenti);
  }
  if (a?.isNew) {      // un autore già pubblico non si corregge da qui (422 author_not_editable): per lui c'è l'unione
    nomeCampi = { name: input(a.name, 120), place: input(a.place, 120), born: input(String(a.born), 4), died: input(a.died ? String(a.died) : '', 4), bio: area(a.bio ?? '', 3, 400) };
    pannelloCorr.append(campo('Nome dell\'autore', nomeCampi.name as HTMLInputElement), campo('Paese dell\'autore', nomeCampi.place as HTMLInputElement),
      campo('Nato nel', nomeCampi.born as HTMLInputElement), campo('Morto nel', nomeCampi.died as HTMLInputElement), campo('Chi era (lascia vuoto per toglierlo)', nomeCampi.bio as HTMLTextAreaElement));
  }
  const errCorr = mk('p', 'errore');
  errCorr.setAttribute('role', 'alert');
  errCorr.hidden = true;
  pannelloCorr.append(errCorr);
  const okCorr = mk('button', 'btn btn-pieno', 'Approva con le correzioni');
  okCorr.type = 'button';
  pannelloCorr.append(mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', () => { pannelloCorr.hidden = true; errPaese.hidden = true; errPaese.textContent = ''; paese.removeAttribute('aria-invalid'); }), okCorr));

  const correzioni = () => {
    const c: Record<string, unknown> = {};
    if (titolo.value.trim() !== d.title) c.title = titolo.value.trim();
    if (paese.value.trim() !== (d.place ?? '')) c.place = paese.value.trim();
    if (note.value.trim() !== (d.note ?? '')) c.note = note.value.trim();
    const arg = [...argomenti.querySelectorAll<HTMLInputElement>('input:checked')].map((i) => i.value);
    if (!d.riddles?.length && arg.join() !== (d.topics ?? []).map((t) => t.key).join()) c.topics = arg;
    if (a?.isNew) {
      const x: Record<string, unknown> = {};
      const v = (k: string) => (nomeCampi[k] as HTMLInputElement).value.trim();
      if (v('name') !== a.name) x.name = v('name');
      if (v('place') !== a.place) x.place = v('place');
      if (v('born') !== String(a.born)) x.born = annoDa(v('born'));
      if (v('died') !== (a.died ? String(a.died) : '')) x.died = annoDa(v('died'));
      if (v('bio') !== (a.bio ?? '')) x.bio = v('bio');
      if (Object.keys(x).length) c.author = x;
    }
    return c;
  };

  // rifiuto: il motivo è obbligatorio e arriva a chi ha inserito parola per parola
  const pannelloRif = mk('div', 'pannello');
  pannelloRif.hidden = true;
  const motivo = mk('textarea', 'campo-motivo');
  motivo.id = 'rc-motivo'; motivo.maxLength = 500; motivo.placeholder = 'Scrivi il motivo con parole gentili…';
  const okRif = mk('button', 'btn btn-pieno', daTogliere ? 'Togli dal sito' : 'Rifiuta');
  okRif.type = 'button';
  okRif.disabled = true;
  motivo.addEventListener('input', () => { okRif.disabled = !motivo.value.trim(); });
  pannelloRif.append(mk('label', 'etichetta', 'Perché non si può pubblicare'), mk('p', 'chi-legge', 'Lo legge chi l\'ha mandato, parola per parola.'), motivo,
    mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', () => { pannelloRif.hidden = true; }), okRif));
  (pannelloRif.firstChild as HTMLLabelElement).setAttribute('for', 'rc-motivo');

  async function decidi(percorso: string, corpo: unknown, messaggio: string) {
    if (occupato) return;
    occupato = true;
    try {
      const r = await api(percorso, { method: 'POST', body: corpo });
      if (r.ok) { fail(''); tornaAllaCoda(); fatto(messaggio); return; }
      const e = r.data?.error;
      if (e === 'own_contribution') fail('È un tuo contributo: lo decide un altro curatore.');
      else if (e === 'contribution_changed') { await caricaDettaglio(); fail('Il contributo è cambiato mentre lo leggevi: rileggilo e decidi di nuovo.'); }
      else if (e === 'reading_undecided') dettoLettura('Ascolta la registrazione e scegli se pubblicarla.');
      else if (e === 'reading_changed') { await caricaDettaglio(); fail('La registrazione è cambiata mentre la guardavi: ricontrolla e decidi di nuovo.'); }
      else if (e === 'reason_required') dettoLettura('Scrivi perché non pubblichi la registrazione.');
      else if (e === 'already_decided') { fail('Qualcun altro ha già deciso su questo contributo.'); tornaAllaCoda(); }
      else if (e === 'author_exists') { errCorr.textContent = 'Con queste correzioni l\'autore coincide con uno già pubblicato: scegli di unire la poesia a lui, senza cambiare nome, paese e anno.'; errCorr.hidden = false; fail('Controlla le correzioni.'); }
      else if (e === 'author_not_editable') { errCorr.textContent = 'L\'autore è già pubblico: non si corregge da qui. Se è un doppione, unisci la poesia all\'autore giusto.'; errCorr.hidden = false; fail('Controlla le correzioni.'); }
      else if (e === 'not_approved' || e === 'not_a_contribution') fail('Questo contributo non si può togliere.');
      else if (e === 'rights_required') fail('I diritti non tornano: chi l\'ha inserita non può dichiararsi «un\'altra persona» per un autore ancora protetto.');
      else if (e === 'place_language_mismatch') { errPaese.textContent = disaccordoDelServer(r.data) ?? 'Il paese non corrisponde alla lingua.'; errPaese.hidden = false; paese.setAttribute('aria-invalid', 'true'); pannelloCorr.hidden = false; fail('Controlla le correzioni.'); }
      else if (r.status === 422) fail('Le correzioni non vanno bene: controlla i testi (niente < > { } & ") e gli anni.');
      else if (r.status === 403) fail('Questo contributo non è di una tua lingua.');
      else fail('Non sono riuscito a salvare. Riprova.');
    } finally { occupato = false; }
  }
  /** Approva, con ciò che il curatore ha cambiato e la sua scelta sulla registrazione (senza scelta non si manda niente). */
  function approvaCon(extra: Record<string, unknown>, messaggio: string) {
    const c: Record<string, unknown> = { ...extra, ...(unisciA ? { mergeInto: unisciA } : {}), updatedAt: d.updatedAt };
    if (lett && d.status === 'pending') {
      if (esitoLettura === null) return dettoLettura('Ascolta la registrazione e scegli se pubblicarla.');
      if (!esitoLettura && !motivoLettura.value.trim()) { motivoLettura.focus(); return dettoLettura('Scrivi perché non pubblichi la registrazione.'); }
      Object.assign(c, { readingId: lett.id, readingApproved: esitoLettura, ...(esitoLettura ? {} : { readingReason: motivoLettura.value.trim() }) });
    }
    void decidi(ROTTE.approva(d.id), c, messaggio);
  }
  approva.addEventListener('click', () => approvaCon({}, `Pubblicato «${d.title}».`));
  okCorr.addEventListener('click', () => { errCorr.hidden = true; approvaCon(correzioni(), `Pubblicato «${d.title}», con le tue correzioni.`); });
  okRif.addEventListener('click', () => void decidi(daTogliere ? ROTTE.togli(d.id) : ROTTE.rifiuta(d.id), { reason: motivo.value.trim() },
    daTogliere ? `«${d.title}» non è più sul sito. Il motivo arriva a chi l'ha mandato.` : `Non accettato «${d.title}». Il motivo arriva a chi l'ha mandato.`));

  dx.append(decisioni, pannelloCorr, pannelloRif);
  box.replaceChildren(indietro, mk('div', 'griglia', sx, dx));
  box.hidden = false;
}

// ---- avvio ---------------------------------------------------------------------------------------------
async function avvia() {
  const io = await initChrome();
  if (!io?.profileComplete) { entra(); return; }
  me = io;
  if (!me.curatorLanguages.length && me.isAdmin) { location.replace('/revisione/?vista=segnalazioni'); return; }
  if (!me.curatorLanguages.length) { fail('Questa pagina è per i curatori di una lingua.'); return; }
  await testa();
  if (apertoId) await caricaDettaglio(); else await caricaCoda();
  window.addEventListener('popstate', () => { const p = new URLSearchParams(location.search); apertoId = p.get('id') ?? ''; if (apertoId) void caricaDettaglio(); else void caricaCoda(); });
}
void avvia();
