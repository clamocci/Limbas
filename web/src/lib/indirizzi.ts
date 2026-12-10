// SPDX-License-Identifier: AGPL-3.0-or-later
// Gli indirizzi delle pagine di una parola. Sono due e non si confondono: `p` è una parola italiana (/parola/?p=casa),
// `s` è una parola che in italiano non ha una parola uguale (/parola/?s=…, del progetto «locali»). Una parola sarda
// scritta come una italiana non è la stessa pagina.
export const paginaParola = (testo: string, locale = false) => `/parola/?${locale ? 's' : 'p'}=${encodeURIComponent(testo)}`;

/** Il modulo «Aggiungi una parola», con la forma già scritta (da una ricerca che non trova niente). */
export const aggiungiParola = (forma = '') => '/parole/aggiungi/' + (forma.trim() ? `?forma=${encodeURIComponent(forma.trim())}` : '');
