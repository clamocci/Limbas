// SPDX-License-Identifier: AGPL-3.0-or-later
// Che cosa si fa trovare dai motori di ricerca. Ogni pagina di src/pages sta in uno solo dei tre elenchi (lo controlla
// test/indicizzazione.test.mjs): una pagina nuova non elencata resta `noindex` e fuori dalla sitemap.
// Le pagine private stanno anche in deploy/caddy/riservato.caddy (robots.txt e X-Robots-Tag): si cambiano insieme.
// Se l'indicizzazione è accesa o spenta lo decide il proxy (LIMBAS_INDICIZZA), non il sito.

/** Un solo indirizzo per pagina: vanno nella sitemap e hanno il loro `canonical` già nell'HTML. */
export const PUBBLICHE = [
  '/', '/archivio/', '/atlante/', '/frasi/', '/frasi/aggiungi/', '/parole/', '/parole/aggiungi/', '/traduci/',
  '/cultura/', '/cultura/poesie/', '/cultura/filastrocche/', '/cultura/indovinelli/', '/cultura/curiosita/', '/cultura/autori/',
  '/cultura/aggiungi/', '/cultura/aggiungi/poesia/', '/cultura/aggiungi/filastrocca/', '/cultura/aggiungi/indovinello/',
  '/contribuisci/', '/contribuisci/curatore/', '/chi-siamo/', '/contatti/', '/dati-aperti/', '/privacy/',
];

/** Un HTML solo per tante voci (?p=, ?id=): il `canonical` lo scrive lo script quando i dati arrivano (lib/seo-pagina.ts). */
export const PER_VOCE = ['/parola/', '/frase/', '/frasi/modo/', '/cultura/pezzo/', '/cultura/autore/'];

/** Pagine ancora da scrivere: aperte a chi le visita, fuori dai motori di ricerca finché non sono finite. */
export const BOZZE = ['/regole-sassarese/'];

/** Con tutto ciò che sta sotto: mai nei motori di ricerca. */
export const PRIVATE = [
  '/amministrazione/', '/revisione/', '/profilo/', '/entra/', '/invito/', '/traduci/contributi/', '/traduci/frase/', '/parole/parola/',
];
