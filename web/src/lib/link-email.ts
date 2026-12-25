// SPDX-License-Identifier: AGPL-3.0-or-later

/** Il codice di un link ricevuto per email: dall'indirizzo, oppure da quello tenuto in questa scheda (una ricarica non lo perde). */
export function linkDaEmail(chiave: string): { token: string; dimentica: () => void } {
  let token = new URLSearchParams(location.search).get('token') ?? '';
  // Il deposito può essere vietato dal browser: allora il link vale finché la pagina non si ricarica.
  try {
    if (token) sessionStorage.setItem(chiave, token);
    else token = sessionStorage.getItem(chiave) ?? '';
  } catch { /* vedi sopra */ }
  return { token, dimentica: () => { try { sessionStorage.removeItem(chiave); } catch { /* vedi sopra */ } } };
}
