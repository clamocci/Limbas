// SPDX-License-Identifier: AGPL-3.0-or-later
// Password cifrate con scrypt: parametri scritti qui e salvati con ogni utente, sale diverso per ognuno.
import { randomBytes, scrypt, timingSafeEqual } from 'node:crypto';

export const PARAMETRI = Object.freeze({ N: 16384, r: 8, p: 1, lunghezza: 64 });
const MAX_MEM = 128 * PARAMETRI.N * PARAMETRI.r * 2;   // tetto di memoria di scrypt, con un po' di margine

function deriva(password, sale, { N, r, p, lunghezza }) {
  return new Promise((ok, no) =>
    scrypt(password.normalize('NFC'), sale, lunghezza, { N, r, p, maxmem: MAX_MEM }, (e, k) => (e ? no(e) : ok(k))));
}

/** Cifra una password: ritorna ciò che si salva nel file degli utenti. */
export async function cifra(password) {
  const sale = randomBytes(16);
  const hash = await deriva(password, sale, PARAMETRI);
  return { sale: sale.toString('base64'), hash: hash.toString('base64'), ...PARAMETRI };
}

/** Confronto a tempo costante. `voce` può mancare (utente inesistente): si fa lo stesso lavoro con un sale finto e si dice no. */
export async function verifica(password, voce) {
  const parametri = voce ?? { ...PARAMETRI, sale: SALE_FINTO, hash: null };
  const sale = Buffer.from(parametri.sale, 'base64');
  const calcolato = await deriva(password, sale, parametri);
  if (!voce) return false;
  const atteso = Buffer.from(voce.hash, 'base64');
  return atteso.length === calcolato.length && timingSafeEqual(atteso, calcolato);
}

const SALE_FINTO = randomBytes(16).toString('base64');
