// SPDX-License-Identifier: AGPL-3.0-or-later
// `?next=`: solo un percorso interno del sito. La stessa regola sta nel gate (deploy/gate/src/prossimo.mjs) e nel server
// (SocialLoginService.SafeNext); i tre si provano con gli stessi casi, test-vettori/prossimo.json.
// Il risultato è sempre un percorso che comincia con UNA sola barra: i segmenti `.` e `..` si risolvono qui, così un `/.//host`
// non diventa `//host` (un altro sito) quando il browser lo interpreta.

const MAX = 2000;
// `.`, `/` e `\` scritti con la percentuale (anche codificata due volte) e i caratteri di controllo: nel percorso non servono mai.
const CODIFICATI = /%(25)?(2e|2f|5c|[01][0-9a-f]|7f)/i;

/** Il percorso normalizzato, oppure `null` se non è un percorso interno sicuro. */
export function percorsoInterno(raw: unknown): string | null {
  if (typeof raw !== 'string' || raw.length === 0 || raw.length > MAX || raw[0] !== '/') return null;
  for (let i = 0; i < raw.length; i++) {
    const c = raw.charCodeAt(i);
    if (c < 0x20 || c === 0x7f || c === 0x5c) return null;
  }
  const fine = raw.search(/[?#]/);
  const percorso = fine < 0 ? raw : raw.slice(0, fine);
  const coda = fine < 0 ? '' : raw.slice(fine);
  if (CODIFICATI.test(percorso)) return null;

  const parti = percorso.slice(1).split('/');
  const fuori: string[] = [];
  let barraFinale = false;
  parti.forEach((p, i) => {
    const ultima = i === parti.length - 1;
    if (p === '.') { barraFinale ||= ultima; return; }
    if (p === '..') { fuori.pop(); barraFinale ||= ultima; return; }
    if (p === '' && ultima) { barraFinale = true; return; }
    fuori.push(p);
  });
  const risolto = '/' + fuori.join('/') + (barraFinale && fuori.length ? '/' : '');
  if (risolto.startsWith('//')) return null;
  return risolto + coda;
}

/** Come `percorsoInterno`, con `/` al posto di `null`. */
export function prossimoSicuro(raw: unknown): string {
  return percorsoInterno(raw) ?? '/';
}
