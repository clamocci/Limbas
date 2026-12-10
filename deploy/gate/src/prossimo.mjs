// SPDX-License-Identifier: AGPL-3.0-or-later
// `?next=`: solo un percorso interno del sito. Mai un indirizzo con host, mai `//`, mai `\`, mai caratteri di controllo.
export function prossimoSicuro(valore) {
  if (typeof valore !== 'string' || valore.length === 0 || valore.length > 2000) return '/';
  if (!valore.startsWith('/') || valore.startsWith('//') || valore.startsWith('/\\')) return '/';
  if (/[\\\u0000-\u001f\u007f]/.test(valore)) return '/';
  if (valore === '/_accesso' || valore.startsWith('/_accesso/') || valore.startsWith('/_accesso?')) return '/';
  try {
    const u = new URL(valore, 'http://sito.invalido');
    if (u.origin !== 'http://sito.invalido') return '/';
    return u.pathname + u.search;
  } catch { return '/'; }
}
