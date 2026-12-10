// SPDX-License-Identifier: AGPL-3.0-or-later
// Limite di tentativi per IP: 5 errori in 10 minuti, poi pausa fino a che il più vecchio esce dalla finestra.
export function limite({ massimo = 5, finestraMs = 10 * 60 * 1000, adesso = () => Date.now(), ipMax = 10000 } = {}) {
  const errori = new Map();   // ip -> [istanti degli errori]
  const recenti = (ip, t) => {
    const l = (errori.get(ip) ?? []).filter((x) => t - x < finestraMs);
    if (l.length) errori.set(ip, l); else errori.delete(ip);
    return l;
  };
  return {
    /** Millisecondi di attesa se l'IP è fermo, 0 se può provare. */
    attesaMs(ip) {
      const t = adesso();
      const l = recenti(ip, t);
      return l.length >= massimo ? finestraMs - (t - l[0]) : 0;
    },
    errore(ip) {
      const t = adesso();
      if (errori.size >= ipMax) for (const k of errori.keys()) { recenti(k, t); if (errori.size < ipMax * 0.9) break; }
      const l = recenti(ip, t);
      l.push(t);
      errori.set(ip, l);
    },
    riuscito(ip) { errori.delete(ip); },
  };
}
