// SPDX-License-Identifier: AGPL-3.0-or-later
// Le zone delle lingue: ogni comune prende la sua cella di Voronoi (i punti più vicini al suo centro abitato che a
// quello di ogni altro comune), ritagliata sul contorno dell'isola. Si colora solo se il server ne dà la lingua.
import type { Comune } from './consulta';
import { projectSardegna } from './sardegna-projection';

type Punto = [number, number];
const fatte = new Map<string, string>();

export function cella(nome: string, comuni: Map<string, Comune>) {
  let d = fatte.get(nome);
  if (d !== undefined) return d;
  const dove = (c: Comune): Punto => { const { x, y } = projectSardegna(c.lon, c.lat); return [x, y]; };
  const [px, py] = dove(comuni.get(nome)!);
  const lontano = ([x, y]: Punto) => (x - px) ** 2 + (y - py) ** 2;
  let poli: Punto[] = [[-6, -6], [366, -6], [366, 670], [-6, 670]];
  const altri = [...comuni.values()].filter((c) => c.name !== nome).map(dove).sort((a, b) => lontano(a) - lontano(b));
  for (const q of altri) {
    // Più lontano del doppio del vertice più lontano: non taglia più.
    if (lontano(q) > 4 * Math.max(...poli.map(lontano))) break;
    const mx = (px + q[0]) / 2, my = (py + q[1]) / 2, dx = q[0] - px, dy = q[1] - py;
    const lato = ([x, y]: Punto) => (x - mx) * dx + (y - my) * dy;
    const nuovo: Punto[] = [];
    poli.forEach((a, i) => {
      const b = poli[(i + 1) % poli.length], da = lato(a), db = lato(b);
      if (da <= 0) nuovo.push(a);
      if ((da <= 0) !== (db <= 0)) {
        const t = da / (da - db);
        nuovo.push([a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])]);
      }
    });
    poli = nuovo;
  }
  fatte.set(nome, (d = 'M' + poli.map(([x, y]) => `${x.toFixed(1)} ${y.toFixed(1)}`).join(' L') + 'Z'));
  return d;
}

/** Il colore della lingua mescolato a quello dell'isola: tinta piena, così le celle vicine non fanno cuciture. */
export function tinta(colore: string, forza: number) {
  const isola = [0xea, 0xdf, 0xce];
  return '#' + [1, 3, 5].map((i, j) => Math.round(parseInt(colore.slice(i, i + 2), 16) * forza + isola[j] * (1 - forza)).toString(16).padStart(2, '0')).join('');
}
