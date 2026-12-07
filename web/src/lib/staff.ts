// SPDX-License-Identifier: AGPL-3.0-or-later
// Pezzi comuni di revisione, amministrazione e invito. Solo createElement e textContent: niente HTML dal server.
import { COLORE_LINGUA, NOME_LINGUA } from './lingue';

export const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;

export function mk<K extends keyof HTMLElementTagNameMap>(tag: K, cls = '', ...kids: (Node | string)[]) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  e.append(...kids);
  return e;
}

export function bottone(cls: string, testo: string, fn: () => void) {
  const b = mk('button', cls, testo);
  b.type = 'button';
  b.addEventListener('click', fn);
  return b;
}

export const nomeLingua = (code: string) => NOME_LINGUA[code] ?? code;

/** «● Sassarese» con il colore della lingua. */
export function linguaTag(code: string) {
  const t = mk('span', 'lng');
  t.style.setProperty('--l', COLORE_LINGUA[code] ?? '#6B655C');
  t.append(mk('span', 'pal'), nomeLingua(code));
  return t;
}

/** «del Sassarese», «dell'Algherese». */
export const delNome = (nome: string) => (/^[aeiou]/i.test(nome) ? `dell'${nome}` : `del ${nome}`);
/** «del logudorese»: il nome corto, come si dice parlando. */
export const delParlato = (code: string) => delNome(nomeLingua(code).replace(/^Sardo /, '').toLowerCase());

const GIORNO = 86_400_000;
export const giorniDa = (iso: string) => Math.max(0, Math.floor((Date.now() - Date.parse(iso)) / GIORNO));
/** Quanto aspetta: «meno di un giorno», «1 giorno», «5 giorni». */
export const giorni = (n: number) => (n === 0 ? 'meno di un giorno' : n === 1 ? '1 giorno' : `${n} giorni`);
/** Dopo «la più vecchia»: «di oggi», «da 5 giorni». */
export const daQuando = (n: number) => (n === 0 ? 'di oggi' : `da ${giorni(n)}`);

const fmt = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('it-IT', o);
const corto = fmt({ day: 'numeric', month: 'short' });
const lungo = fmt({ day: 'numeric', month: 'short', year: 'numeric' });
const ora = fmt({ hour: '2-digit', minute: '2-digit' });
/** «8 dic» */
export const dataCorta = (iso: string) => corto.format(new Date(iso));
/** «2 dic 2026» */
export const dataLunga = (iso: string) => lungo.format(new Date(iso));
/** «8 dic · 10:42» */
export const dataOra = (iso: string) => `${dataCorta(iso)} · ${ora.format(new Date(iso))}`;

/** «Alla pagina di accesso, e poi di nuovo qui». */
export const entra = () => { location.href = '/entra/?next=' + encodeURIComponent(location.pathname + location.search); };
