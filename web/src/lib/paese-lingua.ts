// SPDX-License-Identifier: AGPL-3.0-or-later
// Paese e lingua devono combaciare: le frasi del disaccordo, uguali nei moduli e nella risposta del server. Funzioni pure.
import { NOME_LINGUA } from './lingue.ts';

export type Comune = { name: string; province: string; language: string | null; alsoSpoken?: string[] | null };

/** Le lingue ammesse in un comune: la principale e le altre che vi si parlano. Vuoto = nessun vincolo. Tollera `alsoSpoken` assente. */
export const lingueAmmesse = (c: Comune | null | undefined): string[] => (c?.language ? [c.language, ...(c.alsoSpoken ?? []).filter((l) => l !== c.language)] : []);

export const nomeMinuscolo = (code: string) => (NOME_LINGUA[code] ?? code).toLowerCase();
const elenco = (codici: string[], congiunzione: string) => (codici.length < 2 ? nomeMinuscolo(codici[0] ?? '') : codici.slice(0, -1).map(nomeMinuscolo).join(', ') + ` ${congiunzione} ` + nomeMinuscolo(codici[codici.length - 1]));
/** «a» o, davanti a una A, «ad»: «ad Anna», «a Maria». */
export const prepA = (nome: string) => (/^a/i.test(nome) ? 'ad' : 'a');
const inComune = (nome: string) => (/^a/i.test(nome) ? 'Ad ' : 'A ') + nome;

/** «A Nuoro si parla sardo nuorese». Con più lingue: nella nota «e» («A Olbia si parla sardo logudorese e gallurese»), negli errori «o» (`congiunzione`). */
export const siParla = (nome: string, ammesse: string[], congiunzione = 'e') => `${inComune(nome)} si parla ${elenco(ammesse, congiunzione)}`;

/** Il disaccordo fra il paese e la lingua scelta: il testo da mostrare sul campo della lingua, o `null` se vanno d'accordo. */
export function disaccordo(c: Comune | null | undefined, lingua: string | null | undefined, coda = 'Cambia il paese o lascialo vuoto.'): string | null {
  const ammesse = lingueAmmesse(c);
  if (!c || !lingua || !ammesse.length || ammesse.includes(lingua)) return null;
  return `${siParla(c.name, ammesse, 'o')}, non ${nomeMinuscolo(lingua)}. ${coda}`;
}

/** «A Nuoro si parla sardo nuorese: qui stai scrivendo in sassarese.» (dove la lingua è fissa: una parola alla volta e i corsi). */
export const paeseNonAmmesso = (nome: string, ammesse: string[], lingua: string) => `${siParla(nome, ammesse, 'o')}: qui stai scrivendo in ${nomeMinuscolo(lingua)}.`;

/** Il 422 `place_language_mismatch` del server, con lo stesso testo; `null` se la risposta è un'altra. */
export function disaccordoDelServer(dati: { error?: string; place?: string; language?: string; expected?: string; accepted?: string[] } | null | undefined): string | null {
  if (dati?.error !== 'place_language_mismatch' || !dati.place) return null;
  const ammesse = dati.accepted?.length ? dati.accepted : dati.expected ? [dati.expected] : [];
  if (!ammesse.length) return null;
  return `${siParla(dati.place, ammesse, 'o')}${dati.language ? `, non ${nomeMinuscolo(dati.language)}` : ''}. Cambia il paese o lascialo vuoto.`;
}

