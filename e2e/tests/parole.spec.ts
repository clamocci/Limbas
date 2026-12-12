// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { compilaRegistrazione, confermaEmail, entraConPassword, linkFromMail, senzaLezioni, signIn, signUp, uniqueEmail, invitaCuratore } from '../helpers';
import { ADMIN, BASE } from '../ambiente';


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
    await senzaLezioni(a);
    await a.goto('/parole/');
    await expect(a.getByRole('heading', { name: 'Come si dice nella tua lingua?' })).toBeVisible();
    await a.getByRole('radio', { name: /Sassarese/ }).click();
    await a.getByRole('link', { name: /Inizia/ }).click();
    await expect(a).toHaveURL(/\/parole\/parola\/\?lingua=sdc/);

    // l'ordine è deciso dal server (prima chi non ha ancora forme approvate, nucleo e priorità):
    // la prima parola non si fissa a mano, la si legge e si controlla solo che ci sia
    await expect(a.locator('#frase')).not.toHaveText('');
    const prima = (await a.locator('#frase').innerText()).trim();
    const forma = `[ESEMPIO] ${run}`;
    // la pagina svuota il campo a fine caricamento: si riscrive finché «Invia» non si accende
    await expect(async () => {
      await a.getByLabel(/Come lo diresti/).fill(forma);
      await a.getByLabel(/Dove si dice così/).fill('Paese inventato');
      await expect(a.getByRole('button', { name: /Invia/ })).toBeEnabled({ timeout: 1000 });
    }).toPass({ timeout: 10_000 });
    // il paese si sceglie dall'elenco dei comuni: un nome inventato non parte
    await a.getByRole('button', { name: /Invia/ }).click();
    await expect(a.getByText('Scegli il paese dall\'elenco, oppure lascia il campo vuoto.')).toBeVisible();
    const paese = a.getByLabel(/Dove si dice così/);
    await paese.fill('Sassar');
    await a.getByRole('option', { name: /Sassari/ }).first().click();
    await expect(paese).toHaveValue('Sassari');
    await a.getByRole('button', { name: /Invia/ }).click();
    await expect(a.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    // la seconda parola è un'altra: la salta
    await a.getByRole('button', { name: /Prossima parola/ }).click();
    await expect(a.locator('#frase')).not.toHaveText(prima);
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
    // la prima riga di ogni scheda è la parola italiana: «e» non è anche la riga di chi ha scritto «e2e…» o «era»
    await expect.poll(async () => (await a.locator('.riga').allInnerTexts()).filter((t) => t.split('\n')[0].trim() === prima).length).toBe(1);

    // ---- B: stessa lingua, un'altra persona: riceve un'altra parola; quella con una proposta
    // in attesa non si dà a nessuno (se ne occupa chi decide) ----------------------------------
    const ctxB = await browser.newContext(opt);
    const b = await ctxB.newPage();
    await signUp(b, 'pb');
    await b.goto('/parole/parola/?lingua=sdc');
    await expect(b.locator('#frase')).not.toHaveText('');
    await expect(b.locator('#frase')).not.toHaveText(prima);
    await expect(b.locator('.proposta', { hasText: run })).toHaveCount(0);
    await ctxB.close();

    // ---- il curatore la vede in revisione, con il paese, e non la approva -----------------------
    const adm = await (await browser.newContext(opt)).newPage();
    await signIn(adm, ADMIN, 'Admin E2E');
    const curEmail = uniqueEmail('cur');
    const cur = await (await browser.newContext(opt)).newPage();
    await signIn(cur, curEmail, 'Curatore E2E');
    await invitaCuratore(adm, cur, curEmail, 'sdc');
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

test('revisione: una proposta sul significato sbagliato si sposta, con l\'avviso sulla grafia', async ({ browser }) => {
  test.setTimeout(150_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const opt = test.info().project.use;
  const ctxA = await browser.newContext(opt);
  const a = await ctxA.newPage();
  const adm = await (await browser.newContext(opt)).newPage();
  const cur = await (await browser.newContext(opt)).newPage();
  try {
    await signUp(a, 'pm');
    const headers = { Origin: BASE };
    const parola = (await (await ctxA.request.get(`${BASE}/api/v1/word?it=questo`)).json()) as { results: { unitId: string }[] };
    expect(parola.results.length).toBeGreaterThan(1);
    const mandata = await ctxA.request.post(`${BASE}/api/v1/units/${parola.results[0].unitId}/proposals`, {
      headers, data: { language: 'sdc', text: `[ESEMPIO] ${run} 1`, comune: 'Sassari' },
    });
    expect(mandata.status()).toBe(201);

    await signIn(adm, ADMIN, 'Admin E2E');
    const curEmail = uniqueEmail('cur');
    await signIn(cur, curEmail, 'Curatore E2E');
    await invitaCuratore(adm, cur, curEmail, 'sdc');
    await cur.goto(`/revisione/?lingua=sdc&q=${run}`);
    await expect(cur.locator('.scelta', { hasText: run })).toBeVisible();
    await expect(cur.locator('#avvisi')).not.toContainText('è fra i paesi');       // paese e lingua d'accordo: nessun avviso (quello sul paese resta per le proposte vecchie)
    await expect(cur.locator('#avvisi')).toContainText('Ci sono dei numeri');
    const prima = await cur.locator('#esempio').innerText();

    await cur.getByRole('button', { name: 'Sposta su un altro significato' }).click();
    const pannello = cur.locator('#p-sposta');
    await pannello.locator('label').first().click();
    await pannello.getByRole('button', { name: 'Sposta', exact: true }).click();
    await expect(cur.locator('#avvisi')).toContainText('Spostata su questo significato');
    await expect(cur.locator('#esempio')).not.toHaveText(prima);
    await expect(cur.locator('.scelta', { hasText: run })).toBeVisible();
  } finally {
    await ritiraTutto(ctxA, run).catch(() => {});
    await ctxA.close();
    await cur.context().close();
    await adm.context().close();
  }
});

test('chi entra da /parole/ con il link dell\'email torna alla parola, non alla Home', async ({ page }) => {
  const email = uniqueEmail('pn');
  await senzaLezioni(page);
  await page.goto('/parole/');
  await page.getByRole('radio', { name: /Sassarese/ }).click();
  await page.getByRole('link', { name: /Inizia/ }).click();
  await expect(page).toHaveURL(/\/entra\/\?next=/);
  await page.getByRole('tab', { name: 'Registrati' }).click();
  const since = Date.now() - 2000;
  const username = 'pn' + Date.now().toString(36);
  await compilaRegistrazione(page, { email, username });
  await page.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();

  const link = await linkFromMail(email, since);
  expect(link).toContain('&next=' + encodeURIComponent('/parole/parola/?lingua=sdc'));
  await page.goto(link);
  await confermaEmail(page);
  await entraConPassword(page, username);
  await expect(page.getByRole('heading', { name: 'Come vuoi farti chiamare?' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Soprannome' }).fill(`E2E pn ${Date.now().toString(36).slice(-4)}`);
  await page.getByRole('button', { name: /Comincia/ }).click();
  await expect(page).toHaveURL(/\/parole\/parola\/\?lingua=sdc$/);
});

test('ordine: due persone nella stessa lingua ricevono parole diverse (prenotazione), la stessa persona riavuta la sua', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctxA = await browser.newContext(opt);
  const ctxB = await browser.newContext(opt);
  try {
    const a = await ctxA.newPage();
    const b = await ctxB.newPage();
    await signUp(a, 'oa');
    await signUp(b, 'ob');
    await a.goto('/parole/parola/?lingua=sdc');
    await expect(a.locator('#frase')).not.toHaveText('');
    const parolaA = (await a.locator('#frase').innerText()).trim();
    // B arriva dopo: la parola di A è prenotata e non la riceve
    await b.goto('/parole/parola/?lingua=sdc');
    await expect(b.locator('#frase')).not.toHaveText('');
    expect((await b.locator('#frase').innerText()).trim()).not.toBe(parolaA);
    // A ricarica: gli ridanno la stessa
    await a.reload();
    await expect(a.locator('#frase')).toHaveText(parolaA);
  } finally {
    await ctxA.close();
    await ctxB.close();
  }
});
