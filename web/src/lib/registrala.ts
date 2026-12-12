// SPDX-License-Identifier: AGPL-3.0-or-later
// «Registrala tu»: dove manca la voce, il bottone con il microfono (contorno terra) che porta al modulo con il registratore già pronto.
// Un indirizzo (un collegamento) o una funzione (un tasto): chi non è entrato passa da «Entra» e torna lì, lo decide la pagina di arrivo.
import '../styles/fonte.css';
import { impostaHref } from './indirizzo-sicuro';

const SVG = 'http://www.w3.org/2000/svg';

function microfono() {
  const s = document.createElementNS(SVG, 'svg');
  for (const [k, v] of Object.entries({ width: '15', height: '15', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.8', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' })) s.setAttribute(k, v);
  for (const d of ['M12 3a3 3 0 0 0-3 3v5a3 3 0 0 0 6 0V6a3 3 0 0 0-3-3z', 'M5 11a7 7 0 0 0 14 0M12 18v3']) {
    const p = document.createElementNS(SVG, 'path');
    p.setAttribute('d', d);
    s.append(p);
  }
  return s;
}

export function registralaTu(dove: string | (() => void), nome = ''): HTMLElement {
  const testo = 'Registrala tu';
  const el = typeof dove === 'string' ? (() => { const x = document.createElement('a'); impostaHref(x, dove); return x; })() : document.createElement('button');
  el.className = 'registrala';
  if (el instanceof HTMLButtonElement) el.type = 'button';
  el.append(microfono(), testo);
  if (nome) el.setAttribute('aria-label', `${testo}: ${nome}`);
  if (typeof dove !== 'string') el.addEventListener('click', (e) => { e.stopPropagation(); dove(); });
  return el;
}
