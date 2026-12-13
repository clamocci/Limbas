// SPDX-License-Identifier: AGPL-3.0-or-later
// Un invio rifiutato perché manca l'accesso (401) o il profilo (403): si dice cosa fare senza lasciare la pagina, così ciò che si è scritto resta.
import { mk } from './staff';

/** Il messaggio per 401 e 403, con il collegamento che si apre in un'altra scheda; null se l'errore è un altro. */
export function erroreAccesso(r: { status: number; data: any }): (Node | string)[] | null {
  if (r.status !== 401 && r.status !== 403) return null;
  const profilo = r.data?.error === 'profile_incomplete';
  if (r.status === 403 && !profilo) return ['Non posso accettarla da questo account. Quello che hai scritto resta qui.'];
  const a = mk('a', '', profilo ? 'Completa il profilo' : 'Entra');
  a.href = profilo ? '/profilo/' : '/entra/';
  a.target = '_blank';
  a.rel = 'noopener';
  return [profilo ? 'Manca qualcosa nel tuo profilo. ' : 'Non risulti entrato. ', a, ' (si apre un\'altra scheda), poi torna qui e premi di nuovo «Manda». Quello che hai scritto resta.'];
}
