// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { ADMIN, BASE } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';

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
  await expect(adm.getByRole('heading', { name: 'Contributi', level: 2, exact: true })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Tempi di revisione', level: 3 })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Revisori', level: 2, exact: true })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'I revisori', level: 3 })).toBeVisible();
  // le sezioni delle visite compaiono solo se hanno dati: qui si guarda l'ordine di quelle sempre presenti
  const voci = (await indice.getByRole('link').allTextContents()).filter((t) => ['Panoramica', 'Contributi', 'Revisori'].includes(t));
  expect(voci).toEqual(['Panoramica', 'Contributi', 'Revisori']);
  await expect(adm.locator('#v-numeri .rv-schede, #v-numeri .schede')).toHaveCount(0);

  // la riga del curatore: in ordine alfabetico, con le tre decisioni di questo giro
  const riga = adm.locator('.nr-riga', { hasText: NOME_CURATORE });
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('Sassarese');
  await expect(riga.locator('.nr-n b')).toHaveText('3');
  await expect(riga).toContainText('1 approvata · 1 corretta · 1 rifiutata');
  // nessuna classifica: la stessa regola del server (chi ha lasciato lo staff in fondo, gli altri in ordine alfabetico), sui dati veri dell'elenco
  const elenco = await (await adm.request.get('/api/v1/admin/reviewers')).json() as { reviewers: { person: { displayName: string; left: boolean } }[] };
  const attesi = elenco.reviewers.map((r) => r.person).sort((a, b) => Number(a.left) - Number(b.left) || a.displayName.localeCompare(b.displayName, 'it', { sensitivity: 'base' })).map((p) => p.displayName.toLowerCase());
  const mostrati = await adm.locator('.nr-riga:not(.testa) .nr-chi a').allInnerTexts();
  expect(mostrati.map((n) => n.toLowerCase())).toEqual(attesi);
  expect(mostrati).toContain(NOME_CURATORE);
  // le intestazioni di colonna sono lette dagli screen reader
  // (sul telefono l'intestazione sparisce e ogni cella porta la sua etichetta)
  if ((adm.viewportSize()?.width ?? 0) > 760) await expect(adm.getByRole('columnheader', { name: 'DECISIONI' }).first()).toBeVisible();
  await expect(adm.getByRole('table', { name: /I revisori/ })).toBeVisible();

  // il periodo sta nell'indirizzo
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await expect(adm).toHaveURL(/periodo=7g/);
  await expect(adm.getByRole('button', { name: '7 giorni' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
  await adm.getByRole('button', { name: '12 mesi' }).click();
  await expect(adm).toHaveURL(/periodo=12m/);
  await expect(adm.locator('#revisori-elenco-t + span, #revisori-elenco .ad-sez-t span')).toContainText('ultimi 12 mesi');

  // il dettaglio di una persona sta dentro «Revisori»: si apre sempre su 12 mesi, qualunque sia il periodo dell'elenco, e si torna all'elenco com'era
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await adm.locator('.nr-riga', { hasText: NOME_CURATORE }).getByRole('link', { name: NOME_CURATORE }).click();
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
  await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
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
    await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
    expect(await senzaScorrimento(adm), `elenco a ${w}`).toBe(true);
    await adm.locator('.nr-riga', { hasText: NOME_CURATORE }).getByRole('link', { name: NOME_CURATORE }).click();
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
  await expect(adm.getByRole('heading', { name: 'Contributi', level: 2, exact: true })).toBeVisible();
  await expect(adm.getByText('Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.')).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Revisori', level: 2, exact: true })).toBeHidden();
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
  } }));
  await adm.route('**/api/v1/admin/metrics/contributions*', (r) => r.fulfill({ json: moduliVuoti() }));
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g');
  await expect(adm.getByText(/Nel periodo scelto nessuno ha mandato un contributo/)).toBeVisible();
  await expect(adm.locator('#contributi .nm-passo')).toHaveCount(0);
  await expect(adm.getByRole('heading', { name: 'I revisori' })).toBeVisible();   // l'elenco vero resta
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

test('periodo vuoto ma con una coda arretrata: i tempi di revisione e «in attesa da più di 7 giorni» restano', async () => {
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ json: metricheVuote([
    { code: 'sdc', name: 'Sassarese', curators: 2, decisions: 0, medianSeconds: null, p90Seconds: null, pending: 1234, oldestPendingAt: '2026-11-20T08:00:00+00:00', pendingOverSevenDays: 12000, oldestOverSevenDaysAt: '2026-11-20T08:00:00+00:00' },
  ]) }));
  await adm.route('**/api/v1/admin/metrics/contributions*', (r) => r.fulfill({ json: moduliVuoti() }));
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g');
  await expect(adm.getByText(/Nel periodo scelto nessuno ha mandato un contributo/)).toBeVisible();
  await expect(adm.locator('#contributi .nm-passo')).toHaveCount(0);
  await expect(adm.getByRole('heading', { name: 'Tempi di revisione', level: 3 })).toBeVisible();
  const riga = adm.locator('#contributi .nm-rev:not(.testa)');
  await expect(riga).toContainText('Sassarese');
  await expect(riga).toContainText('12.000 · dal 20 nov');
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
  await expect(adm.getByRole('heading', { name: 'I revisori', level: 3 })).toBeVisible();
  ferma = true;
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await expect(adm.locator('#errore')).toHaveText('Questa pagina è solo per chi amministra.');
  await expect(adm.locator('.nm-periodo')).toHaveCount(0);
  await expect(adm.getByText('Carico…')).toHaveCount(0);
  await adm.unroute('**/api/v1/admin/metrics*');

  // 200 non JSON sulle metriche: Revisori resta, Contributi dice che non riesce a leggere
  await adm.route('**/api/v1/admin/metrics*', (r) => r.fulfill({ status: 200, contentType: 'text/html', body: '<html></html>' }));
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  await expect(adm.locator('#contributi')).toContainText('Non riesco a leggere questi numeri.');
  await expect(adm.getByRole('heading', { name: 'I revisori', level: 3 })).toBeVisible();
  await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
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
