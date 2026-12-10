// SPDX-License-Identifier: AGPL-3.0-or-later
// Il cookie di sessione: `<payload>.<firma>`, entrambi base64url. Payload = utente, versione dell'utente, scadenza.
// La firma è un HMAC-SHA256 con il segreto del servizio; il segreto non sta mai nel repository.
import { createHmac, timingSafeEqual } from 'node:crypto';

export const DURATA_S = 30 * 24 * 3600;
export const NOME_COOKIE = '__Host-limbas_accesso';

const firma = (segreto, testo) => createHmac('sha256', segreto).update(testo).digest('base64url');

export function crea(segreto, utente, versione, adessoS = Math.floor(Date.now() / 1000)) {
  const payload = Buffer.from(JSON.stringify({ u: utente, v: versione, e: adessoS + DURATA_S })).toString('base64url');
  return `${payload}.${firma(segreto, payload)}`;
}

/** Ritorna { utente, versione } oppure null (firma sbagliata, scaduto, malformato). */
export function leggi(segreto, valore, adessoS = Math.floor(Date.now() / 1000)) {
  if (typeof valore !== 'string' || valore.length > 600) return null;
  const punto = valore.indexOf('.');
  if (punto < 1 || valore.indexOf('.', punto + 1) !== -1) return null;
  const payload = valore.slice(0, punto);
  const attesa = Buffer.from(firma(segreto, payload));
  const data = Buffer.from(valore.slice(punto + 1));
  if (attesa.length !== data.length || !timingSafeEqual(attesa, data)) return null;
  let p;
  try { p = JSON.parse(Buffer.from(payload, 'base64url').toString('utf8')); } catch { return null; }
  if (typeof p?.u !== 'string' || !Number.isInteger(p.v) || !Number.isInteger(p.e) || p.e <= adessoS) return null;
  return { utente: p.u, versione: p.v };
}

export function daIntestazione(cookie, nome = NOME_COOKIE) {
  if (!cookie) return null;
  for (const parte of cookie.split(';')) {
    const i = parte.indexOf('=');
    if (i > 0 && parte.slice(0, i).trim() === nome) return parte.slice(i + 1).trim();
  }
  return null;
}

/** `sicuro` è sempre vero in esercizio; l'ambiente delle prove su http può metterlo falso (GATE_COOKIE_INSICURO=1). */
export function intestazioneSet(valore, { sicuro = true, durataS = DURATA_S } = {}) {
  const nome = sicuro ? NOME_COOKIE : NOME_COOKIE.replace('__Host-', '');
  return `${nome}=${valore}; Path=/; Max-Age=${durataS}; HttpOnly; SameSite=Lax${sicuro ? '; Secure' : ''}`;
}

export const NOME_COOKIE_LETTURA = 'limbas_lettura';

/** Il cookie di cortesia per l'interfaccia (non segreto, non HttpOnly): dice solo «stai guardando in sola lettura». Il blocco vero è del proxy. */
export function cookieLettura({ attivo, sicuro = true }) {
  return `${NOME_COOKIE_LETTURA}=${attivo ? '1' : ''}; Path=/; Max-Age=${attivo ? DURATA_S : 0}; SameSite=Lax${sicuro ? '; Secure' : ''}`;
}
