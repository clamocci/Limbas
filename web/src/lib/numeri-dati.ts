// SPDX-License-Identifier: AGPL-3.0-or-later
// I dati della scheda «Numeri»: i tipi delle risposte (contratto-fasi1-2.md e contratto-numeri-completi.md) e le letture.
// Niente DOM: si importa anche dai test. Solo totali, mai un dato per persona.
import { api } from './traduci';
import { domandaPeriodo, oggiRoma, type Counted, type Letto, type Measure, type Periodo, type PeriodoRisposta } from './numeri';

/** Come comincia ogni risposta delle letture nuove. */
export type Intestazione = { enabled: boolean; countingSince: string | null; period: PeriodoRisposta };

export type Giorno = { day: string; visits: number; visitors: number; restarted: boolean };
export type Visite = Intestazione & {
  visits: Counted;
  visitorsPerDay: { average: number; max: number; maxDay: string | null; previousAverage: number };
  searches: Counted;
  searchesNotFoundShare: number;
  cardsOpened: Counted;
  cardsByType: { type: string; count: number }[];
  submitted: Counted;
  approved: number;
  daily: Giorno[];
  pages: { page: string; count: number }[];
  sources: { source: string; count: number; share: number }[];
  campaigns: { name: string; count: number }[];
  devices: { device: string; count: number; share: number }[];
  browserLanguages: { language: string; count: number; share: number }[];
  shares: { type: string; count: number }[];
};

export type Ricerche = Intestazione & {
  minVisitors: number;
  total: Counted;
  found: number;
  notFound: number;
  notFoundTerms: { term: string; visitors: number; searches: number; mostlyFrom: 'home' | 'archivio'; listed: boolean }[];
  otherNotFoundSearches: number;
  foundTerms: { term: string; visitors: number; searches: number; languages: string[] }[];
  byMatched: { matched: string; count: number }[];
  daily: { day: string; searches: number; notFound: number }[];
};

type Aperto = { count: number };
export type Consultazione = Intestazione & {
  sections: (Aperto & { section: string; share: number })[];
  words: (Aperto & { text: string; local: boolean; languages: string[] })[];
  sayings: (Aperto & { id: string; kind: string; text: string; language: string })[];
  daily: (Aperto & { id: string; text: string })[];
  culture: (Aperto & { id: string; title: string; kind: string })[];
  cultureBySection: { section: string; items: (Aperto & { id: string; title: string; kind: string })[] }[];
  authors: (Aperto & { id: string; name: string })[];
  languages: (Aperto & { code: string })[];
  places: (Aperto & { name: string })[];
  otherPlaces: { places: number; count: number };
  listens: { total: number; byLanguage: (Aperto & { code: string; places: (Aperto & { name: string })[] })[] };
};

/** Moduli aperti e invii contati dal server. */
export type Moduli = Intestazione & {
  opened: Counted;
  submitted: Counted;
  approved: number;
  types: { type: string; opened: number; submitted: number; approved: number; failed: number }[];
  registrationFormOpened: number;
};

type Riga = { route: string; requests: number; errors4xx: number; errors5xx: number; slow: number };
export type Tecnica = Intestazione & { rejected429: { policy: string; count: number }[]; routes: Riga[]; main: Riga[] };

type LinguaMetrica = { code: string; name: string; curators: number; decisions: number; medianSeconds: number | null; p90Seconds: number | null; pending: number; oldestPendingAt: string | null; pendingOverSevenDays: number; oldestOverSevenDaysAt: string | null };
export type Metriche = {
  period: PeriodoRisposta;
  registrations: Counted;
  confirmations: Counted;
  submissions: { total: Counted; byType: { type: string; value: number; previous: number }[] };
  decisions: { total: Counted; corrected: Counted; rejected: Counted; byType: { type: string; value: number; previous: number }[] };
  reviewTime: { median: Measure; p90: Measure };
  queue: { pending: number; oldestPendingAt: string | null; pendingOverSevenDays: number; oldestOverSevenDaysAt: string | null };
  languages: LinguaMetrica[];
  contributors: { active: Counted; new: Counted };
  voices: { submitted: Counted; approved: Counted; rejected: Counted };
  reports: { opened: Counted; closed: Counted; closedKept: Counted; closedRemoved: Counted; openNow: number };
  skippedWords: { total: Counted; top: { text: string; language: string; languageName: string; people: number }[] };
  daily: { day: string; registrations: number; confirmations: number; submissions: number; approvals: number; rejections: number }[];
  queueHistory: { day: string; pending: number }[];
  users: { total: number };
  curators: { total: number; active: number; new: number; openInvitations: number; languagesCovered: number; languagesTotal: number; withoutCurator: { code: string; name: string; pending: number }[] };
};

export type RigaArchivio = { type: string; total: number; imported: number | null; new: number; pending: number | null };
export type Archivio = {
  period: PeriodoRisposta;
  newTotal: number;
  rows: RigaArchivio[];
  daily: { day: string; forms: number; phrases: number; culture: number }[];
  formsByLanguage: { code: string; name: string; approved: number }[];
};

export async function leggiNumeri<T>(percorso: string): Promise<Letto<T>> {
  const r = await api<T>(percorso);
  if (!r.ok) return { ok: false, stato: r.status, errore: (r.data as { error?: string } | null)?.error ?? null };
  // Un 200 che non è la risposta attesa (una pagina, un corpo vuoto) è un guasto, non «niente».
  return (r.data as { period?: unknown } | null)?.period ? { ok: true, dati: r.data } : { ok: false, stato: 0, errore: null };
}

export const leggiMetriche = (p: Periodo) => leggiNumeri<Metriche>('/v1/admin/metrics' + domandaPeriodo(p));

const giorni = (da: string, a: string) => Math.round((Date.parse(a) - Date.parse(da)) / 86_400_000);
/** Meno di sette giorni di conteggio: niente andamento né confronti. */
export const pochiDati = (i: Intestazione, oggi = oggiRoma()) => i.countingSince === null || giorni(i.countingSince, oggi) < 7;
export const giorniContati = (i: Intestazione, oggi = oggiRoma()) => (i.countingSince === null ? 0 : giorni(i.countingSince, oggi) + 1);
