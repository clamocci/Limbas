// SPDX-License-Identifier: AGPL-3.0-or-later
// I formati puri della scheda «Numeri» (numeri, durate, date in italiano): nessun DOM, così si provano con i test.
export type Periodo = '7g' | '30g' | '12m';
const NUMERO = new Intl.NumberFormat('it-IT', { useGrouping: 'always' });   // «6.210», come nei mockup
export const num = (n: number) => NUMERO.format(n);
/** «11 ore», «3 giorni»: le durate arrivano in secondi interi. */
export function durata(sec: number | null | undefined): string {
  if (sec === null || sec === undefined) return '—';
  if (sec < 60) return 'meno di un minuto';
  if (sec < 3600) { const m = Math.round(sec / 60); return m === 1 ? '1 minuto' : `${m} minuti`; }
  if (sec < 86_400) { const o = Math.max(1, Math.round(sec / 3600)); return o === 1 ? '1 ora' : `${o} ore`; }
  const g = Math.max(1, Math.round(sec / 86_400));
  return g === 1 ? '1 giorno' : `${g} giorni`;
}
/** «1,7%» */
export const percento = (n: number) => `${new Intl.NumberFormat('it-IT', { maximumFractionDigits: 1 }).format(n)}%`;
const MESI = ['gen', 'feb', 'mar', 'apr', 'mag', 'giu', 'lug', 'ago', 'set', 'ott', 'nov', 'dic'];
const MESI_LUNGHI = ['gennaio', 'febbraio', 'marzo', 'aprile', 'maggio', 'giugno', 'luglio', 'agosto', 'settembre', 'ottobre', 'novembre', 'dicembre'];
/** «21 set» da un giorno «2026-09-21». */
export const giornoCorto = (ymd: string) => { const [, m, d] = ymd.split('-').map(Number); return `${d} ${MESI[m - 1]}`; };
/** «ottobre» da un mese «2026-10». */
export const meseLungo = (ym: string) => MESI_LUNGHI[Number(ym.split('-')[1]) - 1];
export const meseBreve = (ym: string) => MESI[Number(ym.split('-')[1]) - 1];
/** «dicembre 2025» (per i titoli dei grafici, dove l'anno serve). */
export const meseConAnno = (ym: string) => `${meseLungo(ym)} ${ym.split('-')[0]}`;
/**
 * Le etichette dell'asse dei mesi: «dic», «gen»… e l'anno solo dove serve — sul primo mese, a gennaio e sull'ultimo se ricomincia
 * lo stesso nome (13 mesi: «dic 2025» … «dic 2026», mai due «dic» uguali).
 */
export function etichetteMesi(mesi: string[]): string[] {
  const anni = new Set(mesi.map((m) => m.split('-')[0]));
  return mesi.map((m, i) => {
    const conAnno = anni.size > 1 && (i === 0 || m.endsWith('-01') || (i === mesi.length - 1 && meseBreve(m) === meseBreve(mesi[0])));
    return conAnno ? `${meseBreve(m)} ${m.split('-')[0]}` : meseBreve(m);
  });
}
