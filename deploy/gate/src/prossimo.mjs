// SPDX-License-Identifier: AGPL-3.0-or-later
// `?next=`: solo un percorso interno del sito. La stessa regola sta nel sito (web/src/lib/prossimo.ts) e nel server
// (SocialLoginService.SafeNext); i tre si provano con gli stessi casi, test-vettori/prossimo.json.
// Il risultato è sempre un percorso che comincia con UNA sola barra: i segmenti `.` e `..` si risolvono qui, così un `/.//host`
// non diventa `//host` (un altro sito) quando il browser lo interpreta. Mai `\`, mai caratteri di controllo, mai `.`, `/` o `\`
// scritti con la percentuale (nemmeno codificati due volte). Il gate aggiunge una sola regola sua: non rimanda a se stesso.
const MAX = 2000;
const CODIFICATI = /%(25)?(2e|2f|5c|[01][0-9a-f]|7f)/i;

function percorsoInterno(raw) {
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
  const fuori = [];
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

export function prossimoSicuro(valore) {
  const p = percorsoInterno(valore);
  if (p === null) return '/';
  if (p === '/_accesso' || p.startsWith('/_accesso/') || p.startsWith('/_accesso?') || p.startsWith('/_accesso#')) return '/';
  return p;
}
