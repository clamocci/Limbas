// SPDX-License-Identifier: AGPL-3.0-or-later
// Username e password: i controlli che il sito fa prima di scrivere al server, per dirlo subito. Le stesse regole di
// CredentialRules (server), che resta l'autorità: l'elenco delle password troppo comuni sta solo là.

export const USERNAME_MIN = 3, USERNAME_MAX = 30, PASSWORD_MIN = 10, PASSWORD_MAX = 128;

/** Lo username scritto, ripulito e in minuscolo; `null` se non è valido. */
export function usernameValido(raw: string): string | null {
  const u = raw.trim().toLowerCase();
  return /^[a-z0-9._-]{3,30}$/.test(u) ? u : null;
}

/** Un codice chiuso (lo stesso del server) o `null` se la password va bene. */
export function passwordProblema(password: string, username = '', email = ''): string | null {
  if (password.length < PASSWORD_MIN) return 'password_too_short';
  if (password.length > PASSWORD_MAX) return 'password_too_long';
  const p = password.toLowerCase();
  if (username && p === username.trim().toLowerCase()) return 'password_like_identity';
  const mail = email.trim().toLowerCase();
  if (mail && (p === mail || p === mail.split('@')[0])) return 'password_like_identity';
  return null;
}

/** Il messaggio per ogni codice d'errore che il server può dare nella registrazione, nella nuova password e nel profilo. */
export const MESSAGGI: Record<string, string> = {
  username_invalid: 'Lo username deve avere da 3 a 30 caratteri: lettere minuscole, numeri, punto, trattino e trattino basso.',
  username_taken: 'Questo username è già preso. Scegline un altro.',
  username_required: 'Scegli uno username.',
  username_fixed: 'Lo username non si cambia.',
  password_too_short: 'La password deve avere almeno 10 caratteri.',
  password_too_long: 'La password può avere al massimo 128 caratteri.',
  password_too_common: 'Questa password è troppo comune. Scegline una più difficile da indovinare, magari una frase.',
  password_like_identity: 'La password non può essere uguale al tuo username o alla tua email.',
  terms_required: 'Per continuare serve spuntare la casella sull\'età e sui dati.',
  age_required: 'Per continuare serve spuntare la casella sull\'età e sui dati.',
};

export const messaggio = (codice: string): string => MESSAGGI[codice] ?? 'Non è andata: controlla i dati e riprova.';
