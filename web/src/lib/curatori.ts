// SPDX-License-Identifier: AGPL-3.0-or-later
// «Diventa curatore»: le frasi e le regole del modulo di candidatura (/contribuisci/curatore/) e della riga «Cerchiamo curatori per…»
// di /contribuisci/. Funzioni pure: la rete e il DOM stanno nelle pagine. Le lingue senza curatori le calcola il server
// (GET /v1/public/languages-needing-curators: solo codici), qui si scrivono soltanto.
import { LINGUE, NOME_LINGUA } from './lingue.ts';

export const CAMPI_CANDIDATURA = ['nome', 'cognome', 'email', 'lingue', 'paese', 'perche', 'esperienza'] as const;
export type CampoCandidatura = (typeof CAMPI_CANDIDATURA)[number];

/** Gli stessi limiti del server (CuratorApplicationEndpoints). */
export const LIMITI = { nome: 80, email: 254, perche: [20, 2000], esperienza: [20, 3000] } as const;

export const TESTI_ERRORE: Record<CampoCandidatura, string> = {
  nome: 'Scrivi il tuo nome (al massimo 80 caratteri).',
  cognome: 'Scrivi il tuo cognome (al massimo 80 caratteri).',
  email: 'Scrivi un indirizzo email valido.',
  lingue: 'Scegli almeno una lingua.',
  paese: "Scegli il paese dall'elenco, oppure lascia il campo vuoto.",
  perche: 'Raccontaci perché vuoi diventarlo (almeno 20 caratteri).',
  esperienza: 'Raccontaci la tua esperienza con la lingua (almeno 20 caratteri).',
};
/** Nome o cognome con un carattere di controllo (a capo, tabulazione, separatori di riga): il server lo rifiuta, finirebbe nell'oggetto della email. */
const CONTROLLO = /[\p{Cc}\u2028\u2029]/u;
const FORMATO = /\p{Cf}/gu;
export const NOME_CON_CONTROLLO = 'Nel nome non possono esserci a capo o altri caratteri di controllo.';
export const COGNOME_CON_CONTROLLO = 'Nel cognome non possono esserci a capo o altri caratteri di controllo.';
export const RIEPILOGO_ERRORI = 'Mancano alcune risposte: le trovi segnate sopra.';

export type Candidatura = { nome: string; cognome: string; email: string; lingue: string[]; perche: string; esperienza: string };

/** I campi sbagliati, nell'ordine del modulo. Il paese lo giudica il campo dei comuni (può non essere un comune dell'elenco). */
export function campiSbagliati(c: Candidatura): CampoCandidatura[] {
  // Come il server: da 1 a 80 caratteri, niente controllo, e non solo caratteri invisibili di formato (U+200B, U+202E…).
  const nome = (s: string) => s.trim().length >= 1 && s.trim().length <= LIMITI.nome && !CONTROLLO.test(s.trim()) && s.trim().replace(FORMATO, '').trim().length > 0;
  const lungo = (s: string, [min, max]: readonly [number, number]) => s.trim().length >= min && s.trim().length <= max;
  const email = c.email.trim();
  const sbagliati: CampoCandidatura[] = [];
  if (!nome(c.nome)) sbagliati.push('nome');
  if (!nome(c.cognome)) sbagliati.push('cognome');
  if (email.length > LIMITI.email || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) sbagliati.push('email');
  if (!c.lingue.length) sbagliati.push('lingue');
  if (!lungo(c.perche, LIMITI.perche)) sbagliati.push('perche');
  if (!lungo(c.esperienza, LIMITI.esperienza)) sbagliati.push('esperienza');
  return sbagliati;
}

/** Il testo dell'errore di un campo: per nome e cognome dice il motivo vero (un carattere di controllo non è «troppo lungo»). */
export function testoErrore(n: CampoCandidatura, c: Candidatura): string {
  if (n === 'nome' && CONTROLLO.test(c.nome.trim())) return NOME_CON_CONTROLLO;
  if (n === 'cognome' && CONTROLLO.test(c.cognome.trim())) return COGNOME_CON_CONTROLLO;
  return TESTI_ERRORE[n];
}

/** Solo i codici che sono una delle sette lingue, nell'ordine del sito: qualunque altra cosa il server mandi si scarta. */
export const soloLingueNote = (codici: unknown): string[] =>
  Array.isArray(codici) ? LINGUE.map((l) => l.code).filter((c) => codici.includes(c)) : [];

/** «il gallurese», «l'algherese»: il nome corto, come si dice parlando. */
export const conArticolo = (code: string) => {
  const n = (NOME_LINGUA[code] ?? code).toLowerCase();
  return /^[aeiou]/.test(n) ? `l'${n}` : `il ${n}`;
};

/** «il gallurese», «il gallurese e il tabarchino», «l'algherese, il gallurese e il tabarchino». */
export function elencoConArticoli(codici: string[]): string {
  const v = codici.map(conArticolo);
  return v.length < 2 ? (v[0] ?? '') : `${v.slice(0, -1).join(', ')} e ${v[v.length - 1]}`;
}

/** La nota sotto i chip; vuota se nessuna lingua manca di curatori. */
export const notaLingueSenzaCuratori = (codici: string[]) =>
  codici.length ? `Puoi sceglierne più d'una. Oggi cerchiamo soprattutto curatori per ${elencoConArticoli(codici)}.` : "Puoi sceglierne più d'una.";

/** Il messaggio dopo un invio non riuscito (il testo scritto resta nel modulo). */
export const esitoErrore = (status: number, errore?: string) =>
  status === 429 ? "Hai mandato troppe richieste in poco tempo. Riprova fra un po'."
  : status === 403 && errore === 'read_only' ? 'In questa versione di sola lettura non si possono mandare candidature.'
  : status === 413 ? 'Il testo è troppo lungo.'
  : 'Non siamo riusciti a inviare la candidatura. Riprova fra poco: quello che hai scritto è ancora qui.';
