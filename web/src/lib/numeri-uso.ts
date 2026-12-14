// SPDX-License-Identifier: AGPL-3.0-or-later
// Sezioni «Ricerche» e «Consultazione» della scheda Numeri (contratto-fasi1-2.md, §5.2 e §5.3). Mockup approvati: 02 e 03.
// Solo totali: una parola cercata arriva qui solo sopra la soglia del server. Una parte senza dati non si mostra.
import { mk } from './staff';
import { LINGUE, NOME_LINGUA } from './lingue';
import { cifra, coloreLingua, fila, iconaSpunta, lingua, num, percento, sotto, svg, variazione, type Counted, type Periodo } from './numeri';
import { blocco, giorniContati, lineaInfo, lista, pochiDati, suMassimo, type Intestazione, type Voce } from './numeri-visite';

const nomeLingua = (code: string) => NOME_LINGUA[code] ?? code;

// ---- ricerche ----------------------------------------------------------------------------------------------------------------
export type Ricerche = Intestazione & {
  minVisitors: number;
  total: Counted;
  found: number;
  notFound: number;
  notFoundTerms: { term: string; visitors: number; searches: number; mostlyFrom: 'home' | 'archivio'; listed: boolean }[];
  otherNotFoundSearches: number;
  foundTerms: { term: string; visitors: number; searches: number; languages: string[] }[];
};

const persone = (n: number) => mk('span', 'c', mk('b', '', num(n)), n === 1 ? ' persona' : ' persone');
const ricerche = (n: number) => `${num(n)} ${n === 1 ? 'ricerca' : 'ricerche'}`;
const trovataIn = (l: string[]) => (l.length >= LINGUE.length ? `tutte le ${LINGUE.length} lingue` : l.length > 3 ? `${l.length} lingue` : l.map((c) => nomeLingua(c).toLowerCase()).join(', '));
function testata(classe: string, ...nomi: string[]) {
  const t = mk('div', classe, ...nomi.map((n) => mk('span', '', n)));
  t.setAttribute('aria-hidden', 'true');
  return t;
}

/** «Aggiungi alle parole da tradurre» è un collegamento al modulo, con la parola già scritta. */
function azione(x: Ricerche['notFoundTerms'][number]): HTMLElement {
  if (x.listed) return mk('span', 'fatto', iconaSpunta(true), 'In elenco');
  const a = mk('a', 'nm-agg', svg('svg', { width: 16, height: 16, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': 2.2, 'stroke-linecap': 'round', 'aria-hidden': 'true' }, svg('path', { d: 'M12 5v14M5 12h14' })), 'Aggiungi alle parole da tradurre');
  a.href = `/parole/aggiungi/?it=${encodeURIComponent(x.term)}`;
  return a;
}

export function disegnaRicerche(corpo: HTMLElement, r: Ricerche, p: Periodo): void {
  const totale = r.found + r.notFound;
  const quota = (n: number) => percento(totale ? Math.round((n / totale) * 100) : 0);
  const n = giorniContati(r);
  corpo.append(fila([
    cifra('Ricerche', num(r.total.value), pochiDati(r) ? [`in ${n === 1 ? '1 giorno' : `${n} giorni`}`] : variazione(r.total, p)),
    cifra('Trovano qualcosa', quota(r.found), [ricerche(r.found)]),
    cifra('Senza risultato', quota(r.notFound), [ricerche(r.notFound)]),
  ], true));
  corpo.append(lineaInfo('nm-soglia', 'Una parola compare qui solo se l\'hanno cercata ', mk('b', '', `almeno ${r.minVisitors} persone diverse nello stesso giorno`),
    ': così da una ricerca non si risale a chi l\'ha fatta. Le altre si contano, ma non si mostrano.'));

  if (r.notFoundTerms.length || r.otherNotFoundSearches > 0) {
    const sez = blocco('ricerche-vuote', 'Cercate e non trovate', r.notFoundTerms.length ? `${num(r.notFoundTerms.length)} ${r.notFoundTerms.length === 1 ? 'parola' : 'parole'}` : undefined);
    sez.className = 'nm-evid';
    if (r.notFoundTerms.length) sez.append(mk('p', 'perche', 'Ogni riga è una parola che manca, scritta da chi la cercava.'), testata('nm-rc testa', 'PAROLA', 'PERSONE', 'RICERCHE', ''));
    for (const x of r.notFoundTerms)
      sez.append(mk('div', 'nm-rc', mk('span', 'p', x.term), persone(x.visitors), mk('span', 'd', `${ricerche(x.searches)} · ${x.mostlyFrom === 'archivio' ? 'dall\'archivio' : 'dalla home'}`), mk('span', 'a', azione(x))));
    const altre = r.otherNotFoundSearches;
    if (altre > 0) sez.append(mk('p', 'nm-altre', `${r.notFoundTerms.length ? 'E altre' : 'Ci sono'} ${ricerche(altre)} senza risultato, di parole che non si mostrano.`));
    corpo.append(sez);
  }

  if (r.foundTerms.length)
    corpo.append(blocco('ricerche-trovate', 'Le più cercate', 'trovano qualcosa', testata('nm-rc semplice testa', 'PAROLA', 'PERSONE', 'RICERCHE · TROVATA IN'),
      ...r.foundTerms.map((x) => mk('div', 'nm-rc semplice', mk('span', 'p', x.term), persone(x.visitors), mk('span', 'd', ricerche(x.searches) + (x.languages.length ? ` · ${trovataIn(x.languages)}` : ''))))));
}

// ---- consultazione -----------------------------------------------------------------------------------------------------------
type Aperto = { count: number };
export type Consultazione = Intestazione & {
  sections: (Aperto & { section: string; share: number })[];
  words: (Aperto & { text: string; local: boolean; languages: string[] })[];
  sayings: (Aperto & { id: string; kind: string; text: string; language: string })[];
  daily: (Aperto & { id: string; text: string })[];
  culture: (Aperto & { id: string; title: string; kind: string })[];
  authors: (Aperto & { id: string; name: string })[];
  languages: (Aperto & { code: string })[];
  places: (Aperto & { name: string })[];
  otherPlaces: { places: number; count: number };
  listens: { total: number; byLanguage: (Aperto & { code: string; places: (Aperto & { name: string })[] })[] };
};

const SEZIONI_SITO: Record<string, [string, string]> = { parole: ['Parole', '#A9522C'], frasi: ['Frasi e proverbi', '#8A6520'], atlante: ['Atlante', '#2E6B66'], cultura: ['Cultura', '#6E7331'] };
const GENERI: Record<string, string> = { filastrocca: 'filastrocca', canto: 'canto', ninnananna: 'ninna nanna', indovinello: 'indovinello', poesia: 'poesia', curiosita: 'curiosità' };

export const consultazioneVuota = (c: Consultazione) =>
  !c.sections.some((s) => s.count > 0) && !c.listens.total && !c.otherPlaces.places
  && [c.words, c.sayings, c.daily, c.culture, c.authors, c.languages, c.places].every((e) => !e.length);

/** «in 6 lingue · manca il tabarchino»; con poche o nessuna lo si segna in ocra. */
function lingueDellaParola(sue: string[]): Node | string {
  const mancano = LINGUE.filter((l) => !sue.includes(l.code)).map((l) => l.nome.toLowerCase());
  const n = LINGUE.length - mancano.length;
  if (!mancano.length) return `in tutte le ${LINGUE.length} lingue`;
  if (!n) return mk('span', 'nr-manca', 'nessuna forma ancora');
  const quante = `in ${n} ${n === 1 ? 'lingua' : 'lingue'}`;
  if (mancano.length === 1) return `${quante} · manca ${/^[aeiou]/.test(mancano[0]!) ? `l'${mancano[0]}` : `il ${mancano[0]}`}`;
  return n <= 3 ? mk('span', 'nr-manca', `${quante} · mancano ${mancano.join(', ')}`) : quante;
}
const piuAperti = <T extends Aperto>(voci: T[], quante = 10) => [...voci].sort((a, b) => b.count - a.count).slice(0, quante);
const conBarre = <T extends Aperto>(voci: T[], riga: (v: T) => Omit<Voce, 'quota' | 'valore'>) => lista(voci.map((v) => ({ ...riga(v), quota: suMassimo(v.count, voci), valore: num(v.count) })));
function coppia(...parti: (HTMLElement | null)[]): HTMLElement[] {
  const due = mk('div', 'nm-due', ...parti.filter((x): x is HTMLElement => !!x));
  return due.childElementCount ? [due] : [];
}

export function disegnaConsultazione(corpo: HTMLElement, c: Consultazione): void {
  if (c.sections.some((s) => s.count > 0)) {
    const barra = mk('div', 'nm-quota');
    barra.setAttribute('aria-hidden', 'true');
    const quote = mk('div', 'nm-sez');
    for (const s of c.sections) {
      const [nome, colore] = SEZIONI_SITO[s.section] ?? [s.section, '#6B655C'];
      const i = mk('i'), chiave = mk('i', 'chiave');
      i.style.width = `${s.share}%`;
      i.style.setProperty('--c', colore);
      chiave.style.setProperty('--c', colore);
      barra.append(i);
      quote.append(mk('div', '', mk('span', 'n', percento(s.share)), mk('span', 'e', chiave, nome), mk('small', '', `${num(s.count)} ${s.count === 1 ? 'pagina' : 'pagine'}`)));
    }
    corpo.append(blocco('consultazione-sezioni', 'Le sezioni', 'quota delle pagine viste', barra, quote));
  }
  if (c.words.length)
    corpo.append(blocco('consultazione-parole', 'Parole più aperte', 'schede delle parole', conBarre(c.words, (w) => ({ nome: w.text, sotto: lingueDellaParola(w.languages) }))));

  // Modi di dire, proverbi e frasi di tutti i giorni in un elenco; canti, filastrocche e autori nell'altro.
  const frasi = piuAperti([...c.sayings.map((s) => ({ testo: s.text, nota: nomeLingua(s.language).toLowerCase(), count: s.count })), ...c.daily.map((d) => ({ testo: d.text, nota: 'frase di tutti i giorni', count: d.count }))]);
  const cultura = piuAperti([...c.culture.map((x) => ({ testo: x.title, nota: GENERI[x.kind] ?? x.kind, count: x.count })), ...c.authors.map((a) => ({ testo: a.name, nota: 'autore', count: a.count }))]);
  corpo.append(...coppia(
    frasi.length ? blocco('consultazione-frasi', 'Frasi e proverbi più aperti', undefined, conBarre(frasi, (f) => ({ nome: `«${f.testo}»`, sotto: f.nota }))) : null,
    cultura.length ? blocco('consultazione-cultura', 'Cultura più aperta', undefined, conBarre(cultura, (x) => ({ nome: x.testo, sotto: x.nota }))) : null));

  let paesi: HTMLElement | null = null;
  if (c.places.length) {
    const elenco = conBarre(c.places, (x) => ({ nome: x.name }));
    if (c.otherPlaces.places > 0) elenco.append(...lista([{ classe: 'altro', nome: c.otherPlaces.places === 1 ? 'Un altro paese' : `Altri ${num(c.otherPlaces.places)} paesi`, quota: 0, valore: num(c.otherPlaces.count) }]).children);
    paesi = blocco('consultazione-paesi', 'Paesi più consultati', 'nell\'Atlante', elenco);
  }
  corpo.append(...coppia(
    c.languages.length ? blocco('consultazione-lingue', 'Lingue più consultate', 'filtri e ricerche', conBarre(c.languages, (l) => ({ nome: lingua(l.code, nomeLingua(l.code)), colore: coloreLingua(l.code) }))) : null,
    paesi));

  if (c.listens.total > 0)
    corpo.append(blocco('consultazione-ascolti', 'Ascolti delle voci', `${num(c.listens.total)} ${c.listens.total === 1 ? 'ascolto' : 'ascolti'}`,
      conBarre(c.listens.byLanguage, (l) => ({ nome: lingua(l.code, nomeLingua(l.code)), colore: coloreLingua(l.code), sotto: l.places.length ? `voci di ${piuAperti(l.places, 3).map((x) => x.name).join(', ')}` : undefined })),
      sotto('Si conta un ascolto quando la voce parte dall\'inizio, non a ogni pezzo del file.')));
}
