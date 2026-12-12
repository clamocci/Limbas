// SPDX-License-Identifier: AGPL-3.0-or-later
// Pezzi comuni dei moduli a righe piatte («Aggiungi una parola», «Aggiungi un proverbio»): l'errore sotto il campo e il modulo spento
// per chi non è entrato. Solo textContent: niente HTML dai dati.

export const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;

/** Un errore sotto il campo (vuoto = lo toglie). Sul paese l'errore prende il posto della nota, come nel mockup. */
export function errore(id: string, testo: string) {
  $(id).textContent = testo;
  $(id).hidden = !testo;
  if (id === 'err-paese') { $('nota-paese').hidden = !!testo; $('cerca-paese').classList.toggle('err', !!testo); }
}

/**
 * Chi non è entrato vede il modulo intero, spento e in sola lettura, con l'invito a entrare in alto e «Entra per mandarlo →» al posto
 * di «Aggiungi il …» (il bottone di invio): si vede cosa si chiede prima di dare l'email. Dopo l'accesso si torna qui, con la stessa query (la forma già scritta compresa).
 */
export function spegniModulo() {
  const verso = '/entra/?next=' + encodeURIComponent(location.pathname + location.search);
  $<HTMLAnchorElement>('entra').href = verso;
  $<HTMLAnchorElement>('entra-invio').href = verso;
  $('accedi').hidden = false;
  $('modulo').hidden = false;
  $('modulo').classList.add('spento');
  $('manda').hidden = true;
  $('entra-invio').hidden = false;
  $('modulo').querySelectorAll<HTMLInputElement>('input, textarea, select, button').forEach((e) => { e.disabled = true; });
}
