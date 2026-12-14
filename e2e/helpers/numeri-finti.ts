// SPDX-License-Identifier: AGPL-3.0-or-later
// Le risposte «finte» della scheda Numeri nello stato PIENO (30 giorni, i numeri del mockup-v2/b3.html), con dati interamente inventati.
// Servono agli E2E e agli scatti di confronto: l'ambiente delle prove è appena nato e conta da oggi, quindi mostrerebbe solo il primo giorno.
import type { Page } from '@playwright/test';

export const OGGI = '2026-12-14';
const DA = '2026-11-15';
const giorno = (i: number) => new Date(Date.UTC(2026, 10, 15 + i)).toISOString().slice(0, 10);
const GIORNI = Array.from({ length: 30 }, (_, i) => giorno(i));
const periodo = { from: DA, to: OGGI, days: 30, previousFrom: '2026-10-16', previousTo: '2026-11-14' };
const conta = (value: number, previous = 0, changePercent: number | null = null) => ({ value, previous, changePercent });
const intest = { enabled: true, countingSince: '2026-09-01', period: periodo };
/** Una serie deterministica che oscilla attorno a `base`, con un picco al giorno 18 (giovedì 3 dicembre). */
const serie = (base: number, picco: number, ampiezza = 0.18) => GIORNI.map((_, i) => (i === 18 ? picco : Math.round(base * (1 + ampiezza * Math.sin(i * 1.7)))));

const persone = serie(385, 1185);
const ricerche = serie(190, 500);
const nonTrovate = ricerche.map((n, i) => Math.round(n * (i < 15 ? 0.18 : 0.11) * 0.9));

export const visite = () => ({
  ...intest,
  visits: conta(20086, 18200, 10), visitorsPerDay: { average: 412, max: 1185, maxDay: '2026-12-03', previousAverage: 368 },
  searches: conta(6210, 5800, 7), searchesNotFoundShare: 14, cardsOpened: conta(9400, 8800, 7),
  cardsByType: [
    { type: 'parole', count: 5210 }, { type: 'modi', count: 1020 }, { type: 'frasi', count: 640 }, { type: 'poesie', count: 412 }, { type: 'filastrocche', count: 388 },
    { type: 'indovinelli', count: 201 }, { type: 'curiosita', count: 146 }, { type: 'autori', count: 98 }, { type: 'paesi', count: 2310 }, { type: 'ascolti', count: 1480 },
  ],
  submitted: conta(318), approved: 241,
  daily: GIORNI.map((day, i) => ({ day, visits: Math.round(persone[i]! * 1.6), visitors: persone[i]!, restarted: false })),
  pages: [{ page: 'parola', count: 7200 }, { page: 'home', count: 4310 }, { page: 'parole', count: 2430 }, { page: 'cultura', count: 900 }],
  sources: [{ source: 'diretto', count: 7600, share: 38 }, { source: 'campagna', count: 4800, share: 24 }, { source: 'ricerca', count: 3800, share: 19 }, { source: 'social', count: 2200, share: 11 }, { source: 'macondo', count: 1000, share: 5 }, { source: 'wikipedia', count: 400, share: 2 }, { source: 'altro', count: 200, share: 1 }],
  campaigns: [{ name: 'whatsapp', count: 2910 }, { name: 'volantino-cagliari', count: 812 }, { name: 'condivisione', count: 466 }, { name: 'macondo-post', count: 247 }, { name: 'altra', count: 12 }],
  devices: [{ device: 'telefono', count: 14260, share: 71 }, { device: 'computer', count: 5220, share: 26 }, { device: 'tablet', count: 600, share: 3 }],
  browserLanguages: [{ language: 'it', count: 17670, share: 88 }, { language: 'en', count: 1200, share: 6 }, { language: 'fr', count: 700, share: 3.5 }, { language: 'altro', count: 500, share: 2.5 }],
  shares: [{ type: 'whatsapp', count: 90 }, { type: 'copia', count: 75 }],
});

export const ricercheRisposta = () => ({
  ...intest, minVisitors: 3, total: conta(6210, 5800, 7), found: 5341, notFound: 869,
  notFoundTerms: [['ciabatte', 23], ['zanzara', 19], ['mattarello', 14], ['cavalletta', 9], ['sciacquone', 6]].map(([term, visitors]) => ({ term, visitors, searches: Number(visitors) + 3, mostlyFrom: 'home', listed: false })),
  otherNotFoundSearches: 412,
  foundTerms: [['casa', 212], ['acqua', 148], ['nonna', 97], ['ajo', 71], ['finestra', 54]].map(([term, visitors]) => ({ term, visitors, searches: Number(visitors) + 9, languages: ['sdc'] })),
  byMatched: [{ matched: 'italiano', count: 3525 }, { matched: 'sdc', count: 1656 }, { matched: 'piu', count: 160 }],
  daily: GIORNI.map((day, i) => ({ day, searches: ricerche[i]!, notFound: nonTrovate[i]! })),
});

const el = (n: number, nomi: string[], base: number) => nomi.map((nome, i) => ({ n: nome, count: Math.round(base * [1, 0.84, 0.6][i]!) })).slice(0, n);
export const consultazione = () => ({
  ...intest,
  sections: [{ section: 'parole', count: 10400, share: 52 }, { section: 'frasi', count: 3600, share: 18 }, { section: 'atlante', count: 3400, share: 17 }, { section: 'cultura', count: 2600, share: 13 }],
  words: el(3, ['casa', 'amore', 'luna'], 412).map((x) => ({ text: x.n, count: x.count, local: false, languages: ['sdc'] })),
  sayings: el(3, ['Chie cheret meda, perdet totu', 'Ogni pedra faghet muru', 'Cosa fatta, cabu ha'], 96).map((x, i) => ({ id: `s${i}`, kind: 'proverbio', text: x.n, language: 'src', count: x.count })),
  daily: el(3, ['Buongiorno', 'Come stai?', 'A domani'], 40).map((x, i) => ({ id: `f${i}`, text: x.n, count: x.count })),
  culture: [], authors: el(3, ['Antonio Rosa', 'Grazia Inventata', 'Pietro Esempio'], 41).map((x, i) => ({ id: `a${i}`, name: x.n, count: x.count })),
  cultureBySection: [
    { section: 'filastrocche', items: el(3, ['Sa ninna nanna de sa mama', 'Tunda tundedda', 'Ninnia ninnia'], 77).map((x, i) => ({ id: `r${i}`, title: x.n, kind: 'filastrocca', count: x.count })) },
    { section: 'indovinelli', items: el(3, ['Unu pizzinnu chi andat a s’iscola', 'Tenet dentes e no mossiat', 'Biancu che nie'], 58).map((x, i) => ({ id: `i${i}`, title: x.n, kind: 'indovinello', count: x.count })) },
    { section: 'poesie', items: el(3, ['Deus ti salvet Maria', 'A sa Sardigna', 'Su nuraghe'], 142).map((x, i) => ({ id: `p${i}`, title: x.n, kind: 'poesia', count: x.count })) },
    { section: 'curiosita', items: el(3, ['Perché si dice «ajò»', 'I nomi del vento', 'Il pane delle feste'], 49).map((x, i) => ({ id: `c${i}`, title: x.n, kind: 'curiosita', count: x.count })) },
  ],
  languages: [['sassarese', 'sdc', 1840], ['logudorese', 'src', 1612], ['gallurese', 'sdn', 1104]].map(([, code, count]) => ({ code, count })),
  places: [['Nuoro', 402], ['Sassari', 377], ['Cagliari', 351]].map(([name, count]) => ({ name, count })), otherPlaces: { places: 40, count: 800 },
  listens: { total: 1480, byLanguage: [{ code: 'sdc', count: 512, places: [{ name: 'Sassari', count: 300 }, { name: 'Sorso', count: 212 }] }, { code: 'src', count: 401, places: [{ name: 'Ozieri', count: 401 }] }, { code: 'sdn', count: 288, places: [{ name: 'Tempio', count: 288 }] }] },
});

export const moduli = () => ({
  ...intest, opened: conta(1240), submitted: conta(318), approved: 241, registrationFormOpened: 90,
  types: [['parole', 702, 196, 158], ['parola', 188, 41, 27], ['detti', 143, 38, 30], ['cultura', 96, 22, 14], ['voci', 111, 21, 12]].map(([type, opened, submitted, approved]) => ({ type, opened, submitted, approved, failed: 0 })),
});

export const tecnica = () => ({
  ...intest, rejected429: [{ policy: 'ricerca', count: 3 }],
  routes: [],
  main: [
    { route: '/v1/search', requests: 6400, errors4xx: 0, errors5xx: 1, slow: 4 }, { route: '/v1/voices/{id:guid}/audio', requests: 1520, errors4xx: 0, errors5xx: 0, slow: 9 },
    { route: '/v1/word', requests: 7180, errors4xx: 0, errors5xx: 0, slow: 0 },
  ],
});

const nuoveForme = serie(6, 9, 0.5);
export const archivio = () => ({
  period: periodo, newTotal: 304,
  rows: [['words', 3412, 27, 9], ['forms', 14860, 180, 131], ['voices', 1096, 12, 5], ['sayings', 486, 30, 8], ['phrases', 640, 8, 3], ['course', 210, 22, 6], ['poems', 84, 5, 2], ['rhymes', 156, 9, 3], ['riddles', 61, 3, 1], ['curiosities', 48, 5, 0], ['authors', 39, 2, null], ['readings', 22, 1, 1]]
    .map(([type, total, nuove, pending]) => ({ type, total, imported: null, new: nuove, pending })),
  daily: GIORNI.map((day, i) => ({ day, forms: nuoveForme[i]!, phrases: i % 3 === 0 ? 1 : 0, culture: i % 4 === 0 ? 1 : 0 })),
  formsByLanguage: [['sdc', 'Sassarese', 52], ['src', 'Sardo logudorese', 41], ['sro', 'Sardo campidanese', 38], ['sdn', 'Gallurese', 24], ['algherese', 'Algherese', 15], ['tabarchino', 'Tabarchino', 10]].map(([code, name, approved]) => ({ code, name, approved })),
});

const coda = GIORNI.map((_, i) => 118 + Math.round((i * 40) / 29));
export const metriche = () => ({
  period: periodo, generatedAt: '2026-12-14T10:00:00+00:00',
  registrations: conta(71), confirmations: conta(64),
  submissions: { total: conta(318), byType: [] }, decisions: { total: conta(279), corrected: conta(31), rejected: conta(38), byType: [] },
  reviewTime: { median: { value: 39600, previous: null }, p90: { value: 259200, previous: null } },
  queue: { pending: 158, oldestPendingAt: '2026-11-18T08:00:00+00:00', pendingOverSevenDays: 69, oldestOverSevenDaysAt: '2026-11-18T08:00:00+00:00' },
  languages: [['sdc', 'Sassarese', 3, 21600, 14], ['src', 'Sardo logudorese', 2, 86400, 22], ['sro', 'Sardo campidanese', 3, 32400, 11], ['sdn', 'Gallurese', 1, 259200, 38], ['nuorese', 'Sardo nuorese', 0, null, 31], ['algherese', 'Algherese', 2, 172800, 9], ['tabarchino', 'Tabarchino', 1, 86400, 6]]
    .map(([code, name, curators, medianSeconds, pending]) => ({ code, name, curators, decisions: 30, medianSeconds, p90Seconds: null, pending, oldestPendingAt: null, pendingOverSevenDays: 0, oldestOverSevenDaysAt: null })),
  contributors: { active: conta(57), new: conta(21) }, voices: { submitted: conta(21), approved: conta(12), rejected: conta(2), approvedSeconds: conta(0) },
  reports: { opened: conta(9), closed: conta(8), closedKept: conta(5), closedRemoved: conta(3), openNow: 4 },
  skippedWords: { total: conta(412), top: ['ombrello', 'tapparella', 'computer'].map((text) => ({ text, language: 'sdc', languageName: 'Sassarese', people: 12 })) },
  daily: GIORNI.map((day, i) => ({ day, registrations: i === 0 ? 2 : Math.round(2.4 + 1.2 * Math.sin(i)), confirmations: 2, submissions: Math.round(10.6 + 5 * Math.sin(i * 0.9)), approvals: Math.round(8 + 4 * Math.sin(i * 0.9)), rejections: 1 })),
  queueHistory: GIORNI.map((day, i) => ({ day, pending: coda[i]! })),
  users: { total: 1284 },
  curators: { total: 12, active: 11, new: 1, openInvitations: 1, languagesCovered: 6, languagesTotal: 7, withoutCurator: [{ code: 'nuorese', name: 'Sardo nuorese', pending: 31 }] },
});

/** Il primo giorno di conteggio (mockup `?stato=primo`): 37 persone oggi, tutte le visite dal link di WhatsApp o scrivendo l'indirizzo. */
export const visitePrimoGiorno = () => ({
  ...intest, countingSince: OGGI,
  visits: conta(60), visitorsPerDay: { average: 37, max: 37, maxDay: OGGI, previousAverage: 0 }, searches: conta(0), searchesNotFoundShare: 0, cardsOpened: conta(0), cardsByType: [],
  submitted: conta(0), approved: 0, daily: [{ day: OGGI, visits: 60, visitors: 37, restarted: false }], pages: [],
  sources: [{ source: 'campagna', count: 47, share: 78 }, { source: 'diretto', count: 13, share: 22 }], campaigns: [{ name: 'whatsapp', count: 47 }],
  devices: [{ device: 'telefono', count: 48, share: 80 }, { device: 'computer', count: 12, share: 20 }], browserLanguages: [], shares: [],
});

/** Il primo giorno senza ricerche, senza consultazione e senza richieste da giudicare: le tre domande che dipendono da quei dati non compaiono. */
const senzaDati: [string, () => object][] = [
  ['searches', () => ({ ...ricercheRisposta(), total: conta(0), found: 0, notFound: 0, notFoundTerms: [], foundTerms: [], otherNotFoundSearches: 0, daily: [] })],
  ['consultation', () => ({ ...consultazione(), sections: [] })],
  ['technical', () => ({ ...tecnica(), main: [] })],
];

/** Mette le risposte finte al posto di quelle del server: lo stato pieno, o (`primoGiorno`) quello di chi ha appena cominciato a contare;
 *  con `conDati` il primo giorno ha già ricerche, consultazione e richieste (compaiono subito, senza aspettare sette giorni). */
export async function conNumeriFinti(page: Page, primoGiorno = false, conDati = false): Promise<void> {
  const rotte: [string, () => object][] = [
    ['visits', primoGiorno ? visitePrimoGiorno : visite], ['contributions', moduli], ['archive', archivio],
    ...(primoGiorno && !conDati ? senzaDati : [['searches', ricercheRisposta], ['consultation', consultazione], ['technical', tecnica]] as [string, () => object][]),
  ];
  for (const [nome, corpo] of rotte) await page.route(`**/api/v1/admin/metrics/${nome}*`, (r) => r.fulfill({ json: corpo() }));
  await page.route(/\/api\/v1\/admin\/metrics(\?.*)?$/, (r) => r.fulfill({ json: metriche() }));
}
export const conNumeriPieni = (page: Page) => conNumeriFinti(page, false);

/** L'ora fissata a quella delle risposte finte: le colonne dei grafici si contano dal giorno di oggi. */
export const ORA_FINTA = new Date('2026-12-14T11:00:00+01:00');
