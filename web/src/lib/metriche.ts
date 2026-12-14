// SPDX-License-Identifier: AGPL-3.0-or-later
// I segnali per contare le visite e le ricerche (GET /api/v1/m, anonimo, risposta sempre 204). Niente nel browser: nessun cookie,
// localStorage o sessionStorage. Si manda e non si aspetta: un errore non riguarda chi visita. L'esito di una ricerca, l'IP e il
// resto li vede il server; il sito manda solo quello che lui non può sapere.

export function segnale(parametri: Record<string, string>): void {
  try {
    void fetch('/api/v1/m?' + new URLSearchParams(parametri), { keepalive: true, credentials: 'same-origin' }).catch(() => {});
  } catch { /* un browser senza keepalive non conta: pazienza */ }
}

// ---- visite -------------------------------------------------------------------------------------

const PAGINE: Record<string, string> = {
  '/': 'home', '/parole/': 'parole', '/parole/parola/': 'parole', '/parola/': 'parola', '/parole/aggiungi/': 'parole-aggiungi',
  '/frasi/': 'frasi', '/frase/': 'frase', '/frasi/modo/': 'modo', '/frasi/aggiungi/': 'frasi-aggiungi', '/atlante/': 'atlante',
  '/archivio/': 'archivio', '/cultura/': 'cultura', '/cultura/filastrocche/': 'cultura-sezione', '/cultura/indovinelli/': 'cultura-sezione',
  '/cultura/poesie/': 'cultura-sezione', '/cultura/curiosita/': 'cultura-sezione', '/cultura/autori/': 'cultura-sezione',
  '/cultura/pezzo/': 'cultura-pezzo', '/cultura/autore/': 'cultura-autore', '/chi-siamo/': 'chi-siamo', '/contatti/': 'contatti',
  '/dati-aperti/': 'dati-aperti', '/profilo/': 'profilo', '/privacy/': 'privacy', '/invito/': 'invito', '/regole-sassarese/': 'regole',
};
const RADICI: [string, string][] = [
  ['/cultura/aggiungi/', 'cultura-aggiungi'], ['/contribuisci/', 'contribuisci'], ['/traduci/', 'traduci'], ['/revisione/', 'revisione'], ['/entra/', 'entra'],
];

/** Il nome della pagina da contare; null per l'amministrazione, che non si conta. */
export function paginaDi(percorso: string): string | null {
  const p = percorso.replace(/index\.html$/, '').replace(/\/?$/, '/');
  if (p.startsWith('/amministrazione/')) return null;
  return PAGINE[p] ?? RADICI.find(([radice]) => p.startsWith(radice))?.[1] ?? 'altro';
}

/** Di chi ha mandato qui si manda solo il nome del sito; «interno» se è Limbas stesso; vuoto se non si sa. */
export function provenienza(referrer: string, origine: string): string {
  try {
    const u = new URL(referrer);
    return u.origin === origine ? 'interno' : u.hostname;
  } catch { return ''; }
}

export const campagna = (da: string | null) => (da && /^[a-z0-9-]{1,30}$/.test(da) ? da : '');

/** Il collegamento da condividere o copiare, con la sua campagna. */
export function conDaCondivisione(link: string): string {
  const u = new URL(link);
  u.searchParams.set('da', 'condivisione');
  return u.toString();
}

/** Una volta per caricamento, da Base.astro. Poi toglie «da» dall'indirizzo, così non si ricopia insieme al collegamento. */
export function contaVisita(): void {
  const p = document.documentElement.dataset.pagina ?? paginaDi(location.pathname);
  if (!p) return;
  const u = new URL(location.href);
  const r = provenienza(document.referrer, location.origin);
  const da = campagna(u.searchParams.get('da'));
  segnale({ e: 'visita', p, ...(r ? { r } : {}), ...(da ? { da } : {}) });
  if (u.searchParams.has('da')) {
    u.searchParams.delete('da');
    history.replaceState(history.state, '', u.pathname + u.search + u.hash);
  }
}

// ---- ricerche -------------------------------------------------------------------------------------

export const FERMO_MS = 1500;
const cercate = new Set<string>();

/**
 * Una ricerca conta quando la persona preme Invio, apre un risultato, o il risultato resta fermo 1,5 s. `fermo` si chiama quando i
 * risultati di quel testo sono a schermo, `scrive` a ogni tasto (così un prefisso superato non parte), `adesso` per Invio e apertura.
 */
export function contaRicerche(dove: 'home' | 'archivio') {
  let attesa: ReturnType<typeof setTimeout> | undefined;
  const scrive = () => clearTimeout(attesa);
  const adesso = (testo: string) => {
    scrive();
    const q = testo.trim().slice(0, 60);
    const chiave = q.toLowerCase();
    if (q.length < 2 || cercate.has(chiave)) return;
    cercate.add(chiave);
    segnale({ e: 'ricerca', dove, q });
  };
  const fermo = (testo: string) => { scrive(); attesa = setTimeout(() => adesso(testo), FERMO_MS); };
  return { scrive, adesso, fermo };
}

// ---- filtri, moduli, condivisioni ------------------------------------------------------------------

/** Un filtro scelto dalla persona (mai letto dall'indirizzo, mai quando si toglie). */
export function contaFiltro(dove: 'atlante' | 'archivio' | 'frasi' | 'cultura', tipo: 'lingua' | 'comune' | 'categoria' | 'sezione', v: string): void {
  if (v) segnale({ e: 'filtro', dove, tipo, v });
}

export type Modulo = 'traduci' | 'frase' | 'parola' | 'modo' | 'poesia' | 'filastrocca' | 'indovinello' | 'voce' | 'corso' | 'registrazione' | 'contatti';
const moduli = new Set<Modulo>();

/** Il primo disegno di un modulo, una volta per caricamento. */
export function contaModulo(tipo: Modulo): void {
  if (moduli.has(tipo)) return;
  moduli.add(tipo);
  segnale({ e: 'modulo_aperto', tipo });
}

export const contaCondivisione = (tipo: 'immagine' | 'link') => segnale({ e: 'condividi', tipo });
