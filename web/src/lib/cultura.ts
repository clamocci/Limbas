// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura»: pezzi comuni di /cultura/, /cultura/pezzo/, /cultura/indovinelli/ e della fascia in home.
// Solo createElement e textContent: niente HTML dai dati. «In evidenza» lo decide il server (GET /v1/culture): qui non si ricalcola niente.
import { mk, linguaTag } from './staff';
import { sigla } from './sigla';
import { impostaHref, indirizzoSicuro } from './indirizzo-sicuro';
import { COLORE_LINGUA } from './lingue';
import '../styles/fonte.css';
import type { AutoreRiga, TemaC } from './cultura-sezioni';
import type { Figura } from './cultura-figure';

export type Lingua = { code: string; name: string };
export type Fonte = { author: string; work: string; publisher: string | null; year: number; page: string; pageImage: string; copy: string | null; license: string };
export type Riga = { text: string; translation: string };
export type Indovinello = { question: string; italian: string; answer: string; answerItalian: string };
export type InEvidenza = { id: string; kind: string; title: string; language: Lingua; place: string | null; when: string | null; preview: string | null; verses: string[]; moreVerses: boolean; inPeriod: boolean };
export type Indovinelli = { id: string; title: string; language: Lingua; place: string | null; riddles: Indovinello[]; source: Fonte; note?: string | null };
export type Curiosita = { id: string; title: string; preview: string | null; language: Lingua; place: string | null };
export type Panoramica = { featured: InEvidenza | null; riddles: Indovinelli[]; curiosities: Curiosita[] };
export type Pezzo = {
  id: string; kind: string; title: string; language: Lingua; place: string | null; when: string | null; intro: string | null; note: string | null;
  verses: Riga[]; alternative: Riga[]; words: Riga[]; figures: (Riga | Figura)[]; riddles: Indovinello[]; source: Fonte;
  /** Le poesie: l'autore (con «chi era» se c'è il permesso) e gli argomenti; `insertedBy` c'è per ciò che hanno inserito le persone. */
  author?: (AutoreRiga & { bornApprox?: boolean; bio?: string | null; bioBy?: string | null }) | null;
  topics?: TemaC[];
  insertedBy?: { name: string; relation: string | null } | null;
  /** Dei contributi delle persone: da dove vengono e i diritti, già scritti dal server (null per i file). */
  origin?: { kind: string; note: string | null } | null;
  rights?: { licence: string; free: boolean | null; protectedUntil: number | null; text: string } | null;
  /** La registrazione di chi legge la poesia, se c'è ed è ascoltabile. */
  reading?: { id: string; seconds: number } | null;
};

export const TIPO_CULTURA: Record<string, string> = { filastrocca: 'Filastrocca', canto: 'Canto', 'ninna-nanna': 'Ninna nanna', poesia: 'Poesia', indovinelli: 'Indovinelli', curiosita: 'Curiosità' };

export const colore = (code: string) => COLORE_LINGUA[code] ?? '#6B655C';
/** Un id del server (minuscole, cifre e trattini): niente altro entra in un indirizzo. */
export const idValido = (id: string | null | undefined): id is string => !!id && /^[a-z0-9][a-z0-9-]{0,78}$/.test(id);
export const indirizzoPezzo = (id: string) => `/cultura/pezzo/?id=${encodeURIComponent(id)}`;

/** «Filastrocca · 31 dicembre». */
export const occhiello = (kind: string, quando: string | null) => [TIPO_CULTURA[kind] ?? kind, quando].filter(Boolean).join(' · ');

/** «● Sardo nuorese NUO». */
export function chipLingua(l: Lingua) {
  const t = linguaTag(l.code);
  t.append(' ', sigla(l.code));
  return t;
}

/** Il testo con ciò che sta fra «…» in corsivo (i nomi e le parole citate): sempre textContent. */
export function conCitazioni(testo: string, tag: 'i' | 'em' = 'i'): (Node | string)[] {
  return testo.split(/(«[^»]*»)/).filter(Boolean).map((p) => (p.startsWith('«') && p.endsWith('»') ? mk(tag, '', p) : p));
}

/** Un collegamento che esce dal sito: un'altra scheda, senza dare al sito di destinazione il controllo di questa. */
export function collegamentoEsterno(testo: string, href: string) {
  const a = mk('a', '', testo);
  impostaHref(a, href);
  a.target = '_blank';
  a.rel = 'noopener';
  return a;
}

const paginaDi = (p: string) => (/^\d+\s*-\s*\d+$/.test(p) ? `pagine ${p.split('-').map((x) => x.trim()).join(' e ')}` : `pagina ${p}`);
const maiuscola = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);

/** «Grazia Deledda, «Tradizioni popolari di Nuoro in Sardegna», 1894, pagina 90.» */
export const cita = (f: Fonte, punto = true) => `${f.author}, «${f.work}», ${f.year}${f.page ? `, ${paginaDi(f.page)}` : ''}${punto ? '.' : ''}`;
/** «Pubblico dominio · Vedi la pagina originale ↗» */
export function licenzaELink(f: Fonte) {
  const small = mk('small', '', maiuscola(f.license));
  // una poesia di una persona non ha la pagina di un libro: il collegamento c'è solo se la fonte ne ha una
  if (/^https?:\/\//i.test(f.pageImage ?? '') && indirizzoSicuro(f.pageImage) !== null) small.append(' · ', collegamentoEsterno('Vedi la pagina originale ↗', f.pageImage));
  return small;
}

/** Gli indovinelli di una raccolta: la risposta si scopre con un bottone vero (aria-expanded, tastiera, lettore di schermo).
 *  La risposta è già nella pagina quando il bottone nasce: è lui, subito dopo, a nasconderla. */
export function elencoIndovinelli(riddles: Indovinello[], lingua: string, prefisso: string) {
  const ul = mk('ul', 'cu-ind');
  ul.style.setProperty('--c', colore(lingua));
  riddles.forEach((r, i) => {
    const id = `${prefisso}-r${i}`;
    const risposta = mk('div', 'cu-risp', mk('b', '', r.answer), mk('span', '', r.answerItalian));
    risposta.id = id;
    const bottone = mk('button', 'cu-scopri', 'Scopri la risposta');
    bottone.type = 'button';
    bottone.setAttribute('aria-expanded', 'false');
    bottone.setAttribute('aria-controls', id);
    risposta.hidden = true;
    bottone.addEventListener('click', () => {
      const aperta = bottone.getAttribute('aria-expanded') !== 'true';
      bottone.setAttribute('aria-expanded', String(aperta));
      bottone.textContent = aperta ? 'Nascondi la risposta' : 'Scopri la risposta';
      risposta.hidden = !aperta;
    });
    ul.append(mk('li', '',
      mk('div', '', mk('p', 'cu-dom', r.question), mk('p', 'cu-it', r.italian)),
      mk('div', 'cu-lato', risposta, bottone)));
  });
  return ul;
}
