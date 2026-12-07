// SPDX-License-Identifier: AGPL-3.0-or-later
// Pezzi comuni di «Frasi e proverbi». Solo createElement e textContent: niente HTML dal server.
import { mk } from './staff';
import { tastoVoce } from './ascolta';
import { COLORE_LINGUA } from './lingue';
import type { Credito } from './fonte';

export type Forma = { text: string; language: string; languageName: string; place: string | null; id: string; voices: { id: string; place: string }[]; credit?: Credito | null };
export type Fonte = { kind: 'heard' | 'book'; place: string | null; bookTitle: string | null; bookAuthor: string | null; bookPage: string | null };
export type Detto = {
  id: string; unitId: string; kind: 'proverb' | 'idiom'; text: string; language: string; languageName: string;
  meaning: string; literal: string | null; usage: string | null; approvedAt: string; forms: Forma[]; sources: Fonte[];
};
export type FraseGiorno = { id: string; italian: string; situation: string; forms: Forma[] };

export const TIPO: Record<string, string> = { proverb: 'Proverbio', idiom: 'Modo di dire' };
/** Le situazioni proposte ai curatori, nell'ordine in cui si mostrano; le altre seguono in ordine alfabetico. */
export const SITUAZIONI = ['Salutare', 'In famiglia', 'Al mercato', 'A tavola', 'Il tempo', 'Per strada', 'Auguri'];

export const colore = (lingua: string) => COLORE_LINGUA[lingua] ?? '#6B655C';
export const indirizzoDetto = (id: string) => `/frasi/modo/?id=${encodeURIComponent(id)}`;
export const indirizzoFrase = (id: string, aggiungi = false) => `/voce/?frase=${encodeURIComponent(id)}${aggiungi ? '&aggiungi=1' : ''}`;

/** Senza maiuscole e accenti, come la ricerca del server. */
export const piega = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

export const voci = (forme: Forma[]) => forme.flatMap((f) => f.voices);
export const paesi = (forme: Forma[]) => [...new Set(forme.map((f) => f.place).filter((p): p is string => !!p))];

/** Le voci da ascoltare di queste forme, e i paesi che non ne hanno. */
export function ascolti(forme: Forma[]) {
  const tasti = voci(forme).map((v) => tastoVoce(v.id, v.place));
  const muti = paesi(forme).filter((p) => !voci(forme).some((v) => v.place === p));
  return muti.length ? [...tasti, mk('span', 'senza', `${muti.join(', ')}, senza voce`)] : tasti;
}
