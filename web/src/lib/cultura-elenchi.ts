// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura»: le righe degli elenchi, le linguette con i conteggi e il comando di un elenco con ricerca e filtri (poesie, autori, filastrocche).
// Solo createElement e textContent: niente HTML dai dati. I filtri vivono nell'indirizzo; i valori dei menu e i conteggi li decide il server (faccette).
import { api } from './traduci';
import { contaFiltro } from './metriche';
import { impostaHref } from './indirizzo-sicuro';
import { $, mk } from './staff';
import { NOME_BREVE } from './lingue';
import { chipLingua, colore, indirizzoPezzo } from './cultura';
import {
  PASSO, anni, ciSonoFiltri, conto, dovePiuFonte, indirizzoAutore, indirizzoFiltri, invitoDi, leggiFiltri, leggiSezioni, menuUtile, queryAutori, queryElenco,
  type AutoreElenco, type ChiaveSezione, type Faccette, type Filtri, type ItemSummary, type RispostaAutori, type RispostaItems,
} from './cultura-sezioni';

export const ERRORE_CARICAMENTO = 'Non riesco a caricare la pagina, riprova fra poco.';

// ---- linguette -----------------------------------------------------------------------------------
/** Aggiunge il numero di elementi a ogni linguetta già nella pagina (la testata le ha senza numero, così si leggono anche subito). */
export function mettiConteggi(conti: Record<ChiaveSezione, number>) {
  for (const a of document.querySelectorAll<HTMLAnchorElement>('nav.cu-schede a[data-sezione]')) {
    a.querySelector('b')?.remove();
    a.append(mk('b', '', String(conti[a.dataset.sezione as ChiaveSezione] ?? 0)));
  }
}
/** Per le pagine che non leggono già `GET /v1/culture`: una lettura in più, senza conseguenze se non va. */
export async function riempiConteggi() {
  const r = await api('/v1/culture');
  if (r.ok && r.data) mettiConteggi(leggiSezioni(r.data).conti);
}

// ---- righe ---------------------------------------------------------------------------------------
const temi = (i: ItemSummary) => i.topics.map((t) => t.label);
const NOME_TIPO: Record<string, string> = { filastrocca: 'Filastrocca', canto: 'Canto', 'ninna-nanna': 'Ninna nanna', poesia: 'Poesia', curiosita: 'Curiosità' };

/** Il nome dell'autore con paese e anni: un collegamento vero all'autore, mai dentro un altro collegamento. */
export function rigaChi(a: NonNullable<ItemSummary['author']>) {
  const l = mk('a', 'chi', a.name, ' ', mk('em', '', `· ${a.place} · ${anni(a.born, a.died, a.bornApprox)}`));
  l.href = indirizzoAutore(a.id);
  return l;
}

/** Una riga dell'elenco di filastrocche e poesie: da dove viene, titolo, primo verso, traduzione, (autore), lingua e fonte. */
export function rigaPezzo(i: ItemSummary, { verso, autore }: { verso: boolean; autore: boolean }) {
  const li = mk('li');
  li.style.setProperty('--c', colore(i.language.code));
  const a = mk('a', '', mk('span', 'cu-et', [NOME_TIPO[i.kind] ?? i.kind, ...temi(i)].join(' · ')), mk('b', '', i.title));
  a.href = indirizzoPezzo(i.id);
  const v = i.firstVerse;
  if (v) {
    // una poesia mostra il primo verso e la traduzione; una filastrocca la sola traduzione (come nel mockup), o il verso se non c'è
    if (verso || !v.translation) a.append(mk('i', '', v.text));
    if (v.translation) a.append(mk('span', 'it', verso ? v.translation : `${v.translation.replace(/[,;:.]+$/, '')}…`));
  }
  li.append(a);
  if (autore && i.author) li.append(rigaChi(i.author));
  const dx = mk('span', 'dx', chipLingua(i.language));
  // «Inserita da…» arriva con le persone (S2): finché `insertedBy` non c'è, resta la fonte
  const piede = i.insertedBy ? `Inserita da ${i.insertedBy.name}, ${i.insertedBy.relation}` : verso ? i.source.label : dovePiuFonte(i.place, i.source.label);
  if (piede) dx.append(mk('small', '', piede));
  li.append(dx);
  return li;
}

/** Una riga dell'elenco degli autori. */
export function rigaAutore(a: AutoreElenco) {
  const li = mk('li');
  li.style.setProperty('--c', colore(a.languages[0]?.code ?? ''));
  const l = mk('a', '', mk('b', '', a.name), mk('span', 'it', `${a.place} · ${anni(a.born, a.died, a.bornApprox)}`));
  l.href = indirizzoAutore(a.id);
  li.append(l, mk('span', 'dx', ...a.languages.map(chipLingua), mk('small', '', conto(a.poemCount, 'poesia', 'poesie'))));
  return li;
}

/** Una riga corta per l'assaggio (curiosità): titolo e, se c'è, una riga. */
export function rigaCuriosita(titolo: string, anteprima: string | null | undefined, href: string) {
  const a = mk('a', '', mk('b', '', titolo));
  if (anteprima) a.append(mk('span', '', anteprima));
  impostaHref(a, href);
  return mk('li', '', a);
}

/** L'invito a contribuire: la frase e il collegamento al modulo. */
export function disegnaInvito(chiave: string, box = $('invito')) {
  const i = invitoDi(chiave);
  box.hidden = !i.testo;
  $('invito-t').textContent = i.testo;
  const a = $<HTMLAnchorElement>('invito-a');
  a.hidden = !i.href;
  if (i.href) { a.href = i.href; a.textContent = i.etichetta; }
}

// ---- menu -------------------------------------------------------------------------------------------
type Voce = [valore: string, testo: string];
/** Riempie un menu dalle voci del server; la voce già scelta resta anche se il server non la conta più. */
function riempiMenu(riga: HTMLElement, sel: HTMLSelectElement, tutti: string, voci: Voce[], scelto: string) {
  const v = [...voci];
  if (scelto && !v.some(([k]) => k === scelto)) v.push([scelto, scelto]);
  riga.hidden = !menuUtile(voci.length, scelto);
  sel.replaceChildren(new Option(tutti, ''), ...v.map(([k, t]) => new Option(t, k)));
  sel.value = scelto;
  sel.parentElement!.classList.toggle('piena', !!scelto);
}

// ---- un elenco con ricerca e filtri --------------------------------------------------------------
type Config = {
  percorso: string;
  /** Poesie (`items`) o autori (`authors`). */
  fonte: { tipo: 'items'; sezione: ChiaveSezione } | { tipo: 'authors' };
  nome: [uno: string, molti: string];
  ordine: string;
  vuoto: string;
  invito: string;
  argomento?: boolean;
};

export function avviaElenco(cfg: Config) {
  let filtri: Filtri = leggiFiltri(location.search);
  let righe: (ItemSummary | AutoreElenco)[] = [];
  let totale = 0;
  let giro = 0;
  const campo = $<HTMLInputElement>('q');
  const selLingua = $<HTMLSelectElement>('f-lingua');
  const selPaese = $<HTMLSelectElement>('f-paese');
  const selArg = cfg.argomento ? $<HTMLSelectElement>('f-argomento') : null;
  campo.value = filtri.q;

  const riga = (x: ItemSummary | AutoreElenco) => (cfg.fonte.tipo === 'items' ? rigaPezzo(x as ItemSummary, { verso: true, autore: true }) : rigaAutore(x as AutoreElenco));

  function menu(f: Faccette | undefined) {
    riempiMenu($('r-lingua'), selLingua, 'Tutte', (f?.languages ?? []).map((l) => [l.code, NOME_BREVE[l.code] ?? l.name]), filtri.lingua);
    riempiMenu($('r-paese'), selPaese, 'Tutti', (f?.places ?? []).map((p) => [p.name, p.name]), filtri.paese);
    if (selArg) riempiMenu($('r-argomento'), selArg, 'Tutti', (f?.topics ?? []).map((t) => [t.key, t.label]), filtri.argomento);
  }

  function disegna(f: Faccette | undefined) {
    const vuota = totale === 0 && !ciSonoFiltri(filtri);
    // Una sezione senza niente non mostra né filtri né conteggi: solo una frase e l'invito.
    $('cu-corpo').hidden = vuota;
    $('invito').hidden = false;
    disegnaInvito(cfg.invito);
    $('stato').hidden = totale > 0;
    const box = $('elenco');
    box.textContent = '';
    if (vuota) { $('stato').textContent = cfg.vuoto; $('altre').hidden = true; return; }
    menu(f);
    $('conta').textContent = `${conto(totale, cfg.nome[0], cfg.nome[1])} · ${cfg.ordine}`;
    if (!totale) {
      $('stato').textContent = 'Niente con queste parole o con questi filtri.';
      const togli = mk('button', 'altre', 'Togli ricerca e filtri');
      togli.type = 'button';
      togli.addEventListener('click', () => cambia({ q: '', lingua: '', paese: '', argomento: '' }));
      box.append(togli);
    } else box.append(mk('ul', 'cu-el', ...righe.map(riga)));
    $('altre').hidden = righe.length >= totale;
  }

  async function carica(aggiungi: boolean) {
    const mio = ++giro;
    const offset = aggiungi ? righe.length : 0;
    const path = cfg.fonte.tipo === 'items' ? queryElenco(cfg.fonte.sezione, filtri, offset, PASSO) : queryAutori(filtri, offset, PASSO);
    const r = await api<RispostaItems & RispostaAutori>(path);
    if (mio !== giro) return;                       // nel frattempo è partita un'altra richiesta: questa non conta più
    if (!r.ok || !r.data) {
      $('cu-corpo').hidden = true;
      $('stato').hidden = false;
      $('stato').textContent = ERRORE_CARICAMENTO;
      return;
    }
    const nuove = (cfg.fonte.tipo === 'items' ? r.data.items : r.data.authors) ?? [];
    righe = aggiungi ? [...righe, ...nuove] : nuove;
    totale = r.data.total ?? righe.length;
    disegna(r.data.facets);
  }

  function cambia(c: Partial<Filtri>) {
    filtri = { ...filtri, ...c };
    campo.value = filtri.q;
    history.replaceState(null, '', indirizzoFiltri(cfg.percorso, filtri));
    void carica(false);
  }

  let attesa: number | undefined;
  $('cerca').addEventListener('submit', (e) => { e.preventDefault(); clearTimeout(attesa); cambia({ q: campo.value.trim() }); });
  campo.addEventListener('input', () => { clearTimeout(attesa); attesa = window.setTimeout(() => cambia({ q: campo.value.trim() }), 300); });
  selLingua.addEventListener('change', () => { contaFiltro('cultura', 'lingua', selLingua.value); cambia({ lingua: selLingua.value }); });
  selPaese.addEventListener('change', () => { contaFiltro('cultura', 'comune', selPaese.value); cambia({ paese: selPaese.value }); });
  selArg?.addEventListener('change', () => cambia({ argomento: selArg.value }));
  $('altre').addEventListener('click', () => void carica(true));
  void carica(false);
}

// ---- filastrocche ---------------------------------------------------------------------------------
/** Filastrocche, canti e ninne nanne: nessuna ricerca, solo il filtro piccolo (`?tipo=`) e l'elenco. */
export function avviaFilastrocche(percorso: string, tipi: [chiave: string, nome: string][]) {
  let filtri = leggiFiltri(location.search, tipi.map(([k]) => k).filter(Boolean));
  let righe: ItemSummary[] = [];
  let totale = 0;
  let giro = 0;
  let fuoco = false;

  function disegna() {
    $('sit').replaceChildren(...tipi.map(([k, nome]) => {
      const a = mk('a', '', nome);
      a.href = indirizzoFiltri(percorso, { tipo: k });
      if (k === filtri.tipo) a.setAttribute('aria-current', 'true');
      return a;
    }));
    const vuota = totale === 0 && !filtri.tipo;
    $('sit').hidden = vuota;
    $('conta').hidden = vuota;
    $('conta').textContent = conto(totale, 'pezzo', 'pezzi');
    $('stato').hidden = totale > 0;
    if (!totale) $('stato').textContent = vuota ? 'Qui non c\'è ancora niente.' : 'Niente in questa scelta.';
    $('elenco').replaceChildren(...(totale ? [mk('ul', 'cu-el', ...righe.map((i) => rigaPezzo(i, { verso: false, autore: false })))] : []));
    $('altre').hidden = righe.length >= totale;
    disegnaInvito('filastrocche');
    if (fuoco) { $('sit').querySelector<HTMLElement>('[aria-current]')?.focus(); fuoco = false; }
  }

  async function carica(aggiungi: boolean) {
    const mio = ++giro;
    const r = await api<RispostaItems>(queryElenco('filastrocche', filtri, aggiungi ? righe.length : 0, PASSO));
    if (mio !== giro) return;
    if (!r.ok || !r.data) { $('stato').hidden = false; $('stato').textContent = ERRORE_CARICAMENTO; return; }
    righe = aggiungi ? [...righe, ...r.data.items] : r.data.items;
    totale = r.data.total ?? righe.length;
    disegna();
  }

  // il filtro piccolo sono collegamenti veri, ma si cambia senza rileggere la pagina
  $('sit').addEventListener('click', (e) => {
    const a = (e.target as HTMLElement).closest('a');
    if (!a || e.metaKey || e.ctrlKey || e.shiftKey) return;
    e.preventDefault();
    filtri = leggiFiltri(new URL(a.href).search, tipi.map(([k]) => k).filter(Boolean));
    fuoco = true;
    history.replaceState(null, '', indirizzoFiltri(percorso, filtri));
    void carica(false);
  });
  $('altre').addEventListener('click', () => void carica(true));
  void carica(false);
}
