// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { signIn, signUp, uniqueEmail } from '../helpers';

const ADMIN = process.env.LIMBAS_ADMIN_EMAIL ?? 'admin@limbas.localhost';
const BASE = process.env.LIMBAS_URL ?? 'http://limbas.localhost';

/** Rete di sicurezza: ritira dal lato API ogni proposta in attesa dell'account della prova (è nuovo: sono tutte sue), qualunque sia l'esito. */
async function ritiraTutto(ctx: BrowserContext, run: string) {
  const headers = { Origin: BASE };
  const mine = await ctx.request.get(`${BASE}/api/v1/me/proposals`, { headers });
  if (!mine.ok()) return;
  for (const p of (await mine.json()) as { id: string; text: string; status: string }[])
    if (p.status === 'pending') await ctx.request.post(`${BASE}/api/v1/proposals/${p.id}/withdraw`, { headers });
}

test('archivio: una parola alla volta, con il paese; forma uguale all\'italiano accettata; si ritira tutto', async ({ browser }) => {
  test.setTimeout(150_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const opt = test.info().project.use;
  const ctxA = await browser.newContext(opt);
  const a = await ctxA.newPage();
  try {
    // ---- A: entra, apre /parole/ e comincia --------------------------------------------------
    await signUp(a, 'pa');
    await a.goto('/parole/');
    await expect(a.getByRole('heading', { name: 'Come si dice nella tua lingua?' })).toBeVisible();
    await a.getByRole('radio', { name: /Sassarese/ }).click();
    await a.getByRole('link', { name: /Inizia/ }).click();
    await expect(a).toHaveURL(/\/parole\/parola\/\?lingua=sdc/);

    // la prima parola è quella a priorità più alta
    await expect(a.locator('#frase')).toHaveText('essere');
    const forma = `[ESEMPIO] ${run}`;
    // la pagina svuota il campo a fine caricamento: si riscrive finché «Invia» non si accende
    await expect(async () => {
      await a.getByLabel(/Come lo diresti/).fill(forma);
      await a.getByLabel(/Dove si dice così/).fill('Sassari');
      await expect(a.getByRole('button', { name: /Invia/ })).toBeEnabled({ timeout: 1000 });
    }).toPass({ timeout: 10_000 });
    await a.getByRole('button', { name: /Invia/ }).click();
    await expect(a.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    // la seconda parola è un'altra: la salta
    await a.getByRole('button', { name: /Prossima parola/ }).click();
    await expect(a.locator('#frase')).not.toHaveText('essere');
    const seconda = (await a.locator('#frase').innerText()).trim();
    await a.getByRole('button', { name: 'Salta' }).click();
    await expect(a.locator('#frase')).not.toHaveText(seconda);

    // una forma uguale all'italiano è ammessa
    const terza = (await a.locator('#frase').innerText()).trim();
    // la pagina svuota il campo a fine caricamento (dopo aver già mostrato la parola): si riscrive finché tiene
    await expect(async () => {
      await a.getByLabel(/Come lo diresti/).fill(terza);
      await a.getByLabel(/Dove si dice così/).fill('');   // la pagina non svuota il paese fra una parola e l'altra
      await expect(a.getByRole('button', { name: /Invia/ })).toBeEnabled({ timeout: 1000 });
    }).toPass({ timeout: 10_000 });
    await expect(a.locator('#err')).toBeHidden();
    await a.getByRole('button', { name: /Invia/ }).click();
    await expect(a.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    // ---- A: in «I miei contributi» vede forma e paese -----------------------------------------
    await a.goto('/traduci/contributi/');
    const riga = a.locator('.riga', { hasText: run });
    await expect(riga).toBeVisible();
    await expect(riga).toContainText('Sassari');
    await expect(riga).toContainText('In attesa');
    await expect(a.locator('.riga', { hasText: 'essere' })).toHaveCount(1);

    // ---- B: un altro volontario vede la proposta con il paese ----------------------------------
    const ctxB = await browser.newContext(opt);
    const b = await ctxB.newPage();
    await signUp(b, 'pb');
    await b.goto('/parole/parola/?lingua=sdc');
    await expect(b.locator('#frase')).toHaveText('essere');
    const card = b.locator('.proposta', { hasText: run });
    await expect(card).toBeVisible();
    await expect(card).toContainText('Sassari');
    await ctxB.close();

    // ---- il curatore la vede in revisione, con il paese, e non la approva -----------------------
    const adm = await (await browser.newContext(opt)).newPage();
    await signIn(adm, ADMIN, 'Admin E2E');
    const curEmail = uniqueEmail('cur');
    await adm.goto('/amministrazione/');
    await adm.getByLabel('Email della persona').fill(curEmail);
    await adm.getByLabel('Lingua').selectOption('sdc');
    await adm.getByRole('button', { name: 'Nomina curatore' }).click();
    await expect(adm.locator('#curatori')).toContainText(curEmail);
    const cur = await (await browser.newContext(opt)).newPage();
    await signIn(cur, curEmail, 'Curatore E2E');
    await cur.goto(`/revisione/?lingua=sdc&q=${run}`);
    const scelta = cur.locator('.scelta', { hasText: run });
    await expect(scelta).toBeVisible();
    await expect(scelta).toContainText('Sassari');
    await cur.context().close();
    await adm.context().close();

    // ---- A ritira le sue forme: nell'archivio non resta niente ---------------------------------
    await a.goto('/traduci/contributi/');
    // l'account è nuovo: le sole due proposte sono la forma col paese e quella uguale all'italiano
    await expect(a.getByRole('button', { name: 'Ritira la proposta' })).toHaveCount(2);
    for (const n of [1, 0]) {
      await a.getByRole('button', { name: 'Ritira la proposta' }).first().click();
      await expect(a.getByRole('button', { name: 'Ritira la proposta' })).toHaveCount(n);
    }
    await expect(a.locator('.riga', { hasText: run })).toContainText('Ritirata da te');
  } finally {
    await ritiraTutto(ctxA, run).catch(() => {});
    await ctxA.close();
  }
});
