// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { signIn, uniqueEmail, invitaCuratore } from '../helpers';

const ADMIN = process.env.LIMBAS_ADMIN_EMAIL ?? 'admin@limbas.localhost';
const BASE = process.env.LIMBAS_URL ?? 'http://limbas.localhost';

// La voce, dalla registrazione alla rimozione. Il microfono è quello finto di Chromium. Le forme sono [ESEMPIO]:
// quelle approvate per provare la pagina pubblica vengono tolte prima della fine (e comunque nel «finally»).
// Serve Voices__Publish=true, com'è nel compose locale.
test.use({ launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] } });

type Mine = { id: string; text: string; status: string; voice: { id: string; status: string } | null };
const mie = async (ctx: BrowserContext) => (await (await ctx.request.get(`${BASE}/api/v1/me/proposals`)).json()) as Mine[];

type Forma = { id: string; text: string; voices: { id: string }[] };
const pubbliche = async (ctx: BrowserContext) =>
  ((await (await ctx.request.get(`${BASE}/api/v1/word?it=questo`)).json()).results as { forms: Forma[] }[]).flatMap((r) => r.forms);

async function registra(page: Page, run: string, testo: string) {
  await page.goto('/parola/?p=questo&aggiungi=1');
  await page.locator('#modulo').getByText('Tabarchino', { exact: true }).click();
  await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] ${testo} ${run}`);
  await page.getByRole('button', { name: 'Registra la voce' }).click();
  await page.getByRole('button', { name: 'Registra', exact: true }).click();
  await expect(page.getByText('Sto registrando…')).toBeVisible();
  await page.waitForTimeout(1500);
  await page.getByRole('button', { name: 'Ferma' }).click();
  await expect(page.getByText('Riascolta prima di mandarla')).toBeVisible();
}

async function scegliPaese(page: Page) {
  const paese = page.getByRole('combobox', { name: /Paese/ });
  await paese.fill('Sorso');
  await paese.press('Enter');
}

const senzaScorrimento = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

test('voce: si registra, il curatore decide, si ascolta, si segnala e si toglie', async ({ browser }) => {
  test.setTimeout(180_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const opt = { ...test.info().project.use, permissions: ['microphone'] };
  const ctx = await browser.newContext(opt);
  ctx.setDefaultTimeout(15_000);      // se qualcosa si pianta, resta il tempo di ripulire l'archivio
  const page = await ctx.newPage();
  const adm = await (await browser.newContext(opt)).newPage();
  const cur = await (await browser.newContext(opt)).newPage();
  const curEmail = uniqueEmail('curvoci');
  const violazioni: string[] = [];
  for (const p of [page, cur, adm]) p.on('console', (m) => { if (/Content Security Policy|Permissions.policy/i.test(m.text())) violazioni.push(m.text()); });
  try {
    await signIn(page, uniqueEmail('voci'), `E2E voci ${run.slice(-4)}`);

    // ---- il modulo: con la voce il paese è obbligatorio e serve il consenso ------------------------
    await registra(page, run, 'una');
    await expect(page.locator('#nota-paese')).toContainText('Obbligatorio quando c\'è la voce');
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Scegli il paese: con la voce serve sapere da dove viene.')).toBeVisible();
    await expect(page.getByText('Senza questa spunta la voce non si può mandare.')).toBeVisible();
    await page.getByText('Un\'altra persona', { exact: true }).click();
    await expect(page.getByLabel('Chi parla ha almeno 18 anni.')).toBeVisible();
    await page.getByText('Io', { exact: true }).click();
    await page.getByRole('button', { name: 'Riascolta' }).click();
    await page.getByRole('button', { name: 'Rifai' }).click();
    await expect(page.getByText('Tocca e di\' la parola una volta, con calma.')).toBeVisible();
    await page.getByRole('button', { name: 'Registra', exact: true }).click();
    await page.waitForTimeout(1200);
    await page.getByRole('button', { name: 'Ferma' }).click();
    await scegliPaese(page);
    // il paese propone il sassarese solo se la lingua non è stata scelta a mano
    await expect(page.getByRole('radio', { name: 'Tabarchino' })).toBeChecked();
    await page.getByLabel('Ho almeno 18 anni.').check();
    await senzaScorrimento(page);
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    const mia = page.locator('li.mia', { hasText: run });
    await expect(mia.getByRole('button', { name: 'Ascolta la voce da Sorso' })).toBeVisible();
    const prima = (await mie(ctx)).find((p) => p.text === `[ESEMPIO] una ${run}`)!;
    expect(prima.voice?.status).toBe('pending');
    // in attesa non la sente nessun altro
    const estraneo = await browser.newContext(opt);
    expect((await estraneo.request.get(`${BASE}/api/v1/voices/${prima.voice!.id}/audio`)).status()).toBe(404);
    await estraneo.close();

    // «Ritira» dice che se ne va anche la voce
    await mia.getByRole('button', { name: 'Ritira' }).click();
    await expect(mia).toContainText('Ritirare la proposta? Voce compresa.');
    await mia.getByRole('button', { name: 'No' }).click();

    // una seconda, per «la forma sì, la voce no»
    await registra(page, run, 'due');
    await scegliPaese(page);
    await page.getByLabel('Ho almeno 18 anni.').check();
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();

    // ---- il curatore ascolta e approva forma e voce ------------------------------------------------
    await signIn(adm, ADMIN, 'Admin E2E');
    await signIn(cur, curEmail, 'Curatore voci');
    await invitaCuratore(adm, cur, curEmail, 'tabarchino');
    await cur.goto(`/revisione/?lingua=tabarchino&q=${run}`);
    const scheda = cur.locator('.scelta', { hasText: `una ${run}` });
    await scheda.click();
    await expect(scheda.locator('.dich')).toContainText('parla chi l\'ha mandata · ha almeno 18 anni');
    const ascolto = cur.waitForResponse((r) => r.url().includes('/api/v1/voices/') && r.status() < 300);
    await scheda.getByRole('button', { name: 'Ascolta la voce da Sorso' }).click();
    expect((await ascolto).headers()['content-type']).toContain('audio/mpeg');
    await scheda.getByRole('button', { name: 'Lenta' }).click();
    await expect(scheda.getByRole('button', { name: 'Lenta' })).toHaveAttribute('aria-pressed', 'true');
    await senzaScorrimento(cur);
    await cur.getByRole('button', { name: /^Approva forma e voce/ }).click();
    await expect(cur.locator('#fatto')).toContainText('con la voce');

    // la seconda: il motivo è obbligatorio, e chi l'ha mandata lo legge
    await cur.locator('.scelta', { hasText: `due ${run}` }).click();
    await cur.getByRole('button', { name: /^Approva la forma, rifiuta la voce/ }).click();
    await expect(cur.locator('#ok-voce')).toBeDisabled();
    await cur.getByRole('button', { name: 'Non si sente bene' }).click();
    await cur.locator('#ok-voce').click();
    await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();
    await page.goto('/traduci/contributi/');
    await expect(page.locator('#righe')).toContainText('Sulla voce il curatore dice: Si sente molto rumore di fondo');

    // ---- la voce approvata si ascolta sulla pagina, anche senza account ----------------------------
    const ospite = await (await browser.newContext(opt)).newPage();
    await ospite.goto('/parola/?p=questo');
    const riga = ospite.locator('#categorie li.fr', { hasText: `una ${run}` });
    await expect(riga.getByRole('button', { name: 'Ascolta la voce da Sorso' })).toBeVisible();
    await expect(ospite.locator('#categorie li.fr', { hasText: `due ${run}` }).locator('.ascolta')).toHaveCount(0);
    // senza account «Segnala» chiede di entrare
    await ospite.getByRole('button', { name: 'Segnala un errore o una voce' }).click();
    await expect(ospite.getByText(/Per segnalare un errore entra con il tuo account/)).toBeVisible();
    await expect(ospite.locator('#segnala')).toBeHidden();
    const audio = await ospite.context().request.get(`${BASE}/api/v1/voices/${prima.voice!.id}/audio`);
    expect(audio.status()).toBe(200);
    await senzaScorrimento(ospite);
    await ospite.context().close();

    // ---- si segnala la voce (un'altra persona entrata: chi ha già letto la pagina la tiene un minuto) ---
    const segnalatore = await browser.newContext(opt);
    segnalatore.setDefaultTimeout(15_000);
    const sg = await segnalatore.newPage();
    await signIn(sg, uniqueEmail('segnala'), `E2E segnala ${run.slice(-4)}`);
    await sg.goto('/parola/?p=questo');
    await sg.getByRole('button', { name: 'Segnala un errore o una voce' }).click();
    const cosa = sg.getByLabel('Che cosa');
    const suaVoce = await cosa.locator('option', { hasText: new RegExp(`^Voce da Sorso · «\\[ESEMPIO\\] una ${run}»`) }).getAttribute('value');
    await cosa.selectOption(suaVoce!);
    await sg.getByText('Voce di una persona che non vuole esserci', { exact: true }).click();
    await sg.getByLabel(/Due parole/).fill('[ESEMPIO] prova');
    await sg.getByRole('button', { name: 'Manda la segnalazione' }).click();
    await expect(sg.getByText('Grazie: la segnalazione è arrivata ai curatori.')).toBeVisible();
    await segnalatore.close();

    // ---- il curatore la toglie, con il motivo -------------------------------------------------------
    await cur.goto('/revisione/?lingua=tabarchino&vista=segnalazioni');
    await expect(cur.getByRole('link', { name: /^Segnalazioni/ })).toContainText('1');
    await expect(cur.locator('#sg-righe')).toContainText('Voce di una persona che non vuole esserci');
    await expect(cur.locator('#sg-righe')).toContainText('«[ESEMPIO] prova» — una persona');
    await cur.getByRole('button', { name: 'Togli…' }).click();
    await expect(cur.getByRole('radio', { name: 'La voce da Sorso' })).toBeChecked();
    const togli = cur.getByRole('button', { name: 'Togli la voce' });
    await expect(togli).toBeDisabled();
    await cur.getByLabel(/^Motivo/).fill('[ESEMPIO] lo ha chiesto chi parla');
    await senzaScorrimento(cur);
    await togli.click();
    await expect(cur.getByRole('heading', { name: 'Nessuna segnalazione aperta.' })).toBeVisible();
    expect((await adm.context().request.get(`${BASE}/api/v1/voices/${prima.voice!.id}/audio`)).status()).toBe(404);

    // ---- elenco, storia e «Togli…» della forma ------------------------------------------------------
    await cur.goto(`/revisione/?lingua=tabarchino&vista=elenco&stato=approved&q=${run}`);
    await expect(cur.getByRole('button', { name: /^Tolte/ })).toBeVisible();
    await cur.locator('a.el-riga', { hasText: `una ${run}` }).click();
    await expect(cur.locator('#st-storia')).toContainText('Proposta la forma con la voce da Sorso');
    await expect(cur.locator('#st-storia')).toContainText('Approvata la forma con la voce da Sorso');
    await expect(cur.locator('#st-storia')).toContainText('Segnalata: voce di una persona che non vuole esserci');
    await expect(cur.locator('#st-storia')).toContainText('Tolta la voce da Sorso');
    await cur.getByRole('button', { name: 'Togli…' }).click();
    await cur.getByLabel(/^Motivo/).fill('[ESEMPIO] fine della prova');
    await cur.getByRole('button', { name: 'Togli la forma' }).click();
    await expect(cur.locator('#st-gia')).toContainText('Non è nell\'archivio.');
    await senzaScorrimento(cur);

    // ---- lo staff lo ritrova nel registro -----------------------------------------------------------
    await adm.goto('/amministrazione/?scheda=registro');
    await adm.getByRole('button', { name: 'Rimozioni' }).click();
    await expect(adm.locator('#registro')).toContainText(`Ha tolto la voce da Sorso di «[ESEMPIO] una ${run}» (questo)`);
    await adm.getByRole('button', { name: 'Ascolti' }).click();
    await expect(adm.locator('#registro')).toContainText(`Ha ascoltato per la prima volta una voce in attesa: «[ESEMPIO] una ${run}», Sorso`);
    await adm.getByRole('button', { name: 'Segnalazioni' }).click();
    await adm.goto('/amministrazione/?scheda=voci');
    await adm.getByLabel('Cerca fra le voci').fill(run);
    await adm.getByRole('button', { name: 'Cerca', exact: true }).click();
    await expect(adm.locator('#voci')).toContainText('Nessuna voce approvata');
    await senzaScorrimento(adm);

    expect(violazioni).toEqual([]);
  } finally {
    // niente [ESEMPIO] approvati o in attesa nell'archivio, e niente curatori di prova
    const post = (c: BrowserContext, url: string, data?: object) => c.request.post(`${BASE}/api/v1${url}`, { headers: { Origin: BASE }, data });
    for (const f of (await pubbliche(ctx)).filter((f) => f.text.includes(run)))
      await post(adm.context(), `/proposals/${f.id}/remove`, { recordingId: null, reason: '[ESEMPIO] fine della prova' });
    const r = await ctx.request.get(`${BASE}/api/v1/me/proposals`);
    if (r.ok()) for (const p of (await r.json()) as Mine[]) if (p.status === 'pending') await post(ctx, `/proposals/${p.id}/withdraw`);
    const list = await adm.context().request.get(`${BASE}/api/v1/admin/curators`);
    if (list.ok())
      for (const c of ((await list.json()) as { curators: { userId: string; email: string; language: string }[] }).curators.filter((c) => c.email === curEmail))
        await post(adm.context(), `/admin/curators/${c.userId}/${c.language}/remove`, { reason: '[ESEMPIO] fine della prova' });
    for (const c of [ctx, cur.context(), adm.context()]) await c.close();
  }
});

test('voce: se il microfono è negato si spiega, e la sola parola scritta parte', async ({ browser }) => {
  const ctx = await browser.newContext(test.info().project.use);
  await ctx.addInitScript(() => { navigator.mediaDevices.getUserMedia = () => Promise.reject(new DOMException('no', 'NotAllowedError')); });
  const page = await ctx.newPage();
  try {
    await signIn(page, uniqueEmail('nomic'), 'E2E senza microfono');
    await page.goto('/parola/?p=questo&aggiungi=1');
    await page.getByRole('button', { name: 'Registra la voce' }).click();
    await expect(page.getByText('Il browser non lascia usare il microfono.')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Riprova' })).toBeVisible();
    await expect(page.locator('#nota-paese')).toContainText('Facoltativo se scrivi soltanto');
    await senzaScorrimento(page);
  } finally {
    await ctx.close();
  }
});
