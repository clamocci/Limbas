// SPDX-License-Identifier: AGPL-3.0-or-later
// Paese e lingua devono combaciare: le frasi del disaccordo, uguali nei moduli e nella risposta del server. Funzioni pure.
import { NOME_LINGUA } from './lingue.ts';

export type Comune = { name: string; province: string; language: string | null; alsoSpoken?: string[] | null };

/** Le lingue ammesse in un comune: la principale e le altre che vi si parlano. Vuoto = nessun vincolo. Tollera `alsoSpoken` assente. */
export const lingueAmmesse = (c: Comune | null | undefined): string[] => (c?.language ? [c.language, ...(c.alsoSpoken ?? []).filter((l) => l !== c.language)] : []);

export const nomeMinuscolo = (code: string) => (NOME_LINGUA[code] ?? code).toLowerCase();
const elenco = (codici: string[]) => (codici.length < 2 ? nomeMinuscolo(codici[0] ?? '') : codici.slice(0, -1).map(nomeMinuscolo).join(', ') + ' o ' + nomeMinuscolo(codici[codici.length - 1]));
const inComune = (nome: string) => (/^a/i.test(nome) ? 'Ad ' : 'A ') + nome;

/** «A Nuoro si parla sardo nuorese» (con più lingue ammesse: «A Olbia si parla logudorese o gallurese»). */
export const siParla = (nome: string, ammesse: string[]) => `${inComune(nome)} si parla ${elenco(ammesse)}`;

/** Il disaccordo fra il paese e la lingua scelta: il testo da mostrare sul campo della lingua, o `null` se vanno d'accordo. */
export function disaccordo(c: Comune | null | undefined, lingua: string | null | undefined, coda = 'Cambia il paese o lascialo vuoto.'): string | null {
  const ammesse = lingueAmmesse(c);
  if (!c || !lingua || !ammesse.length || ammesse.includes(lingua)) return null;
  return `${siParla(c.name, ammesse)}, non ${nomeMinuscolo(lingua)}. ${coda}`;
}

/** Il 422 `place_language_mismatch` del server, con lo stesso testo; `null` se la risposta è un'altra. */
export function disaccordoDelServer(dati: { error?: string; place?: string; language?: string; expected?: string; accepted?: string[] } | null | undefined): string | null {
  if (dati?.error !== 'place_language_mismatch' || !dati.place) return null;
  const ammesse = dati.accepted?.length ? dati.accepted : dati.expected ? [dati.expected] : [];
  if (!ammesse.length) return null;
  return `${siParla(dati.place, ammesse)}${dati.language ? `, non ${nomeMinuscolo(dati.language)}` : ''}. Cambia il paese o lascialo vuoto.`;
}

