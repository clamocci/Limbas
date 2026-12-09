// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext } from '@playwright/test';
import { linkFromMail, signIn, uniqueEmail, invitaCuratore } from '../helpers';

const ADMIN = process.env.LIMBAS_ADMIN_EMAIL ?? 'admin@limbas.localhost';
const BASE = process.env.LIMBAS_URL ?? 'http://limbas.localhost';

// La pagina di una parola: aggiungere come si dice, la parte scritta (la voce sta in voci.spec.ts). Usa la parola vera «questo», che ha due
// significati; le forme scritte qui sono [ESEMPIO] e non vengono mai approvate (si ritirano o si rifiutano).

type Mine = { id: string; text: string; status: string; language: string; place: string | null };
const mie = async (ctx: BrowserContext) => (await (await ctx.request.get(`${BASE}/api/v1/me/proposals`)).json()) as Mine[];

/** Rete di sicurezza: nessuna proposta di prova resta in attesa. */
async function ritiraTutto(ctx: BrowserContext) {
  const r = await ctx.request.get(`${BASE}/api/v1/me/proposals`);
  if (!r.ok()) return;
  for (const p of (await r.json()) as Mine[])
    if (p.status === 'pending') await ctx.request.post(`${BASE}/api/v1/proposals/${p.id}/withdraw`, { headers: { Origin: BASE } });
}

test('parola: non entrato, accesso e ritorno, proposta con il paese, in attesa solo per chi la manda, ritiro con conferma, revisione per lingua', async ({ browser }) => {
  test.setTimeout(150_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    // ---- senza account: si legge, e «Aggiungi» invita ad entrare ---------------------------------
    await page.goto('/parola/?p=questo');
    await expect(page.getByRole('heading', { level: 1, name: 'questo' })).toBeVisible();
    await expect(page.locator('#categorie h2')).toContainText(['«questo libro è mio»', '«preferisco questo»']);
    await expect(page.locator('#categorie h2').first()).toContainText('determinante · accompagna un nome');
    await expect(page.locator('#modulo')).toBeHidden();
    await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
    // da non entrato il modulo c'è intero, spento e in sola lettura, con l'invito a entrare in alto
    await expect(page.locator('#entra-modulo')).toContainText('Per mandare la proposta entra con il tuo account');
    await expect(page.locator('#entra-modulo')).toContainText('guardare e ascoltare resta libero per tutti');
    await expect(page.locator('#forma')).toBeDisabled();
    await expect(page.getByRole('link', { name: 'Entra per mandarlo →' })).toBeVisible();
    await page.locator('#modulo').getByRole('button', { name: 'Annulla' }).click();
    await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
    await page.getByRole('link', { name: /Entra per aggiungere/ }).click();

    // ---- entra con il link e torna alla stessa parola, col modulo aperto --------------------------
    const email = uniqueEmail('voce');
    await page.getByLabel('La tua email').fill(email);
    await page.getByRole('button', { name: /Mandami il link/ }).click();
    await page.goto(await linkFromMail(email));
    await page.getByRole('button', { name: /^Entra/ }).click();
    await page.getByRole('textbox', { name: 'Soprannome' }).fill(`E2E voce ${run.slice(-4)}`);
    await page.getByLabel(/Ho almeno 14 anni/).check();
    await page.getByRole('button', { name: /Comincia/ }).click();
    await expect(page).toHaveURL(/\/parola\/\?p=questo&aggiungi=1$/);
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();

    // ---- il modulo: errori, significato, paese che propone la lingua ------------------------------
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Manca qualcosa: guarda i campi segnati.')).toBeVisible();
    await expect(page.getByText('Scegli la lingua.')).toBeVisible();
    await expect(page.getByText('Scrivi come si dice.')).toBeVisible();

    await page.getByRole('radio', { name: /preferisco questo/ }).check();
    const paese = page.getByRole('combobox', { name: /Paese/ });
    await paese.fill('Bitt');
    await page.getByRole('option', { name: /^Bitti/ }).click();
    // Ogni comune ha la sua lingua (dalla mappa di Dch): la proposta c'è per tutti, e si cambia a mano.
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await paese.fill('Sor');
    await expect(page.getByRole('option', { name: /Sorso.*Sassarese/ })).toBeVisible();
    await page.getByRole('option', { name: /^Sorso/ }).click();
    await expect(paese).toHaveValue('Sorso');
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeChecked();
    await expect(page.locator('#nota-lingua')).toContainText('Proposta dal paese (Sorso)');
    // un altro paese cambia la proposta; la scelta a mano invece resta
    await paese.fill('alghe');
    await paese.press('Enter');
    await expect(page.getByRole('radio', { name: 'Algherese' })).toBeChecked();
    await page.locator('#modulo').getByText('Gallurese', { exact: true }).click();
    await paese.fill('Sorso');
    await paese.blur();
    await expect(page.getByRole('radio', { name: 'Gallurese' })).toBeChecked();

    // un paese che non è nell'elenco non passa
    await paese.fill('Paese inventato');
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] ${run}`);
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Scegli il paese dall\'elenco, oppure lascia il campo vuoto.')).toBeVisible();

    // ---- si manda in una lingua senza curatori --------------------------------------------------
    await paese.fill('Sorso');
    await paese.press('Enter');
    await page.locator('#modulo').getByText('Algherese', { exact: true }).click();
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    const riga = page.locator('li.mia', { hasText: run });
    await expect(riga).toContainText('Sorso');
    await expect(page.locator('#categorie li.fr-gruppo[data-lingua=algherese] li.mia', { hasText: run })).toContainText('[ESEMPIO]');
    await expect(riga).toContainText('In attesa di un curatore · la vedi solo tu');
    // sta sotto il significato scelto
    await expect(page.locator('#categorie section').nth(1).locator('li.mia', { hasText: run })).toBeVisible();
    expect((await mie(ctx)).find((p) => p.text.includes(run))).toMatchObject({ status: 'pending', language: 'algherese', place: 'Sorso' });

    // gli altri non la vedono
    const altro = await (await browser.newContext(opt)).newPage();
    await altro.goto('/parola/?p=questo');
    await expect(altro.getByRole('button', { name: 'Aggiungi come lo dici tu' })).toBeVisible();
    await expect(altro.locator('main')).not.toContainText(run);
    await altro.context().close();

    // chi l'ha mandata la ritrova ricaricando
    await page.goto('/parola/?p=questo');
    await expect(page.locator('li.mia', { hasText: run })).toBeVisible();

    // ---- ritiro con conferma ----------------------------------------------------------------------
    await riga.getByRole('button', { name: 'Ritira' }).click();
    await expect(riga).toContainText('Ritirare la proposta?');
    await riga.getByRole('button', { name: 'No' }).click();
    await expect(riga).toContainText('In attesa di un curatore');
    await riga.getByRole('button', { name: 'Ritira' }).click();
    await riga.getByRole('button', { name: 'Ritira' }).click();
    await expect(page.locator('li.mia', { hasText: run })).toHaveCount(0);
    expect((await mie(ctx)).find((p) => p.text.includes(run))?.status).toBe('withdrawn');

    // ---- revisione: il curatore di due lingue sceglie la lingua -----------------------------------
    await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
    await page.locator('#modulo').getByText('Tabarchino', { exact: true }).click();
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] rev ${run}`);
    await page.getByRole('button', { name: 'Manda la proposta' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();

    const adm = await (await browser.newContext(opt)).newPage();
    await signIn(adm, ADMIN, 'Admin E2E');
    const curEmail = uniqueEmail('curvoce');
    const cur = await (await browser.newContext(opt)).newPage();
    try {
      await signIn(cur, curEmail, 'Curatore voce');
      for (const lingua of ['algherese', 'tabarchino']) await invitaCuratore(adm, cur, curEmail, lingua);
      await cur.goto(`/revisione/?q=${run}`);
      const lingue = cur.getByRole('radiogroup', { name: 'Lingua' }).getByRole('radio');
      await expect(lingue).toHaveText([/^Algherese\d+$/, /^Tabarchino\d+$/]);
      await expect(lingue.first()).toHaveAttribute('aria-checked', 'true');
      await lingue.nth(1).click();
      await expect(cur).toHaveURL(/\/revisione\/\?lingua=tabarchino(&q=.*)?$/);
      await expect(cur.getByRole('radio', { name: /^Tabarchino/ })).toHaveAttribute('aria-checked', 'true');
      await cur.locator('.scelta', { hasText: run }).click();
      await cur.getByRole('button', { name: /^Rifiuta/ }).first().click();
      await cur.getByRole('button', { name: 'Grafia' }).click();
      await expect(cur.locator('#motivo')).toHaveValue('La grafia non segue le regole del tabarchino.');
      await cur.locator('#ok-rif').click();
      await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();
      expect((await mie(ctx)).find((p) => p.text.includes(`rev ${run}`))?.status).toBe('rejected');

      // ---- elenco e storia --------------------------------------------------------------------------
      await cur.getByRole('link', { name: 'Elenco' }).click();
      await cur.getByRole('button', { name: /^Rifiutate/ }).click();
      await cur.getByLabel('Progetto').selectOption('archivio');
      await expect(cur).toHaveURL(/stato=rejected/);
      const voce = cur.locator('a.el-riga', { hasText: run });
      await expect(voce).toContainText('questo');
      await voce.click();
      await expect(cur.locator('#st-storia')).toContainText('Rifiutata');
      await expect(cur.locator('#st-storia')).toContainText('La grafia non segue le regole del tabarchino.');
      await expect(cur.locator('#st-storia')).toContainText('Curatore voce, curatore');
      expect(await cur.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
      await cur.getByRole('link', { name: '← Torna all\'elenco' }).click();
      await expect(cur.locator('a.el-riga', { hasText: run })).toBeVisible();
    } finally {
      // i curatori di prova non restano
      const list = (await (await adm.context().request.get(`${BASE}/api/v1/admin/curators`)).json()) as { curators: { userId: string; email: string; language: string }[] };
      for (const c of list.curators.filter((c) => c.email === curEmail))
        await adm.context().request.post(`${BASE}/api/v1/admin/curators/${c.userId}/${c.language}/remove`, { headers: { Origin: BASE }, data: { reason: '[ESEMPIO] fine della prova' } });
      await cur.context().close();
      await adm.context().close();
    }
  } finally {
    await ritiraTutto(ctx);
    await ctx.close();
  }
});

test('home: «Aggiungi come la dici tu» apre il modulo di quella parola; Macondo non elenca le lingue dell\'archivio', async ({ page, request }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: {
    featured: { italian: 'questo', category: 'pronome', forms: [{ text: '[ESEMPIO]', language: 'nuorese', languageName: 'Sardo nuorese', place: null }] },
    latest: [], leaderboard: { month: [], all: [] }, macondo: null,
  } }));
  await page.goto('/');
  await page.getByRole('link', { name: /Aggiungi come la dici tu/ }).click();
  await expect(page).toHaveURL(/\/parola\/\?p=questo&aggiungi=1$/);
  await expect(page.getByRole('link', { name: /Entra per aggiungere/ })).toHaveAttribute('href', '/entra/?next=' + encodeURIComponent('/parola/?p=questo&aggiungi=1'));

  const lingue = async (progetto: string) => ((await (await request.get(`/api/v1/projects/${progetto}/progress`)).json()).languages as { name: string; open: boolean }[]);
  const macondo = await lingue('macondo');
  expect(macondo.map((l) => l.name).sort()).toEqual(['Gallurese', 'Sardo campidanese', 'Sardo logudorese', 'Sassarese']);
  expect(macondo.filter((l) => l.open).map((l) => l.name)).toEqual(['Sassarese']);
  const archivio = await lingue('archivio');
  expect(archivio).toHaveLength(7);
  expect(archivio.every((l) => l.open)).toBeTruthy();
  expect((await request.get('/api/v1/catalogs/macondo/algherese/latest')).status()).toBe(404);
});
