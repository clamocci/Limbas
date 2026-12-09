// SPDX-License-Identifier: AGPL-3.0-or-later
// L'obiettivo di oggi di «Traduci le parole»: dieci parole, contate su questo dispositivo (memoria del browser, nessun account).
// Contano le parole mandate o sostenute con «Va bene così»; le saltate no. Domani si riparte da zero.

export const PAROLE_AL_GIORNO = 10;

type Stato = { giorno: string; fatte: number; meta: number };

const chiave = (progetto: string, lingua: string) => `limbas.oggi.${progetto}.${lingua}`;
/** Il giorno di chi guarda (non quello del server): alla mezzanotte locale si ricomincia. */
const oggi = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

function leggi(progetto: string, lingua: string): Stato {
  try {
    const s = JSON.parse(localStorage.getItem(chiave(progetto, lingua)) ?? 'null') as Stato | null;
    if (s && s.giorno === oggi() && Number.isFinite(s.fatte) && Number.isFinite(s.meta) && s.meta >= PAROLE_AL_GIORNO) return s;
  } catch { /* memoria del browser spenta o rovinata: si riparte */ }
  return { giorno: oggi(), fatte: 0, meta: PAROLE_AL_GIORNO };
}

function scrivi(progetto: string, lingua: string, s: Stato) {
  try { localStorage.setItem(chiave(progetto, lingua), JSON.stringify(s)); } catch { /* non si può ricordare: il giro va avanti lo stesso */ }
}

export type Obiettivo = {
  /** Parole fatte oggi, in tutto. */
  fatte: number;
  /** L'obiettivo di oggi: 10, poi 20, 30… ogni volta che si sceglie «Altre 10». */
  meta: number;
  /** Il blocco di dieci in corso: da quante si parte e quante ne ha già fatte (0–10), per le tacche. */
  daBlocco: number;
  nelBlocco: number;
  raggiunto: boolean;
};

export function obiettivo(progetto: string, lingua: string): Obiettivo {
  const s = leggi(progetto, lingua);
  const inizio = s.meta - PAROLE_AL_GIORNO;
  return { fatte: s.fatte, meta: s.meta, daBlocco: inizio, nelBlocco: Math.max(0, Math.min(PAROLE_AL_GIORNO, s.fatte - inizio)), raggiunto: s.fatte >= s.meta };
}

/** Si rientra nel giro con la meta già raggiunta (indietro, ricarica): la meta sale da sola di dieci, non si richiude su «Hai fatto». */
export function riallinea(progetto: string, lingua: string): Obiettivo {
  const s = leggi(progetto, lingua);
  if (s.fatte >= s.meta) {
    while (s.fatte >= s.meta) s.meta += PAROLE_AL_GIORNO;
    scrivi(progetto, lingua, s);
  }
  return obiettivo(progetto, lingua);
}

/** Una parola in più. */
export function contaUna(progetto: string, lingua: string): Obiettivo {
  const s = leggi(progetto, lingua);
  s.fatte += 1;
  scrivi(progetto, lingua, s);
  return obiettivo(progetto, lingua);
}

/** «Altre 10»: l'obiettivo sale di dieci. */
export function altreDieci(progetto: string, lingua: string): Obiettivo {
  const s = leggi(progetto, lingua);
  s.meta += PAROLE_AL_GIORNO;
  scrivi(progetto, lingua, s);
  return obiettivo(progetto, lingua);
}
