// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { ADMIN, BASE } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';
import { conNumeriFinti, metriche, ORA_FINTA, visite } from '../helpers/numeri-finti';

// «Numeri» (Amministrazione) e «I tuoi numeri» (Revisione) sul SERVER VERO dell'ambiente delle prove, dove le statistiche per persona sono accese.
// Dati inventati: un volontario manda tre proposte, il curatore ne approva una, ne approva una correggendola e ne rifiuta una con un motivo.
// Il caso «interruttore spento», i casi «pochi dati» e gli errori di rete usano risposte SIMULATE (page.route): nell'ambiente di prova l'interruttore
// (`Numbers__ReviewerStatsEnabled`) è acceso nel compose e non si cambia da qui, e i dati degli altri non si toccano. L'interruttore spento sul server vero
// è coperto da `NumeriTests` (xUnit): le tre rotte rispondono 404 `not_enabled` e `numbersEnabled` di `/v1/review/summary` è falso.
const conOrigine = { Origin: BASE };
const GIRO = Date.now().toString(36).slice(-5) + Math.random().toString(36).slice(2, 5);
const NOME_CURATORE = `Bruno Numeri ${GIRO}`;

let contesti: BrowserContext[] = [];
let adm: Page, cur: Page, utente: Page;

test.describe.configure({ mode: 'serial' });

test.beforeAll(async ({ browser }) => {
  test.setTimeout(300_000);
  const opt = test.info().project.use;
  const nuova = async () => { const c = await browser.newContext(opt); contesti.push(c); return c.newPage(); };
  const vol = await nuova();
  await signUp(vol, 'num', { nickname: `Volontaria ${GIRO}` });
  adm = await nuova();
  await signIn(adm, ADMIN, 'Admin E2E');
  const curEmail = uniqueEmail('curnum');
  cur = await nuova();
  await signIn(cur, curEmail, NOME_CURATORE);
  await invitaCuratore(adm, cur, curEmail, 'sdc');
  utente = await nuova();
  await signUp(utente, 'plain', { nickname: `Persona ${GIRO}` });

  // tre proposte del volontario, tre decisioni del curatore
  const proposte: string[] = [];
  const testi: string[] = [];
  for (let i = 0; i < 3; i++) {
    const prossima = await (await vol.request.get('/api/v1/projects/macondo/next?language=sdc')).json() as { unit: { id: string; text: string } | null };
    expect(prossima.unit, 'serve una frase da proporre').not.toBeNull();
    testi.push(`[ESEMPIO] ${prossima.unit!.text} ${GIRO}${i}`);
    const r = await vol.request.post(`/api/v1/units/${prossima.unit!.id}/proposals`, { data: { language: 'sdc', text: testi[i] }, headers: conOrigine });
    expect(r.status(), await r.text()).toBe(201);
    proposte.push((await r.json()).id);
  }
  const decide = async (id: string, azione: string, data: object) => { const r = await cur.request.post(`/api/v1/proposals/${id}/${azione}`, { data, headers: conOrigine }); expect(r.status(), await r.text()).toBeLessThan(300); };
  await decide(proposte[0], 'approve', {});
  await decide(proposte[1], 'approve', { text: `${testi[1]} bis` });
  await decide(proposte[2], 'reject', { reason: 'Grafia' });
});

test.afterAll(async () => { for (const c of contesti) await c.close(); contesti = []; });

const senzaScorrimento = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1);

test('chi amministra: la scheda Numeri ha Contributi e Revisori in una pagina sola, il periodo e il dettaglio di una persona', async () => {
  await adm.goto('/amministrazione/');
  await expect(adm.locator('#schede a[data-scheda="numeri"]')).toHaveText('Numeri');
  await adm.locator('#schede a[data-scheda="numeri"]').click();
  await expect(adm).toHaveURL(/scheda=numeri/);
  await expect(adm.locator('#schede a[data-scheda="numeri"]')).toHaveAttribute('aria-current', 'page');

  // una pagina sola, a sezioni, con un indice: niente seconda barra di linguette
  const indice = adm.getByRole('navigation', { name: 'Sezioni dei numeri' });
  await expect(adm.locator('#contributi')).toBeVisible();
  await expect(adm.locator('#revisori')).toBeVisible();
  await expect(adm.locator('#revisori')).toContainText('I revisori, in ordine alfabetico');
  // le domande che non hanno dati non compaiono (l'ambiente delle prove conta da oggi: è il «primo giorno»): qui si guarda l'ordine di quelle sempre presenti
  const voci = (await indice.getByRole('link').allTextContents()).map((t) => t.replace(/^\d+/, '')).filter((t) => ['Persone', 'Archivio', 'Contributi e revisione', 'Iscritti e curatori', 'Revisori'].includes(t));
  expect(voci).toEqual(['Persone', 'Archivio', 'Contributi e revisione', 'Iscritti e curatori', 'Revisori']);
  await expect(adm.locator('#v-numeri .rv-schede, #v-numeri .schede')).toHaveCount(0);

  // la riga del curatore: in ordine alfabetico, con le tre decisioni di questo giro
  const riga = adm.locator('#revisori li', { hasText: NOME_CURATORE });
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('Sassarese');
  await expect(riga.locator('.nz-q')).toHaveText('3');
  await expect(riga).toContainText('1 approvata · 1 corretta · 1 rifiutata');
  // nessuna classifica: la stessa regola del server (chi ha lasciato lo staff in fondo, gli altri in ordine alfabetico), sui dati veri dell'elenco
  const elenco = await (await adm.request.get('/api/v1/admin/reviewers')).json() as { reviewers: { person: { displayName: string; left: boolean } }[] };
  const attesi = elenco.reviewers.map((r) => r.person).sort((a, b) => Number(a.left) - Number(b.left) || a.displayName.localeCompare(b.displayName, 'it', { sensitivity: 'base' })).map((p) => p.displayName.toLowerCase());
  const mostrati = await adm.locator('#revisori .nz-t b a').allInnerTexts();
  expect(mostrati.map((n) => n.toLowerCase())).toEqual(attesi);
  expect(mostrati).toContain(NOME_CURATORE);
  // il periodo sta nell'indirizzo
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await expect(adm).toHaveURL(/periodo=7g/);
  await expect(adm.getByRole('button', { name: '7 giorni' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.locator('#revisori li', { hasText: NOME_CURATORE })).toBeVisible();
  await adm.getByRole('button', { name: '12 mesi' }).click();
  await expect(adm).toHaveURL(/periodo=12m/);

  // il dettaglio di una persona sta dentro «Revisori»: si apre sempre su 12 mesi, qualunque sia il periodo dell'elenco, e si torna all'elenco com'era
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await adm.locator('#revisori li', { hasText: NOME_CURATORE }).getByRole('link', { name: NOME_CURATORE }).click();
  await expect(adm).toHaveURL(/revisore=/);
  await expect(adm).toHaveURL(/periodo=12m/);
  await expect(adm.getByRole('button', { name: '12 mesi' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.getByRole('heading', { name: NOME_CURATORE, level: 1 })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Andamento', level: 2 })).toBeVisible();
  await adm.getByRole('button', { name: '30 giorni' }).click();     // l'utente può cambiarlo
  await expect(adm.getByRole('button', { name: '30 giorni' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.getByRole('heading', { name: NOME_CURATORE, level: 1 })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Andamento' })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Per lingua' })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Con quanta cura' })).toBeVisible();
  await expect(adm.locator('.nr-tab', { hasText: 'Sassarese' }).locator('b')).toHaveText('3');
  await expect(adm.locator('.nm-come')).toContainText('Cosa vede Bruno');
  await expect(adm.locator('.nr-cambi')).toHaveCount(0);       // nessuno ha cambiato le sue approvazioni
  expect(await adm.locator('.nm-graf svg rect').count()).toBeGreaterThan(0);
  await adm.getByRole('link', { name: '← Tutti i revisori' }).click();
  await expect(adm).not.toHaveURL(/revisore=/);
  await expect(adm).toHaveURL(/periodo=7g/);                         // il periodo dell'elenco, non quello del dettaglio
  await expect(adm.getByRole('button', { name: '7 giorni' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.locator('#revisori li', { hasText: NOME_CURATORE })).toBeVisible();
});

test('Lingue e curatori: il nome di un curatore è un link che apre i suoi numeri', async () => {
  await adm.goto('/amministrazione/');
  const nome = adm.locator('#curatori a.cur-nome', { hasText: NOME_CURATORE });
  await expect(nome).toBeVisible();
  await expect(nome).toHaveAttribute('href', /scheda=numeri.*revisore=[0-9a-f-]{36}/);
  await nome.click();
  await expect(adm).toHaveURL(/scheda=numeri.*revisore=/);
  await expect(adm.locator('#v-numeri')).toContainText(NOME_CURATORE);
});

test('a 1440 e a 390 nessuno scorrimento orizzontale: elenco e dettaglio', async () => {
  for (const [w, h] of [[1440, 900], [390, 844]] as const) {
    await adm.setViewportSize({ width: w, height: h });
    await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
    await expect(adm.locator('#revisori li', { hasText: NOME_CURATORE })).toBeVisible();
    expect(await senzaScorrimento(adm), `elenco a ${w}`).toBe(true);
    await adm.locator('#revisori li', { hasText: NOME_CURATORE }).getByRole('link', { name: NOME_CURATORE }).click();
    await expect(adm.getByRole('heading', { name: 'Con quanta cura' })).toBeVisible();
    expect(await senzaScorrimento(adm), `dettaglio a ${w}`).toBe(true);
  }
  await cur.setViewportSize({ width: 390, height: 844 });
  await cur.goto('/revisione/numeri/');
  await expect(cur.getByRole('heading', { name: 'I tuoi numeri' })).toBeVisible();
  await expect(cur.locator('.nm-cifra').first()).toBeVisible();
  expect(await senzaScorrimento(cur), 'I tuoi numeri a 390').toBe(true);
  await cur.setViewportSize({ width: 1440, height: 900 });
  expect(await senzaScorrimento(cur), 'I tuoi numeri a 1440').toBe(true);
});

test('il curatore non vede la scheda Numeri, e vede solo «I tuoi numeri» della propria lingua', async () => {
  await cur.goto('/amministrazione/?scheda=numeri');
  await expect(cur.locator('#errore')).toHaveText('Questa pagina è solo per chi amministra.');
  await expect(cur.locator('#schede')).toBeHidden();
  expect((await cur.request.get('/api/v1/admin/metrics')).status()).toBe(403);
  expect((await cur.request.get('/api/v1/admin/reviewers')).status()).toBe(403);

  await cur.goto('/revisione/?lingua=sdc');
  const voce = cur.getByRole('link', { name: 'I tuoi numeri' });
  await expect(voce).toBeVisible();
  await voce.click();
  await expect(cur).toHaveURL(/\/revisione\/numeri\/$/);
  await expect(cur.getByRole('heading', { name: 'I tuoi numeri', level: 1 })).toBeVisible();
  await expect(cur.locator('.nm-cifra', { hasText: 'Ne hai decise' }).locator('.n')).toHaveText('3');
  await expect(cur.locator('.nm-cifra', { hasText: 'Ne hai decise' })).toContainText('1 approvata · 1 corretta · 1 rifiutata');
  await expect(cur.locator('.nm-cifra', { hasText: 'In attesa nelle tue lingue' })).toBeVisible();
  await expect(cur.getByRole('heading', { name: 'Le tue settimane' })).toBeVisible();
  await expect(cur.locator('.nr-tab:not(.testa)')).toHaveCount(1);
  await expect(cur.locator('.nr-tab:not(.testa)')).toContainText('Sassarese');
  await expect(cur.getByRole('heading', { name: 'Cosa contiamo, e cosa no' })).toBeVisible();
  // mai i numeri o i nomi di altri
  const testo = await cur.locator('#pagina').innerText();
  expect(testo).not.toContain('Admin E2E');
  expect(testo).not.toContain(`Volontaria ${GIRO}`);
  await expect(cur.locator('.nr-riga')).toHaveCount(0);
  await cur.getByRole('button', { name: '7 giorni' }).click();
  await expect(cur).toHaveURL(/periodo=7g/);
  await expect(cur.locator('.nm-cifra', { hasText: 'Ne hai decise' }).locator('.n')).toHaveText('3');
  // l'API risponde solo con le sue cose
  const mie = await (await cur.request.get('/api/v1/review/me/numbers')).json();
  expect(JSON.stringify(mie)).not.toContain('Admin E2E');
  for (const l of mie.languages) if (l.curators < 3) expect(l.decisionsByStaff).toBeNull();
});

test('una persona qualunque non vede niente: 403 dalle rotte e nessuna scheda', async () => {
  expect((await utente.request.get('/api/v1/admin/metrics')).status()).toBe(403);
  expect((await utente.request.get('/api/v1/admin/reviewers')).status()).toBe(403);
  expect((await utente.request.get('/api/v1/review/me/numbers')).status()).toBe(403);
  await utente.goto('/amministrazione/?scheda=numeri');
  await expect(utente.locator('#errore')).toHaveText('Questa pagina è solo per chi amministra.');
  await expect(utente.locator('#v-numeri')).toBeEmpty();
  await utente.goto('/revisione/numeri/');
  await expect(utente.getByText("Qui non c'è ancora niente da mostrare.")).toBeVisible();
  await expect(utente.locator('.nm-cifra')).toHaveCount(0);
});

test('con le statistiche per persona spente: una riga chiara, niente Revisori e niente voce per il curatore', async () => {
  const spento = { status: 404, contentType: 'application/json', body: JSON.stringify({ error: 'not_enabled' }) };
  await adm.route('**/api/v1/admin/reviewers**', (r) => r.fulfill(spento));
  await adm.goto('/amministrazione/?scheda=numeri');
  await expect(adm.locator('#contributi')).toBeVisible();
  await expect(adm.getByText('Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.')).toBeVisible();
  await expect(adm.locator('#revisori')).toHaveCount(0);
  await expect(adm.getByRole('navigation', { name: 'Sezioni dei numeri' }).getByRole('link', { name: 'Revisori' })).toBeHidden();
  await adm.goto('/amministrazione/?scheda=numeri&revisore=00000000-0000-0000-0000-000000000001');
  await expect(adm.getByText('Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.')).toBeVisible();
  await adm.unroute('**/api/v1/admin/reviewers**');

  // la voce della Revisione segue `numbersEnabled` di /review/summary (qui simulato falso); la pagina riceve il 404 dei numeri
  await cur.route('**/api/v1/review/summary*', async (r) => { const vera = await (await r.fetch()).json(); await r.fulfill({ json: { ...vera, numbersEnabled: false } }); });
  await cur.route('**/api/v1/review/me/numbers*', (r) => r.fulfill(spento));
  await cur.goto('/revisione/?lingua=sdc');
  await expect(cur.locator('#testa')).toBeVisible();
  await expect(cur.getByRole('link', { name: 'I tuoi numeri' })).toBeHidden();
  await cur.goto('/revisione/numeri/');
  await expect(cur.getByText("Qui non c'è ancora niente da mostrare.")).toBeVisible();
  await expect(cur.locator('.nm-cifra')).toHaveCount(0);
  await cur.unroute('**/api/v1/review/me/numbers*');
  await cur.unroute('**/api/v1/review/summary*');
});

const dodiciSettimaneAZero = () => Array.from({ length: 12 }, (_, i) => ({ start: new Date(Date.UTC(2026, 8, 21) + i * 7 * 86_400_000).toISOString().slice(0, 10), decisions: 0 }));
const periodoFinto = { from: '2026-12-06', to: '2026-12-12', days: 7, previousFrom: '2026-11-29', previousTo: '2026-12-05' };
const conteggio = (value = 0) => ({ value, previous: 0, changePercent: null });
const metricheVuote = (languages: object[] = []) => ({
  period: periodoFinto, generatedAt: '2026-12-12T10:00:00+00:00', registrations: conteggio(), confirmations: conteggio(),
  submissions: { total: conteggio(), byType: [] }, decisions: { total: conteggio(), corrected: conteggio(), rejected: conteggio(), byType: [] },
  reviewTime: { median: { value: null, previous: null }, p90: { value: null, previous: null } },
  queue: { pending: 0, oldestPendingAt: null, pendingOverSevenDays: 0, oldestOverSevenDaysAt: null }, languages,
  contributors: { active: conteggio(), new: conteggio() }, voices: { submitted: conteggio(), approved: conteggio(), rejected: conteggio(), approvedSeconds: conteggio() }, daily: [],
  reports: { opened: conteggio(), closed: conteggio(), closedKept: conteggio(), closedRemoved: conteggio(), openNow: 0 },
  skippedWords: { total: conteggio(), top: [] }, queueHistory: [], users: { total: 0 },
  curators: { total: 0, active: 0, new: 0, openInvitations: 0, languagesCovered: 0, languagesTotal: 7, withoutCurator: [] },
});

/** Nessun modulo aperto: senza, la sezione Contributi disegnerebbe l'imbuto dai dati veri dell'ambiente. */
const moduliVuoti = () => ({
  enabled: true, countingSince: null, period: periodoFinto,
  opened: conteggio(), submitted: conteggio(), approved: 0, types: [], registrationFormOpened: 0,
});

test('pochi dati: contributi vuoti e una persona senza decisioni dicono la cosa giusta, senza grafici vuoti', async () => {
  const periodo = { from: '2026-12-06', to: '2026-12-12', days: 7, previousFrom: '2026-11-29', previousTo: '2026-12-05' };
  const c = (value = 0) => ({ value, previous: 0, changePercent: null });
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ json: {
    period: periodo, generatedAt: '2026-12-12T10:00:00+00:00', registrations: c(), confirmations: c(),
    submissions: { total: c(), byType: [] }, decisions: { total: c(), corrected: c(), rejected: c(), byType: [] },
    reviewTime: { median: { value: null, previous: null }, p90: { value: null, previous: null } },
    queue: { pending: 0, oldestPendingAt: null, pendingOverSevenDays: 0, oldestOverSevenDaysAt: null }, languages: [],
    contributors: { active: c(), new: c() }, voices: { submitted: c(), approved: c(), rejected: c(), approvedSeconds: c() }, daily: [],
    reports: { opened: c(), closed: c(), closedKept: c(), closedRemoved: c(), openNow: 0 }, skippedWords: { total: c(), top: [] }, queueHistory: [], users: { total: 0 },
    curators: { total: 0, active: 0, new: 0, openInvitations: 0, languagesCovered: 0, languagesTotal: 7, withoutCurator: [] },
  } }));
  await adm.route('**/api/v1/admin/metrics/contributions*', (r) => r.fulfill({ json: moduliVuoti() }));
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g');
  await expect(adm.locator('#contributi')).toContainText('0 contributi inviati, 0 approvati');
  await expect(adm.locator('#contributi .nz-gr')).toHaveCount(0);                 // niente grafico vuoto
  await expect(adm.locator('#revisori')).toContainText('I revisori, in ordine alfabetico');   // l'elenco vero resta
  await adm.unroute('**/api/v1/admin/metrics*');
  await adm.unroute('**/api/v1/admin/metrics/contributions*');

  const nessuna = { total: 0, approved: 0, corrected: 0, rejected: 0, previousTotal: 0, changePercent: null, medianAgeSeconds: null, p90AgeSeconds: null, previousMedianAgeSeconds: null };
  await adm.route('**/api/v1/admin/reviewers/*', (r) => r.fulfill({ json: {
    period: periodo, generatedAt: '2026-12-12T10:00:00+00:00',
    person: { userId: 'x', displayName: 'Persona Inventata', left: false, former: false, suspended: false, languages: [{ code: 'sdc', name: 'Sassarese', since: '2026-12-10T00:00:00+00:00' }] },
    decisions: nessuna, activeDays: 0, lastDecisionAt: null, lastActivityAt: null, byMonth: [], byLanguage: [], byType: [],
    other: { reportsClosed: { total: 0, kept: 0, removed: 0 }, formsCorrected: 0, voices: { total: 0, kept: 0, notKept: 0 }, courseChoices: 0, annulled: 0 },
    care: { rejectionsWithReadyReason: 0, rejectionsWithWrittenReason: 0, selfDecided: 0 },
    changedAfter: { count: 0, approvals: 0, percent: null, items: [], more: 0 }, weeks: [],
  } }));
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g&revisore=00000000-0000-0000-0000-000000000002');
  await expect(adm.getByRole('heading', { name: 'Persona Inventata', level: 1 })).toBeVisible();
  await expect(adm.getByText('Persona Inventata non ha ancora decisioni nel periodo scelto.')).toBeVisible();
  await expect(adm.locator('.nm-graf')).toHaveCount(0);
  await expect(adm.locator('.nm-come')).toContainText('Cosa vede Persona');
  await adm.unroute('**/api/v1/admin/reviewers/*');

  // il curatore con decisionsByStaff nullo: la riga non c'è
  await cur.route('**/api/v1/review/me/numbers*', (r) => r.fulfill({ json: {
    period: periodo, generatedAt: '2026-12-12T10:00:00+00:00', decisions: nessuna, activeDays: 0, lastDecisionAt: null, byLanguage: [], weeks: dodiciSettimaneAZero(),
    languages: [{ code: 'sdc', name: 'Sassarese', pending: 14, oldestPendingAt: '2026-12-05T08:00:00+00:00', curators: 2, decisionsByStaff: null }],
    changedAfter: { count: 0, approvals: 0, items: [], more: 0 }, annulled: 0,
  } }));
  await cur.goto('/revisione/numeri/?periodo=7g');
  await expect(cur.locator('.nm-cifra', { hasText: 'In attesa nelle tue lingue' })).toContainText('14 sassarese');
  await expect(cur.getByText(/di tutto lo staff/)).toHaveCount(0);
  await expect(cur.getByText(/non hai ancora deciso niente/)).toBeVisible();
  // dodici settimane a zero (com'è davvero la risposta del server): niente grafico vuoto, una riga «da qui in poi»
  await expect(cur.locator('.nm-graf')).toHaveCount(0);
  await expect(cur.getByText(/Da qui in poi i numeri crescono decisione dopo decisione/)).toBeVisible();
  await cur.unroute('**/api/v1/review/me/numbers*');
});

test('periodo vuoto ma con una coda arretrata: «in attesa adesso» e «da più di 7 giorni» restano', async () => {
  const lingua = { code: 'sdc', name: 'Sassarese', curators: 2, decisions: 0, medianSeconds: null, p90Seconds: null, pending: 1234, oldestPendingAt: '2026-11-20T08:00:00+00:00', pendingOverSevenDays: 12000, oldestOverSevenDaysAt: '2026-11-20T08:00:00+00:00' };
  const coda = { pending: 1234, oldestPendingAt: '2026-11-20T08:00:00+00:00', pendingOverSevenDays: 12000, oldestOverSevenDaysAt: '2026-11-20T08:00:00+00:00' };
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ json: { ...metricheVuote([lingua]), queue: coda } }));
  await adm.route('**/api/v1/admin/metrics/contributions*', (r) => r.fulfill({ json: moduliVuoti() }));
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g');
  await expect(adm.locator('#contributi')).toContainText('0 contributi inviati, 0 approvati');
  const riga = adm.locator('#contributi .nz-el li', { hasText: 'In attesa adesso' });
  await expect(riga).toContainText('12.000 da più di 7 giorni, la più vecchia dal 20 novembre');
  await expect(riga.locator('.nz-q')).toHaveText('1.234');
  await adm.unroute('**/api/v1/admin/metrics*');
  await adm.unroute('**/api/v1/admin/metrics/contributions*');
});

test("un indirizzo manomesso (revisore=. o non un guid) dà un messaggio e il ritorno all'elenco, senza chiamare il server", async () => {
  let chiamate = 0;
  await adm.route('**/api/v1/admin/reviewers/*', (r) => { chiamate++; return r.continue(); });
  for (const brutto of ['.', 'non-un-guid', '../x']) {
    await adm.goto(`/amministrazione/?scheda=numeri&periodo=7g&elenco=7g&revisore=${encodeURIComponent(brutto)}`);
    await expect(adm.getByText('Questa persona non risulta fra i revisori.')).toBeVisible();
    await expect(adm.getByRole('link', { name: '← Tutti i revisori' })).toHaveAttribute('href', /periodo=7g/);
  }
  expect(chiamate).toBe(0);
  await adm.unroute('**/api/v1/admin/reviewers/*');
  // un 200 con un corpo che non è il dettaglio: messaggio gestito
  await adm.route('**/api/v1/admin/reviewers/*', (r) => r.fulfill({ json: { person: null } }));
  await adm.goto('/amministrazione/?scheda=numeri&revisore=00000000-0000-0000-0000-000000000003');
  await expect(adm.getByText('Non riesco a leggere questi numeri. Riprova fra poco.')).toBeVisible();
  await adm.unroute('**/api/v1/admin/reviewers/*');
});

test('un 403 a metà pagina ferma tutto (niente selettore, niente «Carico…»); una sezione con risposta storta non blocca le altre', async () => {
  let ferma = false;
  await adm.route('**/api/v1/admin/metrics*', (r) => ferma ? r.fulfill({ status: 403, json: { error: 'not_admin' } }) : r.continue());
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  await expect(adm.locator('#revisori')).toContainText('I revisori, in ordine alfabetico');
  ferma = true;
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await expect(adm.locator('#errore')).toHaveText('Questa pagina è solo per chi amministra.');
  await expect(adm.locator('.nz-periodo')).toHaveCount(0);
  await expect(adm.getByText('Carico…')).toHaveCount(0);
  await adm.unroute('**/api/v1/admin/metrics*');

  // 200 non JSON sulle metriche: Revisori resta, Contributi dice che non riesce a leggere
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ status: 200, contentType: 'text/html', body: '<html></html>' }));
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  await expect(adm.locator('#contributi')).toContainText('Non riesco a leggere questi numeri.');
  await expect(adm.locator('#revisori')).toContainText('I revisori, in ordine alfabetico');
  await expect(adm.locator('#revisori li', { hasText: NOME_CURATORE })).toBeVisible();
  await adm.unroute('**/api/v1/admin/metrics*');

  // un 404 not_enabled delle metriche (che non sono per persona) non vale «statistiche spente»
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ status: 404, json: { error: 'not_enabled' } }));
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  await expect(adm.locator('#contributi')).toContainText('Non riesco a leggere questi numeri.');
  await expect(adm.getByText('Le statistiche per persona sono spente')).toHaveCount(0);
  await adm.unroute('**/api/v1/admin/metrics*');
});

test('«I tuoi numeri»: un errore dopo il cambio di periodo lascia il selettore e permette di riprovare', async () => {
  let rotto = false;
  await cur.route('**/api/v1/review/me/numbers*', (r) => rotto ? r.abort() : r.continue());
  await cur.goto('/revisione/numeri/?periodo=30g');
  await expect(cur.locator('.nm-cifra', { hasText: 'Ne hai decise' })).toBeVisible();
  rotto = true;
  await cur.getByRole('button', { name: '7 giorni' }).click();
  await expect(cur.getByText('Non riesco a leggere i tuoi numeri.')).toBeVisible();
  await expect(cur.getByRole('button', { name: '12 mesi' })).toBeVisible();     // il selettore resta
  rotto = false;
  await cur.getByRole('button', { name: 'Riprova' }).click();
  await expect(cur.locator('.nm-cifra', { hasText: 'Ne hai decise' }).locator('.n')).toHaveText('3');
  await cur.unroute('**/api/v1/review/me/numbers*');
});

test("dettaglio con 13 mesi e una persona senza nome: l'anno dove serve, niente «Cosa vede Una», testi neutri, riassunto del grafico", async () => {
  const mesi = ['2025-12', '2026-01', '2026-02', '2026-03', '2026-04', '2026-05', '2026-06', '2026-07', '2026-08', '2026-09', '2026-10', '2026-11', '2026-12'];
  const dec = { total: 4, approved: 3, corrected: 1, rejected: 0, previousTotal: 0, changePercent: null, medianAgeSeconds: 3600, p90AgeSeconds: 7200, previousMedianAgeSeconds: null };
  await adm.route('**/api/v1/admin/reviewers/*', (r) => r.fulfill({ json: {
    period: periodoFinto, generatedAt: '2026-12-12T10:00:00+00:00',
    person: { userId: 'x', displayName: 'una persona senza nome', left: false, former: false, suspended: false, languages: [] },
    decisions: dec, activeDays: 2, lastDecisionAt: '2026-12-10T10:00:00+00:00', lastActivityAt: null,
    byMonth: mesi.map((month, i) => ({ month, approved: i === 12 ? 4 : 0, corrected: 0, rejected: 0 })), byLanguage: [], byType: [],
    other: { reportsClosed: { total: 0, kept: 0, removed: 0 }, formsCorrected: 0, voices: { total: 0, kept: 0, notKept: 0 }, courseChoices: 0, annulled: 12345 },
    care: { rejectionsWithReadyReason: 0, rejectionsWithWrittenReason: 0, selfDecided: 0 },
    changedAfter: { count: 0, approvals: 0, percent: null, items: [], more: 0 }, weeks: [],
  } }));
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&revisore=00000000-0000-0000-0000-000000000004');
  await expect(adm.getByRole('heading', { name: 'Una persona senza nome', level: 1 })).toBeVisible();
  await expect(adm.locator('.nm-x span')).toHaveText(['dic 2025', 'mar', 'giu', 'set', 'dic 2026']);
  await expect(adm.locator('.nm-graf')).toHaveAttribute('aria-label', /dicembre 2026: 4 decisioni/);
  await expect(adm.getByRole('heading', { name: 'Cosa vede questa persona' })).toBeVisible();
  await expect(adm.getByText('Annullate subito dopo dalla stessa persona')).toBeVisible();
  await expect(adm.locator('#revisore-altro')).toContainText('12.345');
  expect(await adm.locator('#v-numeri').innerText()).not.toMatch(/da lei|collegata|collegato/);
  await adm.unroute('**/api/v1/admin/reviewers/*');
});

// ---- la scheda come nel mockup-v2/b3.html -------------------------------------------------------------------------------------------
// Stato pieno con risposte simulate (i numeri del mockup: l'ambiente delle prove conta da oggi), primo giorno con quelle simulate e con il server vero.
// NUMERI_SCATTI=<cartella> salva gli scatti di confronto (solo Chromium headless di Playwright).
const SCATTI = process.env.NUMERI_SCATTI;
const grandezze = [[1440, 900], [390, 844]] as const;
const dentroLaPagina = async (page: Page, w: number) => {
  const largo = await page.evaluate(() => [...document.querySelectorAll('#v-numeri *')].filter((e) => !e.closest('.nz-indice') && e.getBoundingClientRect().right > document.documentElement.clientWidth + 1).slice(0, 4).map((e) => `${e.tagName}.${e.className}<${e.parentElement?.className}>${(e.textContent ?? "").slice(0, 20)}`));
  expect(await senzaScorrimento(page), `nessuno scorrimento orizzontale a ${w}: ${largo.join(' | ')} sw=${await page.evaluate(() => document.documentElement.scrollWidth)}`).toBe(true);
  // le note stanno a 11px
  const note = await page.locator('#v-numeri .nz-nota').evaluateAll((els) => els.map((e) => getComputedStyle(e).fontSize));
  expect(note.length).toBeGreaterThan(0);
  for (const f of note) expect(f).toBe('11px');
};
const scatta = async (page: Page, nome: string) => {
  if (!SCATTI) return;
  await page.screenshot({ path: `${SCATTI}/${nome}.png`, fullPage: true });
  await page.addStyleTag({ content: 'header, .testa { position: static !important }' });
  for (const el of await page.locator('#v-numeri section.nz-dom').all()) await el.screenshot({ path: `${SCATTI}/${nome}-${await el.getAttribute('id')}.png` });
};

test('stato pieno: le domande del mockup, con i loro numeri, a 1440 e a 390', async () => {
  await adm.clock.setFixedTime(ORA_FINTA);
  await conNumeriFinti(adm);
  for (const [w, h] of grandezze) {
    await adm.setViewportSize({ width: w, height: h });
    await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
    const numeri = adm.locator('#v-numeri');
    await expect(numeri.locator('#persone')).toBeVisible();
    // l'indice e l'ordine delle domande
    const indice = (await numeri.getByRole('navigation', { name: 'Sezioni dei numeri' }).getByRole('link').allTextContents());
    expect(indice.slice(0, 8)).toEqual(['1Persone', '2Cosa guardano', '3Ricerche', '4Archivio', '5Contributi e revisione', '6Iscritti e curatori', '7Da dove arrivano', '8Il sito']);
    // 1
    await expect(numeri.locator('#persone .nz-cnt-periodo .nz-big')).toHaveText('412');
    await expect(numeri.locator('#persone .nz-oggi')).toContainText('persone, finora');
    await expect(numeri.locator('#persone')).toContainText('Nei 30 giorni prima erano 368: 12 su 100 in più. Il giorno con più persone è stato giovedì 3 dicembre: 1.185.');
    await expect(numeri.locator('#persone .nz-media')).toContainText('media 412');
    await expect(numeri.locator('#persone .nz-colonne i.nz-top')).toHaveCount(1);
    await expect(numeri.locator('#persone .nz-cifre')).toContainText('20.086visite');
    await expect(numeri.locator('#persone .nz-cifre')).toContainText('1.480voci ascoltate');
    // 2
    await expect(numeri.locator('#guardano .nz-r')).toHaveText('Soprattutto le parole');
    await expect(numeri.locator('#guardano .nz-s')).toContainText('Metà delle pagine viste sono parole.');
    await expect(numeri.locator('#guardano .nz-tipo')).toHaveCount(12);
    await expect(numeri.locator('#guardano .nz-tipo', { hasText: 'Parole' }).first()).toContainText('5.210 aperte');
    await expect(numeri.locator('#guardano .nz-tipo', { hasText: 'Pagine del sito' })).toContainText('Scheda di una parola');
    // 3
    await expect(numeri.locator('#cercano .nz-r')).toHaveText('14 ricerche su 100 non trovano niente');
    await expect(numeri.locator('#cercano .nz-az li')).toHaveCount(5);
    await expect(numeri.locator('#cercano .nz-az li').first().getByRole('link', { name: 'Aggiungi alle parole' })).toHaveAttribute('href', '/parole/aggiungi/?it=ciabatte');
    await expect(numeri.locator('#cercano .nz-cifre')).toContainText('66%trovate in italiano');
    await expect(numeri.locator('#cercano')).toContainText('almeno 3 persone diverse');
    // 4
    await expect(numeri.locator('#archivio .nz-r')).toHaveText('304 cose nuove in 30 giorni');
    await expect(numeri.locator('#archivio .nz-tab tbody tr')).toHaveCount(12);
    await expect(numeri.locator('#archivio .nz-tab tbody tr', { hasText: 'Forme nelle sette lingue' })).toContainText('+180');
    await expect(numeri.locator('#archivio .nz-bo li')).toHaveCount(7);
    await expect(numeri.locator('#archivio .nz-bo li', { hasText: 'Sardo nuorese' })).toContainText('nessun curatore · 31 in attesa');
    // 5
    await expect(numeri.locator('#contributi .nz-r')).toHaveText('318 contributi inviati, 241 approvati');
    await expect(numeri.locator('#contributi .nz-passi')).toContainText('1.240moduli aperti');
    await expect(numeri.locator('#contributi .nz-tab tbody tr.nz-tot')).toContainText('1.240');
    await expect(numeri.locator('#contributi .nz-bo li .nz-acc')).toHaveCount(1);                 // solo la lingua più lenta
    await expect(numeri.locator('#contributi .nz-el li', { hasText: 'Segnalazioni' })).toContainText('8 chiuse: 5 lasciate, 3 forme tolte · 4 ancora aperte');
    await expect(numeri.locator('#contributi .nz-el li', { hasText: 'In attesa adesso' })).toContainText('69 da più di 7 giorni, la più vecchia dal 18 novembre');
    // 6
    await expect(numeri.locator('#iscritti .nz-r')).toHaveText('71 nuove iscritte');
    await expect(numeri.locator('#iscritti .nz-cifre')).toContainText('1.284iscritti in tutto');
    await expect(numeri.locator('#iscritti .nz-el li', { hasText: 'Lingue senza curatore' })).toContainText('sardo nuorese: 31 proposte aspettano');
    // 7
    await expect(numeri.locator('#arrivano .nz-r')).toHaveText('Quasi 4 su 10 vengono da soli');
    await expect(numeri.locator('#arrivano .nz-una i')).toHaveCount(6);
    await expect(numeri.locator('#arrivano')).toContainText('Link condivisi (WhatsApp, volantini…)');
    await expect(numeri.locator('#arrivano')).toContainText('Volantino di Cagliari');
    // 8
    await expect(numeri.locator('#sito .nz-r')).toContainText('Sì: 1 errore ogni');
    await expect(numeri.locator('#sito .nz-el li')).toHaveCount(3);
    await expect(numeri.locator('#sito')).toContainText('3 richieste fermate perché troppo frequenti.');
    // il piede
    await expect(numeri.getByRole('link', { name: 'Scarica i numeri (CSV)' })).toHaveAttribute('href', /\/api\/v1\/admin\/metrics\.csv\?from=2026-11-15&to=2026-12-14/);
    await dentroLaPagina(adm, w);
    await scatta(adm, `pieno-${w}`);
    // i periodi cambiano il titolo e le colonne
    await adm.getByRole('button', { name: '7 giorni' }).click();
    await expect(numeri.locator('#persone .nz-colonne i')).toHaveCount(7);
    await adm.getByRole('button', { name: '12 mesi' }).click();
    await expect(numeri.locator('#persone .nz-colonne i')).toHaveCount(4);   // si disegna solo da quando si conta (1 settembre)
    await dentroLaPagina(adm, w);
    await adm.getByRole('button', { name: '30 giorni' }).click();
  }
  await adm.unrouteAll({ behavior: 'ignoreErrors' });
});

test('primo giorno (risposte simulate): solo le domande che hanno dati, a 1440 e a 390', async () => {
  await adm.clock.setFixedTime(ORA_FINTA);
  await conNumeriFinti(adm, true);
  for (const [w, h] of grandezze) {
    await adm.setViewportSize({ width: w, height: h });
    await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
    const numeri = adm.locator('#v-numeri');
    await expect(numeri.locator('#persone')).toBeVisible();
    const indice = await numeri.getByRole('navigation', { name: 'Sezioni dei numeri' }).getByRole('link').allTextContents();
    expect(indice.slice(0, 5)).toEqual(['1Persone', '2Archivio', '3Contributi e revisione', '4Iscritti e curatori', '5Da dove arrivano']);
    for (const nascosta of ['guardano', 'cercano', 'sito']) await expect(numeri.locator(`#${nascosta}`)).toHaveCount(0);
    await expect(numeri.locator('#persone .nz-oggi .nz-big')).toHaveText('37');
    await expect(numeri.locator('#persone .nz-cnt-periodo')).toContainText('al giorno, da domani');
    await expect(numeri.locator('#persone')).toContainText('persone, finora');
    await expect(numeri.locator('#persone')).toContainText('Contiamo le visite da stamattina, 14 dicembre.');
    await expect(numeri.locator('#persone')).toContainText('Da qui in poi i numeri delle visite crescono da soli');
    await expect(numeri.locator('#persone')).toContainText('?da=whatsapp');
    await expect(numeri.locator('#persone .nz-colonne')).toHaveCount(0);
    await expect(numeri.locator('#archivio .nz-s')).toHaveText('Questi numeri vengono dall’archivio, non dalle visite: ci sono già tutti.');
    await expect(numeri.locator('#contributi .nz-s')).toContainText('Quanti moduli si aprono lo contiamo da oggi.');
    await expect(numeri.locator('#contributi .nz-passi span')).toHaveCount(3);                    // inviati → approvati
    await expect(numeri.locator('#contributi .nz-tab')).toHaveCount(0);
    await expect(numeri.locator('#iscritti .nz-cifre')).toContainText('12curatori');
    await expect(numeri.locator('#iscritti .nz-el')).toHaveCount(0);
    await expect(numeri.locator('#arrivano .nz-r')).toHaveText('Quasi tutti dal link di WhatsApp');
    await expect(numeri.locator('#arrivano .nz-s')).toHaveText('8 su 10 dal telefono.');
    await expect(numeri.locator('#arrivano .nz-leg li')).toHaveText(['Link condivisi (WhatsApp)78%', 'Scrivono l\'indirizzo22%']);
    await dentroLaPagina(adm, w);
    await scatta(adm, `primo-${w}`);
  }
  await adm.unrouteAll({ behavior: 'ignoreErrors' });
});

test('primo giorno con dati: Cosa guardano, Ricerche e Il sito compaiono subito, senza aspettare sette giorni', async () => {
  await adm.clock.setFixedTime(ORA_FINTA);
  await conNumeriFinti(adm, true, true);
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  const numeri = adm.locator('#v-numeri');
  await expect(numeri.locator('#persone')).toContainText('persone, finora');         // il primo giorno resta per ciò che non ha dati
  for (const id of ['guardano', 'cercano', 'sito']) await expect(numeri.locator(`#${id}`)).toBeVisible();
  // niente promessa di elenchi nel CSV: il nome del tipo non è un link e la nota non c'è
  await expect(numeri.locator('#guardano .nz-tipo h3 a')).toHaveCount(0);
  await expect(numeri.locator('#guardano')).not.toContainText('file CSV');
  await expect(numeri.getByText('Non riesco a leggere questi numeri.')).toHaveCount(0);
  await adm.unrouteAll({ behavior: 'ignoreErrors' });
});

test('una risposta più vecchia del previsto (campi nuovi assenti) spegne solo la sua domanda', async () => {
  await adm.clock.setFixedTime(ORA_FINTA);
  await conNumeriFinti(adm);
  const { queueHistory, curators, ...metricheVecchie } = metriche();
  const { cardsByType, ...visiteVecchie } = visite();
  void queueHistory; void curators; void cardsByType;
  await adm.route(/\/api\/v1\/admin\/metrics(\?.*)?$/, (r) => r.fulfill({ json: metricheVecchie }));
  await adm.route('**/api/v1/admin/metrics/visits*', (r) => r.fulfill({ json: visiteVecchie }));
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  const numeri = adm.locator('#v-numeri');
  await expect(numeri.locator('#archivio')).toBeVisible();
  await expect(numeri.locator('#arrivano')).toBeVisible();
  await expect(numeri.locator('#sito')).toBeVisible();
  await adm.unrouteAll({ behavior: 'ignoreErrors' });
});

test('primo giorno sul server vero: le domande con dati, nessun errore', async () => {
  for (const [w, h] of grandezze) {
    await adm.setViewportSize({ width: w, height: h });
    await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
    const numeri = adm.locator('#v-numeri');
    await expect(numeri.locator('#persone')).toBeVisible();
    await expect(numeri.locator('#persone')).toContainText('Contiamo le visite');
    // Cosa guardano, Ricerche e Il sito ci sono solo se il server ha già qualcosa da dire: qui dipende da ciò che hanno fatto gli altri test, quindi si guarda solo che non siano guasti
    await expect(numeri.getByText('Non riesco a leggere questi numeri.')).toHaveCount(0);
    await expect(numeri.locator('#archivio .nz-tab tbody tr')).toHaveCount(12);
    await expect(numeri.locator('#iscritti')).toContainText('iscritti in tutto');
    await expect(numeri.getByRole('link', { name: 'Scarica i numeri (CSV)' })).toBeVisible();
    await dentroLaPagina(adm, w);
    await scatta(adm, `reale-${w}`);
  }
});
