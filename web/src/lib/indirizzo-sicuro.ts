// SPDX-License-Identifier: AGPL-3.0-or-later
// Un collegamento costruito da dati (del server o di chi scrive) si accetta solo se è http:, https:, mailto: o un percorso relativo.
// Mai javascript:, data:, vbscript: o simili. È l'unico punto in cui si decide: chi mette un href preso da un dato passa da qui.

const SCHEMI = new Set(['http:', 'https:', 'mailto:']);
const BASE = 'https://limbas.invalid/';

/** L'indirizzo così com'è se è ammesso, altrimenti null. Spazi e caratteri di controllo che il browser ignorerebbe nello schema non lo nascondono. */
export function indirizzoSicuro(u: unknown): string | null {
  if (typeof u !== 'string') return null;
  const s = u.trim();
  if (!s) return null;
  // eslint-disable-next-line no-control-regex
  if (/[\u0000-\u001f\u007f]/.test(s)) return null;
  let url: URL;
  try { url = new URL(s, BASE); } catch { return null; }
  return SCHEMI.has(url.protocol) ? s : null;
}

/** Mette l'href solo se è ammesso: senza, il collegamento resta un testo senza destinazione. Dice se l'ha messo. */
export function impostaHref(a: HTMLAnchorElement, u: unknown): boolean {
  const ok = indirizzoSicuro(u);
  if (ok === null) { a.removeAttribute('href'); return false; }
  a.setAttribute('href', ok);
  return true;
}
