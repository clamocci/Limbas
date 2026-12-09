// SPDX-License-Identifier: AGPL-3.0-or-later
// La sigla di una lingua (SAS, ALG, LOG, NUO, CAM, GAL, TAB) in cornice sottile, nel colore della lingua: il colore da solo non basta
// a chi non distingue i toni, e in cima c'è il nome intero al passaggio del mouse. Un pezzo solo per tutte le pagine (stile `.sg`: layouts/Base.astro).
import { COLORE_LINGUA, NOME_LINGUA, SIGLA_LINGUA } from './lingue';

export function sigla(code: string): HTMLElement {
  const s = document.createElement('span');
  s.className = 'sg';
  s.textContent = SIGLA_LINGUA[code] ?? code.slice(0, 3).toUpperCase();
  s.title = NOME_LINGUA[code] ?? code;
  s.style.setProperty('--l', COLORE_LINGUA[code] ?? '#6B655C');
  return s;
}
