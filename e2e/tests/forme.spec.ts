// SPDX-License-Identifier: AGPL-3.0-or-later
// La parola in tutte le sue forme: gruppi per lingua, forma che si apre, «Anche da me si dice così» (solo il paese)
// e «Da me si dice in un altro modo» (lingua già scelta). Le proposte si ritirano: nell'archivio non resta niente.
import { execSync } from 'node:child_process';
import { resolve } from 'node:path';
import { expect, test, type BrowserContext } from '@playwright/test';
import { linkFromMail, uniqueEmail } from '../helpers';

const BASE = process.env.LIMBAS_URL ?? 'http://limbas.localhost';
type Mine = { id: string; unitId: string; text: string; status: string; language: string; place: string | null };

test.beforeAll(() => {
  execSync('make -s parole forme-wikimedia', { cwd: resolve(__dirname, '../..'), stdio: 'pipe' });
});

async function ritiraTutto(ctx: BrowserContext) {
  const r = await ctx.request.get(`${BASE}/api/v1/me/proposals`);
  if (!r.ok()) return;
  for (const p of (await r.json()) as Mine[])
    if (p.status === 'pending') await ctx.request.post(`${BASE}/api/v1/proposals/${p.id}/withdraw`, { headers: { Origin: BASE } });
}

test('parola: forme per lingua, si apre una forma, solo il paese oppure un altro modo', async ({ browser }) => {
  test.setTimeout(120_000);
  const ctx = await browser.newContext(test.info().project.use);
  ctx.setDefaultTimeout(15_000);
  const page = await ctx.newPage();
  const senzaScorrimento = async () =>
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
  try {
    await page.goto('/parola/?p=casa');
    await expect(page.locator('.fr-sotto')).toContainText(/Come si dice in Sardegna: \d+ form[ae] in \d+ lingu[ae]/);
    const campidanese = page.locator('li.fr-gruppo[data-lingua=sro]');
    await expect(campidanese).toContainText('Sardo campidanese');
    const domu = campidanese.locator('li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
    await expect(page.locator('#categorie .fonte-una')).toContainText('il paese non è indicato');        // detto una volta, non riga per riga
    await expect(domu).not.toContainText('Paese non indicato');
    await expect(page.locator('.fr-mancano')).toContainText('Non ancora nell\'archivio:');
    await expect(page.locator('#modulo')).toBeHidden();
    await senzaScorrimento();

    // si tocca la forma; l'altra aperta si richiude
    await domu.locator('b').click();
    await expect(domu.getByRole('button', { name: 'Anche da me si dice così' })).toBeVisible();
    await expect(domu.getByRole('button', { name: 'Da me si dice in un altro modo' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Segnala un errore o una voce' })).toBeHidden();
    await senzaScorrimento();

    // senza account si invita ad entrare, e dopo l'accesso si torna sulla stessa forma
    await domu.getByRole('button', { name: 'Anche da me si dice così' }).click();
    await page.getByRole('link', { name: /Entra per aggiungere/ }).click();
    const email = uniqueEmail('forme');
    await page.getByLabel('La tua email').fill(email);
    await page.getByRole('button', { name: /Mandami il link/ }).click();
    await page.goto(await linkFromMail(email));
    await page.getByRole('button', { name: /^Entra/ }).click();
    await page.getByRole('textbox', { name: 'Soprannome' }).fill(`E2E forme ${Date.now().toString(36).slice(-4)}`);
    await page.getByLabel(/Ho almeno 14 anni/).check();
    await page.getByRole('button', { name: /Comincia/ }).click();

    // ---- solo il paese ------------------------------------------------------------------------
    await expect(page).toHaveURL(/\/parola\/\?p=casa&aggiungi=1&forma=[0-9a-f-]+&modo=anche$/);
    const dentro = domu.locator('#modulo');
    await expect(dentro.getByRole('heading', { name: 'Anche da me si dice così' })).toBeVisible();
    await expect(page.getByLabel('Come si dice', { exact: true })).toBeHidden();
    await expect(page.locator('#r-lingua')).toBeHidden();
    await dentro.getByRole('button', { name: 'Aggiungi il mio paese' }).click();
    await expect(page.getByText('Scegli il paese.', { exact: true })).toBeVisible();
    const paese = page.getByRole('combobox', { name: /Paese/ });
    await paese.fill('Sorso');
    await paese.press('Enter');
    await expect(page.locator('#nota-paese')).toContainText('si parla di solito un\'altra lingua');
    await paese.fill('Cagliari');
    await paese.press('Enter');
    await expect(page.locator('#nota-paese')).toContainText('coincide con quella della forma');
    await senzaScorrimento();
    await dentro.getByRole('button', { name: 'Aggiungi il mio paese' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    const mia = campidanese.locator('li.mia');
    await expect(mia).toContainText('domu');
    await expect(mia).toContainText('Cagliari');
    await expect(mia).toContainText('In attesa di un curatore · la vedi solo tu');
    const mie = (await (await ctx.request.get(`${BASE}/api/v1/me/proposals`)).json()) as Mine[];
    expect(mie.find((p) => p.status === 'pending')).toMatchObject({ text: 'domu', language: 'sro', place: 'Cagliari' });
    await mia.getByRole('button', { name: 'Ritira' }).click();
    await mia.getByRole('button', { name: 'Ritira' }).click();
    await expect(campidanese.locator('li.mia')).toHaveCount(0);
    // dopo il ritiro resta la riga in fondo, non il vecchio riquadro
    await expect(page.locator('#piede')).toBeVisible();
    await expect(page.locator('#invito')).toBeHidden();

    // ---- un altro modo: la lingua è quella della forma, e il paese non la cambia ----------------
    await domu.locator('b').click();
    await domu.getByRole('button', { name: 'Da me si dice in un altro modo' }).click();
    await expect(page.getByRole('heading', { name: 'Da me si dice in un altro modo' })).toBeVisible();
    await expect(page.locator('#parti')).toHaveText('Parti da domu · Sardo campidanese');
    await expect(page.getByRole('radio', { name: 'Sardo campidanese' })).toBeChecked();
    await paese.fill('Sorso');
    await paese.press('Enter');
    await expect(page.getByRole('radio', { name: 'Sardo campidanese' })).toBeChecked();
    await expect(page.locator('li.fr.aperta')).toHaveCount(0);
    await expect(page.locator('#paese-lingua')).toBeEmpty();      // niente di rimasto da «anche»
    await senzaScorrimento();
    await page.getByRole('button', { name: 'Annulla' }).click();
    // si torna alla forma da cui si era partiti
    await expect(domu.getByRole('button', { name: 'Da me si dice in un altro modo' })).toBeFocused();
    await domu.locator('b').click();

    // ---- dalla riga in fondo: stesso modulo, nessuna lingua scelta ------------------------------
    await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    await expect(page.locator('input[name=lingua]:checked')).toHaveCount(0);
    await expect(page.locator('#parti')).toBeHidden();
    await page.getByRole('button', { name: 'Annulla' }).click();

    // ---- «Segnala un errore» dalla forma: già puntato su di lei ---------------------------------
    await domu.locator('b').click();
    await domu.getByRole('button', { name: 'Segnala un errore' }).click();
    await expect(page.getByLabel('Che cosa').locator('option:checked')).toContainText('«domu» · Sardo campidanese');
  } finally {
    await ritiraTutto(ctx);
    await ctx.close();
  }
});

// Dati finti solo nel browser: niente di questo entra nell'archivio.
test('parola: una riga che unisce fonte importata e persone cita entrambe; la pagina di una frase resta a righe', async ({ page }) => {
  const forma = (extra: object) => ({ text: '[ESEMPIO]', language: 'sdc', languageName: 'Sassarese', place: null, id: crypto.randomUUID(), voices: [], credit: null, author: null, ...extra });
  const credit = { license: 'CC BY-SA 4.0', sources: [{ name: '[ESEMPIO] fonte', url: 'https://example.org/' }], reviewed: false };
  await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: { results: [{ unitId: 'u1', italian: 'e2e-unita', category: 'nome m', example: null,
    forms: [forma({ credit }), forma({ place: 'Sorso', author: '[ESEMPIO] Maria' })] }] } }));
  await page.goto('/parola/?p=e2e-unita');
  const riga = page.locator('li.fr');
  await expect(riga).toHaveCount(1);
  await expect(riga).toContainText('Sorso');
  await expect(riga.locator('.fr-fonte')).toHaveText(['Scritta anche da [ESEMPIO] Maria']);          // la CC BY-SA sta nella «i» e sotto le forme
  await riga.getByRole('button', { name: /Da dove viene/ }).click();
  await expect(riga.getByRole('group', { name: 'Fonte' })).toContainText('[ESEMPIO] fonte. Licenza CC BY-SA 4.0');

  await page.route('**/api/v1/phrases/daily/**', (r) => r.fulfill({ json: { results: [{ unitId: 'f1', italian: '[ESEMPIO] frase', category: 'saluti', example: null,
    forms: [forma({ place: 'Sorso' })] }] } }));
  await page.goto('/frase/?id=e2e');
  await expect(page.locator('#categorie ul.righe > li')).toContainText(['Sorso']);
  await expect(page.getByRole('button', { name: '+ Aggiungi come si dice' })).toBeVisible();
  await expect(page.locator('#piede')).toBeHidden();
});
