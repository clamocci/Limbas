// SPDX-License-Identifier: AGPL-3.0-or-later
// I moduli di «Cultura» (S2): poesia, filastrocca/canto/ninna nanna, indovinello. Righe piatte come «Aggiungi un proverbio»; solo createElement e textContent.
// Le regole stanno in cultura-contributi.ts (con le prove); qui c'è solo il disegno, la bozza e l'invio.
import { api, initChrome } from './traduci';
import { contaModulo } from './metriche';
import { $, mk } from './staff';
import { errore, spegniModulo } from './modulo';
import { campoComune, disaccordo, paeseELingua } from './comuni';
import { tastoLettura } from './ascolta';
import { LETTURA_NON_VA, MAX_SECONDI_LETTURA, VERSIONE_CONSENSO_LETTURA, registratore } from './registra';
import { LINGUE } from './lingue';
import {
  ARGOMENTI, CHI_ERA_MAX, NOTA_ORIGINE_MAX, NOTE_MAX, PAROLA_EREDE_MAX, QUANDO_MAX, RELAZIONI, ROTTE, TITOLO_MAX, annoDa, controllaContributo, costruisciRichiesta, dirittiDi,
  leggiErroreServer, relazioniAmmesse, titoloDa, type DatiContributo, type Errori, type Origine, type Relazione, type Tipo,
} from './cultura-contributi';

type PaginaModulo = 'poesia' | 'filastrocca' | 'indovinello';
type Valori = Record<string, string | string[]>;
type Omonimo = { id: string; name: string; place: string; born: number; bornApprox?: boolean; died?: number | null; poemCount?: number; samePlace?: boolean };

const annoCorrente = () => new Date().getFullYear();
const piega = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').replace(/’/g, '\'').trim().replace(/\s+/g, ' ').toLowerCase();

// ---- piccoli mattoni -----------------------------------------------------------------------------------------
function el<K extends keyof HTMLElementTagNameMap>(tag: K, attr: Record<string, string> = {}, ...figli: (Node | string)[]) {
  const e = mk(tag, '', ...figli);
  for (const [k, v] of Object.entries(attr)) e.setAttribute(k, v);
  return e;
}
const errEl = (id: string) => el('p', { class: 'errore', id: `err-${id}`, role: 'alert', hidden: '' });
const notaEl = (id: string, testo: string) => el('p', { class: 'nota', id: `nota-${id}` }, testo);
const descr = (c: HTMLElement, id: string, nota = true) => c.setAttribute('aria-describedby', `${nota ? `nota-${id} ` : ''}err-${id}`.trim());

/** Una riga del modulo: l'etichetta a sinistra, il campo a destra, l'errore e la nota sotto. `gruppo` per radio e spunte (l'etichetta non punta a un solo campo). */
function riga(id: string, testo: string, o: { facoltativo?: boolean; gruppo?: boolean; nota?: string; senzaErrore?: boolean } = {}, ...ctl: Node[]) {
  const sigla = o.facoltativo ? [' ', el('i', {}, 'facoltativo')] : [];
  const et = o.gruppo ? el('div', { class: 'et', id: `et-${id}` }, testo, ...sigla) : el('label', { class: 'et', for: id }, testo, ...sigla);
  const box = el('div', { class: 'ctl' }, ...ctl);
  if (!o.senzaErrore) box.append(errEl(id));
  if (o.nota) box.append(notaEl(id, o.nota));
  const r = el('div', { class: 'riga', id: `riga-${id}` }, et, box);
  if (o.gruppo) { r.setAttribute('role', 'group'); r.setAttribute('aria-labelledby', `et-${id}`); }
  return { riga: r, ctl: box };
}

function chips(nome: string, voci: [valore: string, testo: string, colore?: string][], tipo: 'radio' | 'checkbox' = 'radio') {
  const box = el('div', { class: 'chips' });
  for (const [v, t, c] of voci) {
    const i = el('input', { type: tipo, name: nome, value: v });
    const l = el('label', { class: 'chip' }, i, el('span', {}, t));
    l.style.setProperty('--c', c ?? '#3A362F');
    box.append(l);
  }
  return box;
}

/** Una scelta a righe (radio o spunte) con una riga piccola sotto ogni voce. */
function scelte(nome: string, voci: { valore: string; testo: string; sotto?: string; id?: string }[], tipo: 'radio' | 'checkbox' = 'radio') {
  const box = el('div', { class: 'sig' });
  if (tipo === 'radio') box.setAttribute('role', 'radiogroup');
  for (const v of voci) {
    const i = el('input', { type: tipo, name: nome, value: v.valore });
    if (v.id) i.id = v.id;
    box.append(el('label', {}, i, el('span', {}, v.testo, ...(v.sotto ? [el('small', {}, v.sotto)] : []))));
  }
  return box;
}

const area = (id: string, righe: number, segnaposto: string, max?: number) => {
  const a = el('textarea', { class: 'area-t', id, rows: String(righe), placeholder: segnaposto, spellcheck: 'false' });
  if (max) a.setAttribute('maxlength', String(max));
  return a;
};
const testoCampo = (id: string, max: number, segnaposto = '', extra: Record<string, string> = {}) =>
  el('input', { class: 'riga-t', id, maxlength: String(max), autocomplete: 'off', placeholder: segnaposto, ...extra });

const scelto = (nome: string) => document.querySelector<HTMLInputElement>(`input[name="${nome}"]:checked`)?.value ?? '';
const val = (id: string) => ($(id) as HTMLInputElement | HTMLTextAreaElement).value.trim();

// ---- il modulo ----------------------------------------------------------------------------------------------
export async function montaModulo(pagina: PaginaModulo) {
  const params = new URLSearchParams(location.search);
  let modifica = params.get('modifica') ?? '';
  const campi = $('campi');
  const poesia = pagina === 'poesia';
  const indovinello = pagina === 'indovinello';

  // --- tipo (solo filastrocche), titolo, paese, lingua
  const rTipo = pagina === 'filastrocca'
    ? riga('tipo', 'Cos\'è', { gruppo: true, senzaErrore: true, nota: 'Una filastrocca si dice o si recita; un canto si canta; una ninna nanna si canta per far dormire i bambini.' },
      chips('tipo', [['filastrocca', 'Filastrocca'], ['canto', 'Canto'], ['ninna-nanna', 'Ninna nanna']]))
    : null;
  if (rTipo) (rTipo.riga.querySelector('input[value="filastrocca"]') as HTMLInputElement).checked = true;
  /** In modifica il bottone resta «Salva le modifiche»; altrimenti dice cosa si aggiunge. */
  function nomeBottone() {
    if (modifica || !rTipo) return;
    const t = scelto('tipo');
    $('manda').textContent = t === 'canto' ? 'Aggiungi il canto' : t === 'ninna-nanna' ? 'Aggiungi la ninna nanna' : 'Aggiungi la filastrocca';
  }
  rTipo?.riga.addEventListener('change', nomeBottone);

  const rTitolo = riga('titolo', 'Titolo', { facoltativo: true, nota: indovinello ? 'Se non lo scrivi, mettiamo la domanda.' : 'Se non ha un titolo, mettiamo il primo verso.' }, testoCampo('titolo', TITOLO_MAX, 'Il titolo'));
  descr(rTitolo.ctl.querySelector('input')!, 'titolo');

  const inPaese = el('input', { id: 'paese', role: 'combobox', 'aria-expanded': 'false', 'aria-controls': 'lista-paesi', 'aria-autocomplete': 'list', 'aria-describedby': 'nota-paese err-paese', autocomplete: 'off', spellcheck: 'false', maxlength: '80', placeholder: 'Cerca il comune' });
  const rPaese = riga('paese', 'Paese', { facoltativo: true, senzaErrore: true },
    el('div', { class: 'cerca', id: 'cerca-paese' }, inPaese),
    el('ul', { class: 'cerca-lista', id: 'lista-paesi', role: 'listbox', 'aria-label': 'Comuni', hidden: '' }),
    errEl('paese'),
    notaEl('paese', poesia ? 'Il paese della poesia: di solito quello dell\'autore. Scegli dall\'elenco dei comuni.' : 'Dove si diceva così. Scegli dall\'elenco dei comuni.'));

  const rLingua = riga('lingua', 'Lingua', { gruppo: true, nota: 'Scegli la lingua. Se scegli prima il paese, te la proponiamo noi.' }, chips('lingua', LINGUE.map((l) => [l.code, l.nome, l.colore])));
  rLingua.ctl.querySelector('.nota')!.setAttribute('aria-live', 'polite');

  // --- il testo e la traduzione
  const rTesto = riga('testo', poesia ? 'La poesia' : indovinello ? 'La domanda' : 'Il testo',
    { nota: poesia ? 'Un verso per riga. Scrivila come è scritta sul quaderno, anche se non segue l\'ortografia di oggi.' : indovinello ? 'Come lo dicevano a casa tua: non serve l\'ortografia ufficiale.' : 'Un verso per riga. Scrivilo come lo dici tu: non serve l\'ortografia ufficiale.' },
    area('testo', indovinello ? 2 : 8, indovinello ? 'La domanda' : 'Un verso per riga'));
  descr(rTesto.ctl.querySelector('textarea')!, 'testo');
  const rTraduzione = riga('traduzione', indovinello ? 'La domanda in italiano' : 'In italiano',
    { nota: indovinello ? 'La domanda, in italiano.' : 'Una riga in italiano per ogni riga del testo. La traduzione ci vuole sempre: serve a chi non conosce la lingua.' },
    area('traduzione', indovinello ? 2 : 8, indovinello ? 'La domanda, in italiano' : 'Un verso per riga, come il testo'));
  descr(rTraduzione.ctl.querySelector('textarea')!, 'traduzione');
  const rRisposta = indovinello
    ? [riga('risposta', 'La risposta', {}, testoCampo('risposta', 120, 'La risposta, come si dice')),
       riga('risposta-traduzione', 'La risposta in italiano', {}, testoCampo('risposta-traduzione', 120, 'La risposta, in italiano'))]
    : [];
  for (const r of rRisposta) descr(r.ctl.querySelector('input')!, r.riga.id.replace('riga-', ''), false);

  const rNote = riga('note', 'Note', { facoltativo: true, nota: `Spiegazioni per chi legge: parole antiche, un fatto a cui si fa riferimento, quando è stata scritta. Al massimo ${NOTE_MAX} caratteri.` }, area('note', 4, '', NOTE_MAX));
  descr(rNote.ctl.querySelector('textarea')!, 'note');

  const rQuando = pagina === 'filastrocca'
    ? riga('quando', 'Quando si diceva', { facoltativo: true, nota: 'Una festa, un gioco, per far dormire i bambini… Al massimo 80 caratteri.' }, area('quando', 2, '', QUANDO_MAX))
    : null;
  if (rQuando) descr(rQuando.ctl.querySelector('textarea')!, 'quando');

  const rArgomenti = indovinello ? null
    : riga('argomenti', 'Di cosa parla', { gruppo: true, nota: 'Da uno a tre. Serve a chi cerca: scegli quelli che le somigliano. Il curatore può correggerli.' },
      chips('argomenti', ARGOMENTI.map(([k, n]) => [k, n]), 'checkbox'));

  // --- da dove viene (le stesse quattro risposte per tutti, con parole adatte a ciò che si inserisce)
  const cosa = poesia ? 'la poesia' : indovinello ? 'l\'indovinello' : 'il testo';
  const nota = el('div', { id: 'origine-nota-box', hidden: '' }, el('label', { class: 'et-p', for: 'origine-nota' }, 'Dove è stampata'), testoCampo('origine-nota', NOTA_ORIGINE_MAX, 'Il libro, il giornale o il sito, e l\'anno'), errEl('origine-nota'),
    el('p', { class: 'nota' }, 'Una cosa stampata si può mettere solo se è libera o se hai il permesso scritto: lo controlla il curatore.'));
  const rOrigine = riga('origine', 'Da dove viene', { gruppo: true }, scelte('origine', [
    { valore: 'quaderno', testo: 'Un quaderno o un manoscritto di famiglia', sotto: poesia ? 'Scritta a mano dall\'autore, mai stampata.' : 'Scritto a mano, mai stampato.' },
    { valore: 'foglio', testo: 'Un foglio sciolto, una lettera, un biglietto' },
    { valore: 'stampata', testo: 'Stampato o su un sito', sotto: 'Su un libro, un giornale, un opuscolo, il foglio di una festa, una pagina web.' },
    { valore: 'orale', testo: 'A voce, non è mai stato scritto', sotto: `Lo scrivi tu come te lo ricordi o come te l'hanno detto: ${cosa} è di chi la racconta.` }]), nota);
  const mostraNota = () => { $('origine-nota-box').hidden = scelto('origine') !== 'stampata'; };
  rOrigine.riga.querySelectorAll('input[name=origine]').forEach((r) => r.addEventListener('change', mostraNota));

  // --- l'autore (solo poesie)
  let rAutore: ReturnType<typeof riga> | null = null;
  let rChiEra: ReturnType<typeof riga> | null = null;
  let rRelazione: ReturnType<typeof riga> | null = null;
  const gia = el('div', { class: 'gia', id: 'gia', role: 'group', 'aria-labelledby': 'gia-t', hidden: '' });
  const circa = el('input', { type: 'checkbox', id: 'autore-circa' });
  const diritti = el('div', { id: 'diritti', hidden: '' },
    el('p', { class: 'diritti-t' }, 'Una poesia è di chi l\'ha scritta e, dopo di lui, dei suoi eredi, fino a ', el('b', {}, '70 anni dalla morte'), '. Per metterla qui ci serve il loro sì.'),
    el('p', { class: 'calcolo', id: 'calcolo', role: 'status' }));
  const parola = el('div', { id: 'parola-box', hidden: '' }, el('label', { class: 'et-p', for: 'parola' }, 'Chi sei per lui ', el('i', {}, 'facoltativo')), testoCampo('parola', PAROLA_EREDE_MAX, 'nipote, figlia…'));
  const inPaeseAutore = el('input', { id: 'autore-paese', role: 'combobox', 'aria-expanded': 'false', 'aria-controls': 'lista-paese-autore', 'aria-autocomplete': 'list', autocomplete: 'off', spellcheck: 'false', maxlength: '120', placeholder: 'Cerca il comune' });
  const listaPaeseAutore = el('ul', { class: 'cerca-lista', id: 'lista-paese-autore', role: 'listbox', 'aria-label': 'Comuni per il paese dell\'autore', hidden: '' });
  if (poesia) {
    const quattro = el('div', { class: 'libro autore', role: 'group', 'aria-label': 'L\'autore' },
      el('label', {}, 'Nome e cognome', testoCampo('autore-nome', 120)),
      // il paese dell'autore si cerca fra i comuni; chi è di fuori Sardegna lo scrive per intero
      el('div', { class: 'paese-autore' }, el('label', { for: 'autore-paese' }, 'Paese'), el('div', { class: 'cerca' }, inPaeseAutore), listaPaeseAutore),
      el('label', {}, 'Nato nel', testoCampo('autore-nato', 4, '', { inputmode: 'numeric' })), el('label', {}, 'Morto nel', testoCampo('autore-morto', 4, '', { inputmode: 'numeric' })));
    ['autore-nome', 'autore-paese', 'autore-nato', 'autore-morto'].forEach((campo, i) => quattro.querySelectorAll('input')[i].setAttribute('aria-describedby', `err-${campo}`));
    gia.append(el('b', { id: 'gia-t' }, 'C\'è già un autore così'));
    rAutore = riga('autore', 'L\'autore', { gruppo: true, senzaErrore: true }, quattro,
      errEl('autore-nome'), errEl('autore-paese'), errEl('autore-nato'), errEl('autore-morto'), gia,
      notaEl('autore', 'Autori con lo stesso nome si distinguono dal paese e dall\'anno di nascita, per questo servono. Il paese sceglilo dall\'elenco; se è fuori dalla Sardegna scrivilo per intero. Se non sai l\'anno preciso scrivi quello più vicino e spunta «circa». Se l\'autore è vivo, lascia vuoto «Morto nel».'),
      el('label', { class: 'circa' }, circa, ' Anno di nascita circa'));
    rChiEra = riga('chi-era', 'Chi era', { facoltativo: true, nota: `Due o tre righe, al massimo ${CHI_ERA_MAX} caratteri: cosa faceva, quando scriveva. Niente indirizzi né notizie su persone vive: lo legge il curatore.` }, area('chi-era', 3, '', CHI_ERA_MAX));
    descr(rChiEra.ctl.querySelector('textarea')!, 'chi-era');
    rRelazione = riga('relazione', 'Tu chi sei per l\'autore', { gruppo: true },
      scelte('relazione', RELAZIONI.map((r) => ({ valore: r.valore, testo: r.testo, sotto: r.sotto || undefined, id: `rel-${r.valore}` }))), parola, diritti);
    for (const r of RELAZIONI) rRelazione.riga.querySelector(`#rel-${r.valore}`)!.closest('label')!.id = `lab-${r.valore}`;
  }

  // --- consenso
  const rConsenso = riga('consenso', 'Pubblicazione', { gruppo: true },
    scelte('consenso', [{ valore: 'cc', testo: `Può essere pubblicat${indovinello ? 'o' : 'a'} su Limbas con la licenza CC BY-SA 4.0`, sotto: 'Chiunque potrà leggerla, copiarla e riusarla, citando sempre chi l\'ha scritta. È la licenza di tutti i testi di Limbas.', id: 'consenso' }], 'checkbox'),
    ...(poesia ? [scelte('nome-autore', [{ valore: 'si', testo: 'Il nome dell\'autore compare con la poesia', id: 'nome-autore' }], 'checkbox'), errEl('nome-autore')] : []));

  const righeLettura = [...(document.getElementById('righe-lettura')?.children ?? [])] as HTMLElement[];
  const inOrdine = (...gruppo: ({ riga: HTMLElement } | null)[]) => gruppo.filter((r) => r !== null).map((r) => r!.riga);
  campi.replaceChildren(...inOrdine(rTipo, rTitolo, rPaese, rLingua, rTesto, rTraduzione, ...rRisposta, rNote), ...righeLettura,
    ...inOrdine(rAutore, rChiEra, rRelazione, rQuando, rArgomenti, rOrigine, rConsenso));
  const lettura = righeLettura.length ? registratore(() => { if (document.getElementById('err-voce')) errore('err-voce', ''); }, MAX_SECONDI_LETTURA) : null;

  // ---- il paese e la lingua
  const radioLingua = [...document.querySelectorAll<HTMLInputElement>('input[name=lingua]')];
  /** Il testo dell'errore e `aria-invalid` vanno e vengono insieme. */
  const segnaCampo = (campo: string, testo: string) => {
    errore(`err-${campo}`, testo);
    const c = campo === 'paese' ? inPaese : document.getElementById(campo) ?? document.querySelector<HTMLElement>(`#riga-${campo} input`);
    if (testo) c?.setAttribute('aria-invalid', 'true'); else c?.removeAttribute('aria-invalid');
  };
  const campoPaese = campoComune({
    input: inPaese as HTMLInputElement, lista: $('lista-paesi'),
    cambiato: () => { segnaCampo('paese', ''); linguaDelPaese.proponi(); },
    guasto: (t) => segnaCampo('paese', t),
  });
  const linguaDelPaese = paeseELingua({
    radio: radioLingua,
    scritto: () => campoPaese.scritto(),
    nota: (t) => { $('nota-lingua').textContent = t; },
    errore: (t) => segnaCampo('lingua', t),
    senzaPaese: 'Scegli la lingua. Se scegli prima il paese, te la proponiamo noi.',
  });

  // ---- i diritti e la domanda «tu chi sei per l'autore»
  function aggiornaDiritti() {
    if (!poesia) return;
    const nato = annoDa(val('autore-nato'));
    const morto = annoDa(val('autore-morto'));
    const d = dirittiDi(val('autore-nome'), nato, morto, annoCorrente());
    $('diritti').hidden = d.libera;
    $('calcolo').textContent = d.frase;
    const altra = $('lab-altro');
    const altroSi = relazioniAmmesse(morto, annoCorrente()).includes('altro');
    altra.hidden = !altroSi;
    ($('rel-altro') as HTMLInputElement).disabled = !altroSi;
    if (!altroSi && ($('rel-altro') as HTMLInputElement).checked) {
      ($('rel-altro') as HTMLInputElement).checked = false;
      errore('err-relazione', 'Un\'altra persona può inserire solo poesie di autori morti da più di 70 anni: scegli una delle altre risposte.');
    }
    $('parola-box').hidden = scelto('relazione') !== 'erede';
  }
  document.querySelectorAll('input[name=relazione]').forEach((r) => r.addEventListener('change', () => { errore('err-relazione', ''); aggiornaDiritti(); }));
  for (const id of ['autore-nome', 'autore-nato', 'autore-morto']) $(id)?.addEventListener('input', aggiornaDiritti);
  aggiornaDiritti();

  // ---- omonimi: «C'è già un autore così» (solo per chi è entrato: il server non li dà agli altri)
  let omonimi: Omonimo[] = [];
  let idAutore = '';
  let attesa = 0;
  let richiesta = 0;
  const anniDi = (a: Omonimo) => (a.died ? `${a.born}–${a.died}` : `nato nel ${a.born}`);
  const stessaChiave = (a: Omonimo) => piega(a.name) === piega(val('autore-nome')) && piega(a.place) === piega(val('autore-paese')) && String(a.born) === val('autore-nato');
  const soloBio = () => { if (rChiEra) rChiEra.riga.hidden = !!idAutore; };

  function disegnaOmonimi() {
    const voci: Node[] = [el('b', { id: 'gia-t' }, 'C\'è già un autore così')];
    gia.hidden = !omonimi.length;
    if (!omonimi.length) { gia.replaceChildren(...voci); soloBio(); return; }
    const esatto = omonimi.find(stessaChiave);
    if (esatto && !idAutore) idAutore = esatto.id;
    if (idAutore && !omonimi.some((o) => o.id === idAutore)) idAutore = '';
    const chip = (valore: string, testo: string, spento = false) => {
      const i = el('input', { type: 'radio', name: 'gia', value: valore });
      i.checked = valore === idAutore || (valore === '' && !idAutore);
      i.disabled = spento;
      i.addEventListener('change', () => {
        idAutore = valore;
        const o = omonimi.find((x) => x.id === valore);
        if (o) adotta(o);
        errore('err-autore-nome', '');
        soloBio();
      });
      const l = el('label', { class: 'chip' }, i, el('span', {}, testo));
      l.style.setProperty('--c', '#3A362F');
      return l;
    };
    for (const o of omonimi) voci.push(chip(o.id, `${o.name} · ${o.place} · ${anniDi(o)}${o.poemCount ? ` · ${o.poemCount} ${o.poemCount === 1 ? 'poesia' : 'poesie'}` : ''}`));
    voci.push(chip('', 'È un\'altra persona con lo stesso nome', !!esatto));
    voci.push(el('p', { class: 'nota' }, esatto ? 'Stesso nome, paese e anno di nascita: è la stessa persona. Se è un\'altra, cambia il paese o l\'anno.' : 'Chi ha lo stesso nome ma un altro paese o un altro anno è un altro autore: scegli il suo nome solo se è proprio lui.'));
    gia.replaceChildren(...voci);
    soloBio();
  }
  function adotta(o: Omonimo) {
    ($('autore-nome') as HTMLInputElement).value = o.name;
    ($('autore-paese') as HTMLInputElement).value = o.place;
    ($('autore-nato') as HTMLInputElement).value = String(o.born);
    ($('autore-morto') as HTMLInputElement).value = o.died ? String(o.died) : '';
    ($('autore-circa') as HTMLInputElement).checked = !!o.bornApprox;
    aggiornaDiritti();
  }
  async function cercaOmonimi() {
    const nome = val('autore-nome');
    if (nome.length < 2) { omonimi = []; idAutore = ''; disegnaOmonimi(); return; }
    const mia = ++richiesta;
    const r = await api<{ authors?: Omonimo[] }>(ROTTE.omonimi(nome, val('autore-paese')));
    if (mia !== richiesta) return;
    omonimi = (r.ok ? r.data?.authors ?? [] : []).filter((o) => o && typeof o.id === 'string');
    disegnaOmonimi();
  }
  function perOmonimi() {
    // chi cambia nome, paese o anno dopo aver scelto un autore esistente non lo sta più scegliendo
    if (idAutore && !omonimi.some((o) => o.id === idAutore && stessaChiave(o))) { idAutore = ''; soloBio(); }
    clearTimeout(attesa);
    attesa = window.setTimeout(() => void cercaOmonimi(), 450);
  }
  for (const id of ['autore-nome', 'autore-paese', 'autore-nato']) $(id)?.addEventListener('input', perOmonimi);
  if (poesia) campoComune({
    input: inPaeseAutore as HTMLInputElement, lista: listaPaeseAutore, prefisso: 'comune-autore', libero: true,
    // scegliere dall'elenco non fa scattare «input»: errore, omonimi e bozza si aggiornano da qui
    cambiato: () => { errore('err-autore-paese', ''); inPaeseAutore.removeAttribute('aria-invalid'); perOmonimi(); bozza(); },
    // il luogo si può scrivere anche senza elenco
    guasto: () => {},
  });

  // ---- bozza: si salva mentre si scrive, per non perdere niente se il server risponde male
  const chiaveBozza = `limbas.cultura.bozza.${pagina}`;
  // il consenso si ridà ogni volta, anche quello della registrazione (che nella bozza non c'è)
  const saltaBozza = new Set(['consenso', 'nome-autore', 'gia', 'chi', 'c-eta', 'c-accordo', 'c-eta-altro']);
  function leggiValori(): Valori {
    const v: Valori = {};
    for (const c of campi.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('input, textarea')) {
      const n = c.getAttribute('name') ?? c.id;
      if (!n || saltaBozza.has(n)) continue;
      if (c instanceof HTMLInputElement && (c.type === 'radio' || c.type === 'checkbox')) {
        if (!c.checked) continue;
        if (c.type === 'radio') v[n] = c.value; else ((v[n] as string[] | undefined) ?? (v[n] = [])).push(c.value);
      } else if (c.value) v[c.id] = c.value;
    }
    if (idAutore) v['__autore'] = idAutore;
    return v;
  }
  function rimettiValori(v: Valori) {
    for (const c of campi.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('input, textarea')) {
      const n = c.getAttribute('name') ?? c.id;
      if (c instanceof HTMLInputElement && (c.type === 'radio' || c.type === 'checkbox')) {
        if (saltaBozza.has(n)) continue;
        const x = v[n];
        c.checked = c.type === 'radio' ? x === c.value : Array.isArray(x) && x.includes(c.value);
      } else if (typeof v[c.id] === 'string') c.value = v[c.id] as string;
    }
    if (typeof v['__autore'] === 'string') idAutore = v['__autore'];
    aggiornaDiritti(); mostraNota(); soloBio(); nomeBottone();
    // una bozza (o un contributo da correggere) con paese e lingua in disaccordo lo dice subito, non all'invio
    void campoPaese.carica().then(() => linguaDelPaese.controlla());
  }
  let salva = 0;
  const bozza = () => { if (modifica) return; clearTimeout(salva); salva = window.setTimeout(() => { try { localStorage.setItem(chiaveBozza, JSON.stringify(leggiValori())); } catch { /* spazio finito: pazienza */ } }, 300); };
  campi.addEventListener('input', bozza);
  campi.addEventListener('change', bozza);

  // ---- lettura e invio
  function leggi(): DatiContributo {
    const tipo = (pagina === 'filastrocca' ? scelto('tipo') || 'filastrocca' : indovinello ? 'indovinelli' : 'poesia') as Tipo;
    const arg = [...document.querySelectorAll<HTMLInputElement>('input[name=argomenti]:checked')].map((i) => i.value);
    return {
      tipo, titolo: val('titolo'), paese: val('paese'), lingua: scelto('lingua'), testo: ($('testo') as HTMLTextAreaElement).value, traduzione: ($('traduzione') as HTMLTextAreaElement).value,
      quando: pagina === 'filastrocca' ? val('quando') : '', argomenti: indovinello ? [] : arg, origine: scelto('origine') as Origine | '', origineNota: val('origine-nota'),
      autore: poesia ? { id: idAutore, nome: val('autore-nome'), paese: val('autore-paese'), nato: val('autore-nato'), circa: ($('autore-circa') as HTMLInputElement).checked, morto: val('autore-morto'), chiEra: val('chi-era') }
        : { id: '', nome: '', paese: '', nato: '', circa: false, morto: '', chiEra: '' },
      relazione: scelto('relazione') as Relazione | '', parola: poesia ? val('parola') : '',
      consenso: ($('consenso') as HTMLInputElement).checked, nomeAutore: poesia ? ($('nome-autore') as HTMLInputElement).checked : true,
      risposta: indovinello ? val('risposta') : '', rispostaTraduzione: indovinello ? val('risposta-traduzione') : '', note: val('note'),
    };
  }
  const CAMPI_ERRORE: (keyof Errori)[] = ['titolo', 'paese', 'lingua', 'testo', 'traduzione', 'risposta', 'risposta-traduzione', 'note', 'autore-nome', 'autore-paese', 'autore-nato', 'autore-morto', 'chi-era', 'relazione', 'quando', 'argomenti', 'origine', 'origine-nota', 'consenso', 'nome-autore'];
  const pulisci = () => { for (const c of [...CAMPI_ERRORE, 'voce', 'invio']) if (document.getElementById(`err-${c}`)) errore(`err-${c}`, ''); campi.querySelectorAll('[aria-invalid]').forEach((c) => c.removeAttribute('aria-invalid')); };
  const controllo = (campo: string) => document.getElementById(campo) ?? document.querySelector<HTMLElement>(`#riga-${campo} input, #riga-${campo} textarea`);
  function mostra(campo: string, testo: string) {
    if (!document.getElementById(`err-${campo}`)) campo = 'invio';
    errore(`err-${campo}`, testo);
    controllo(campo)?.setAttribute('aria-invalid', 'true');
  }
  for (const id of ['titolo', 'testo', 'traduzione', 'risposta', 'risposta-traduzione', 'autore-nome', 'autore-paese', 'autore-nato', 'autore-morto', 'chi-era', 'quando', 'origine-nota', 'note'])
    document.getElementById(id)?.addEventListener('input', () => { errore(`err-${id}`, ''); document.getElementById(id)?.removeAttribute('aria-invalid'); });
  for (const n of ['argomenti', 'origine', 'consenso', 'nome-autore'])
    document.querySelectorAll(`input[name="${n}"]`).forEach((i) => i.addEventListener('change', () => errore(`err-${n}`, '')));

  let invio = false;
  $('modulo').addEventListener('submit', async (e) => {
    e.preventDefault();
    if (invio || ($('manda') as HTMLButtonElement).disabled) return;
    invio = true;
    ($('manda') as HTMLButtonElement).disabled = true;
    try { await manda(); } finally { invio = false; ($('manda') as HTMLButtonElement).disabled = false; }
  });

  async function manda() {
    pulisci();
    const dati = leggi();
    const errs: Record<string, string> = { ...controllaContributo(dati, annoCorrente()) };
    const comune = await campoPaese.leggi();
    if (comune === false) errs.paese = 'Scegli il paese dall\'elenco dei comuni, oppure lascia il campo vuoto.';
    else if (comune && dati.lingua) { const d = disaccordo(comune, dati.lingua); if (d) errs.lingua = d; }
    if (lettura?.stato() === 'registra') errs.voce = 'Ferma la registrazione prima di mandare.';
    const voce = lettura?.voce() ?? null;
    const senzaSpunta = !!voce && !lettura!.consenso();
    const con = Object.keys(errs);
    if (con.length || senzaSpunta) {
      for (const c of con) mostra(c, errs[c]);
      mostra('invio', 'Manca qualcosa: guarda i campi segnati.');
      const primo = CAMPI_ERRORE.find((c) => errs[c]);
      if (primo) controllo(primo)?.focus();
      else if (senzaSpunta) document.querySelector<HTMLInputElement>('#r-consenso input:not(:checked)')?.focus();
      return;
    }
    const corpo = costruisciRichiesta({ ...dati, paese: comune ? comune.name : '', titolo: dati.titolo || titoloDa(dati.testo) });
    const r = modifica ? await api(ROTTE.contributo(modifica), { method: 'PUT', body: corpo }) : await api(ROTTE.invia, { body: corpo });
    if (r.ok) {
      try { clearTimeout(salva); localStorage.removeItem(chiaveBozza); } catch { /* niente */ }
      if (voce && !(await mandaLettura(modifica || (r.data as { id: string }).id, voce))) return;
      location.href = '/traduci/contributi/?mandata=cultura';
      return;
    }
    if (r.status === 401 || r.data?.error === 'profile_incomplete') { spegniModulo(); return; }
    const e = leggiErroreServer(r.status, r.data);
    mostra(e.campo, e.testo);
    for (const [c, t] of e.altri) mostra(c, t);
    if (e.campo !== 'invio') errore('err-invio', 'Non è stato mandato: guarda i campi segnati. Quello che hai scritto è ancora qui.');
    if (e.autoreId) await scegliAutoreEsistente(e.autoreId);
    controllo(e.campo)?.focus();
  }

  // ---- la registrazione: si manda dopo il testo, a parte. Se non passa, il testo è già arrivato e si riprova da qui.
  async function mandaLettura(id: string, voce: { blob: Blob; chi: 'self' | 'other' }): Promise<boolean> {
    const dati = new FormData();
    dati.set('speaker', voce.chi);
    dati.set('adult', 'true');
    if (voce.chi === 'other') dati.set('agreed', 'true');
    dati.set('consentVersion', VERSIONE_CONSENSO_LETTURA);
    dati.set('audio', voce.blob, 'lettura');
    const r = await api<{ error?: string; reason?: string }>(`${ROTTE.contributo(id)}/reading`, { method: 'PUT', body: dati });
    if (r.ok) return true;
    // da qui in poi il modulo corregge quello che è appena arrivato, non ne manda un altro
    if (!modifica) {
      modifica = id;
      history.replaceState(null, '', `?modifica=${encodeURIComponent(id)}`);
      $('manda').textContent = 'Salva le modifiche';
    }
    errore('err-voce', LETTURA_NON_VA[r.data?.reason ?? r.data?.error ?? ''] ?? (r.status === 429 ? LETTURA_NON_VA.too_many_requests : 'Non sono riuscito a mandare la registrazione: riprova fra poco.'));
    errore('err-invio', 'La poesia è arrivata, la registrazione no. Riprova, oppure togli la registrazione e salva: resta la sola poesia.');
    return false;
  }

  /** In modifica, la registrazione già mandata: si ascolta e si toglie (una nuova la sostituisce). */
  function mostraLetturaMia(id: string, l: { id: string; seconds: number }) {
    const box = el('div', { id: 'lettura-mia' });
    const togli = el('button', { type: 'button', class: 'ritira' }, 'Togli la registrazione');
    const si = el('button', { type: 'button', class: 'rosso' }, 'Sì, togli');
    const no = el('button', { type: 'button', class: 'neutro piccolo' }, 'No, lasciala');
    const conferma = el('span', { hidden: '' }, 'La tolgo? Il file si cancella. ', si, ' ', no);
    togli.addEventListener('click', () => { togli.hidden = true; conferma.hidden = false; no.focus(); });
    no.addEventListener('click', () => { conferma.hidden = true; togli.hidden = false; togli.focus(); });
    si.addEventListener('click', async () => {
      const r = await api(`${ROTTE.contributo(id)}/reading`, { method: 'DELETE' });
      if (r.ok) { box.replaceChildren(el('p', { class: 'nota', role: 'status' }, 'Registrazione tolta.')); return; }
      errore('err-voce', 'Non sono riuscito a toglierla: riprova fra poco.');
    });
    box.append(el('p', { class: 'nota' }, 'Hai già mandato una registrazione. Se ne fai un\'altra, prende il suo posto.'), tastoLettura(l.id, l.seconds), ' ', togli, conferma);
    document.querySelector('#r-voce .ctl')!.prepend(box);
  }

  // ---- avvio: il modulo si vede sempre; chi non è entrato lo vede spento
  const me = await initChrome();
  void campoPaese.carica();
  if (!me?.profileComplete) {
    spegniModulo();
  } else {
    $('modulo').hidden = false;
    if (modifica) await caricaDaModificare(modifica);
    else {
      try { const b = localStorage.getItem(chiaveBozza); if (b) rimettiValori(JSON.parse(b) as Valori); } catch { /* bozza illeggibile: si ignora */ }
      const autore = params.get('autore');
      if (poesia && autore) await scegliAutoreEsistente(autore);
    }
  }
  $('stato').hidden = true;
  contaModulo(pagina);

  /** «Aggiungi una poesia di <autore>», o l'autore che il server dice esistere già: nome, paese e anni già scritti, l'autore già scelto. */
  async function scegliAutoreEsistente(id: string) {
    const r = await api<Omonimo>(`/v1/culture/authors/${encodeURIComponent(id)}`);
    if (!r.ok || !r.data?.name) return;
    omonimi = [{ id, name: r.data.name, place: r.data.place, born: r.data.born, bornApprox: r.data.bornApprox, died: r.data.died }];
    idAutore = id;
    adotta(omonimi[0]);
    disegnaOmonimi();
  }

  async function caricaDaModificare(id: string) {
    const r = await api<Record<string, any>>(ROTTE.contributo(id));
    const q = r.ok ? r.data : null;
    if (!q || q.status !== 'pending') {
      errore('err-invio', 'Questo contributo non si può più cambiare: forse il curatore l\'ha già letto.');
      $('manda').hidden = true;
      return;
    }
    const v: Valori = {};
    const verso1 = q.verses?.[0]?.text ?? q.riddles?.[0]?.question ?? '';
    if (q.title && q.title !== titoloDa(verso1)) v.titolo = q.title;
    v.paese = q.place ?? '';
    v.lingua = q.language ?? '';
    if (q.riddles?.length) {
      v.testo = q.riddles[0].question ?? ''; v.traduzione = q.riddles[0].translation ?? '';
      v.risposta = q.riddles[0].answer ?? ''; v['risposta-traduzione'] = q.riddles[0].answerTranslation ?? '';
    } else {
      v.testo = (q.verses ?? []).map((x: { text: string }) => x.text).join('\n');
      v.traduzione = (q.verses ?? []).map((x: { translation: string }) => x.translation).join('\n');
    }
    if (q.when) v.quando = q.when;
    if (q.note) v.note = q.note;
    v.tipo = q.kind ?? 'filastrocca';
    v.argomenti = q.topics ?? [];
    v.origine = q.origin?.kind ?? '';
    if (q.origin?.note) v['origine-nota'] = q.origin.note;
    if (q.newAuthor) {
      v['autore-nome'] = q.newAuthor.name ?? ''; v['autore-paese'] = q.newAuthor.place ?? ''; v['autore-nato'] = String(q.newAuthor.born ?? '');
      v['autore-morto'] = q.newAuthor.died ? String(q.newAuthor.died) : ''; v['chi-era'] = q.newAuthor.bio ?? '';
      if (q.newAuthor.bornApprox) v['autore-circa'] = ['on'];
    }
    v.relazione = q.relation ?? '';
    if (q.relationWord) v.parola = q.relationWord;
    rimettiValori(v);
    if (q.reading && lettura) mostraLetturaMia(id, q.reading);
    if (q.authorId) await scegliAutoreEsistente(q.authorId);
    $('manda').textContent = 'Salva le modifiche';
    document.querySelectorAll<HTMLAnchorElement>('a#annulla, a#torna').forEach((a) => { a.href = '/traduci/contributi/'; });
    $('torna').textContent = '← I miei contributi';
  }
}
