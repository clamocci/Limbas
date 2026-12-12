// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { ADMIN, BASE } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';

// «Numeri» (Amministrazione) e «I tuoi numeri» (Revisione) sul SERVER VERO dell'ambiente delle prove, dove le statistiche per persona sono accese.
// Dati inventati: un volontario manda tre proposte, il curatore ne approva una, ne approva una correggendola e ne rifiuta una con un motivo.
// Il caso «interruttore spento» e il caso «pochi dati» usano risposte finte, perché nell'ambiente di prova l'interruttore è acceso e i dati sono altrui.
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
  await expect(indice.getByRole('link')).toHaveText(['Contributi', 'Revisori']);
  await expect(adm.getByRole('heading', { name: 'Contributi', level: 2, exact: true })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Tempi di revisione' })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Revisori', level: 2, exact: true })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'I revisori' })).toBeVisible();
  await expect(adm.locator('#v-numeri .rv-schede, #v-numeri .schede')).toHaveCount(0);

  // la riga del curatore: in ordine alfabetico, con le tre decisioni di questo giro
  const riga = adm.locator('.nr-riga', { hasText: NOME_CURATORE });
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('Sassarese');
  await expect(riga.locator('.nr-n b')).toHaveText('3');
  await expect(riga).toContainText('1 approvata · 1 corretta · 1 rifiutata');
  // nessuna classifica: i nomi sono in ordine alfabetico
  const nomi = await adm.locator('.nr-riga:not(.testa) .nr-chi a').allInnerTexts();
  expect([...nomi]).toEqual([...nomi].sort((a, b) => a.localeCompare(b, 'it')));

  // il periodo sta nell'indirizzo
  await adm.getByRole('button', { name: '7 giorni' }).click();
  await expect(adm).toHaveURL(/periodo=7g/);
  await expect(adm.getByRole('button', { name: '7 giorni' })).toHaveAttribute('aria-pressed', 'true');
  await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
  await adm.getByRole('button', { name: '12 mesi' }).click();
  await expect(adm).toHaveURL(/periodo=12m/);
  await expect(adm.locator('#revisori-elenco-t + span, #revisori-elenco .ad-sez-t span')).toContainText('ultimi 12 mesi');

  // il dettaglio di una persona sta dentro «Revisori» e si torna all'elenco
  await adm.locator('.nr-riga', { hasText: NOME_CURATORE }).getByRole('link', { name: NOME_CURATORE }).click();
  await expect(adm).toHaveURL(/revisore=/);
  await expect(adm.getByRole('heading', { name: NOME_CURATORE, level: 2 })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Andamento' })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Per lingua' })).toBeVisible();
  await expect(adm.getByRole('heading', { name: 'Con quanta cura' })).toBeVisible();
  await expect(adm.locator('.nr-tab', { hasText: 'Sassarese' })).toContainText('3');
  await expect(adm.locator('.nm-come')).toContainText('Cosa vede Bruno');
  await expect(adm.locator('.nr-cambi')).toHaveCount(0);       // nessuno ha cambiato le sue approvazioni
  expect(await adm.locator('.nm-graf svg rect').count()).toBeGreaterThan(0);
  await adm.getByRole('link', { name: '← Tutti i revisori' }).click();
  await expect(adm).not.toHaveURL(/revisore=/);
  await expect(adm).toHaveURL(/periodo=12m/);
  await expect(adm.locator('.nr-riga', { hasText: NOME_CURATORE })).toBeVisible();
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

  await cur.route('**/api/v1/review/me/numbers*', (r) => r.fulfill(spento));
  await cur.goto('/revisione/?lingua=sdc');
  await expect(cur.locator('#testa')).toBeVisible();
  await expect(cur.getByRole('link', { name: 'I tuoi numeri' })).toBeHidden();
  await cur.goto('/revisione/numeri/');
  await expect(cur.getByText("Qui non c'è ancora niente da mostrare.")).toBeVisible();
  await expect(cur.locator('.nm-cifra')).toHaveCount(0);
  await cur.unroute('**/api/v1/review/me/numbers*');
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
  await adm.setViewportSize({ width: 1440, height: 900 });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=7g');
  await expect(adm.getByText(/Nel periodo scelto nessuno ha ancora mandato un contributo/)).toBeVisible();
  await expect(adm.locator('#contributi .nm-passo')).toHaveCount(0);
  await expect(adm.getByRole('heading', { name: 'I revisori' })).toBeVisible();   // l'elenco vero resta
  await adm.unroute('**/api/v1/admin/metrics*');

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
  await expect(adm.getByRole('heading', { name: 'Persona Inventata', level: 2 })).toBeVisible();
  await expect(adm.getByText('Persona Inventata non ha ancora decisioni nel periodo scelto.')).toBeVisible();
  await expect(adm.locator('.nm-graf')).toHaveCount(0);
  await expect(adm.locator('.nm-come')).toContainText('Cosa vede Persona');
  await adm.unroute('**/api/v1/admin/reviewers/*');

  // il curatore con decisionsByStaff nullo: la riga non c'è
  await cur.route('**/api/v1/review/me/numbers*', (r) => r.fulfill({ json: {
    period: periodo, generatedAt: '2026-12-12T10:00:00+00:00', decisions: nessuna, activeDays: 0, lastDecisionAt: null, byLanguage: [], weeks: [],
    languages: [{ code: 'sdc', name: 'Sassarese', pending: 14, oldestPendingAt: '2026-12-05T08:00:00+00:00', curators: 2, decisionsByStaff: null }],
    changedAfter: { count: 0, approvals: 0, items: [], more: 0 }, annulled: 0,
  } }));
  await cur.goto('/revisione/numeri/?periodo=7g');
  await expect(cur.locator('.nm-cifra', { hasText: 'In attesa nelle tue lingue' })).toContainText('14 sassarese');
  await expect(cur.getByText(/di tutto lo staff/)).toHaveCount(0);
  await expect(cur.getByText(/non hai ancora deciso niente/)).toBeVisible();
  await cur.unroute('**/api/v1/review/me/numbers*');
});
