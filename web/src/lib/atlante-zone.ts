// SPDX-License-Identifier: AGPL-3.0-or-later
// Le zone delle lingue: i confini comunali ISTAT uniti per lingua (atlante-zone-dati.ts, generato), un path per lingua.
export { ZONE_LINGUE } from './atlante-zone-dati';

/** Un colore mescolato a un altro: `forza` è la parte del primo. */
export function mescola(colore: string, verso: string, forza: number) {
  const a = [1, 3, 5].map((i) => parseInt(colore.slice(i, i + 2), 16)), b = [1, 3, 5].map((i) => parseInt(verso.slice(i, i + 2), 16));
  return '#' + a.map((x, i) => Math.round(x * forza + b[i] * (1 - forza)).toString(16).padStart(2, '0')).join('');
}

/** Il bordo di una zona al passaggio del mouse: il colore della lingua scurito. */
export const bordoZona = (colore: string) => mescola(colore, '#000000', 0.78);
