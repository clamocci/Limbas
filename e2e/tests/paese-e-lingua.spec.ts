// SPDX-License-Identifier: AGPL-3.0-or-later
// Paese e lingua devono combaciare in ogni scrittura (docs/Da fare/2026-12-12-paese-e-lingua/contratto.md). Chiamate vere all'ambiente di
// prova, nessuna finta. Le forme sono [ESEMPIO] e non arrivano mai a un curatore: dove l'invio parte davvero la proposta si ritira.
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { signUp } from '../helpers';
import { BASE } from '../ambiente';

const run = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 5);

type Mine = { id: string; status: string };
async function ritiraTutto(ctx: BrowserContext) {
  const r = await ctx.request.get(`${BASE}/api/v1/me/proposals`);
  if (!r.ok()) return;
  for (const p of (await r.json()) as Mine[])
    if (p.status === 'pending') await ctx.request.post(`${BASE}/api/v1/proposals/${p.id}/withdraw`, { headers: { Origin: BASE } });
}

/** Conta le richieste di scrittura verso il server che portano il nome di una rotta di invio. */
const contaInvii = (page: Page, rotta: RegExp) => {
  const visti: string[] = [];
  page.on('request', (r) => { if (r.method() === 'POST' && rotta.test(r.url())) visti.push(r.url()); });
  return visti;
};

async function scegliComune(page: Page, scritto: string, nome = scritto) {
  const paese = page.getByRole('combobox', { name: /Paese/ });
  await paese.fill(scritto);
  await page.getByRole('option', { name: new RegExp(`^${nome}`) }).first().click();
  return paese;
}

test('«Aggiungi come si dice»: il paese comanda, il disaccordo si dice subito e l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pel', { nickname: 'Pel ' + run().slice(-4) });
    await page.goto('/parola/?p=questo&aggiungi=1');
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);

    // 1. Nuoro: la lingua è il nuorese; scegliere il sassarese dà l'errore sul campo, e «Manda» non chiama il server
    const paese = await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await expect(page.locator('#nota-lingua')).toContainText('A Nuoro si parla sardo nuorese.');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] pel ${run()}`);
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await expect(page.getByText('Manca qualcosa: guarda i campi segnati.')).toBeVisible();
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();
    expect(invii).toHaveLength(0);

    // 2. il paese comanda: Sassarese scelto prima, poi un altro paese e la lingua cambia
    await paese.fill('');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await expect(page.locator('#err-lingua')).toBeHidden();

    // paese vuoto: nessun controllo, si manda (e si ritira)
    await paese.fill('');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('un comune con più lingue ammesse (Olbia): la principale si propone, l\'altra ammessa passa, una estranea no', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pol', { nickname: 'Pol ' + run().slice(-4) });
    await page.goto('/parola/?p=questo&aggiungi=1');
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);

    await scegliComune(page, 'Olbia');
    await expect(page.getByRole('radio', { name: 'Sardo logudorese' })).toBeChecked();
    await expect(page.locator('#nota-lingua')).toContainText('A Olbia si parla sardo logudorese o gallurese.');
    // l'altra lingua ammessa non dà errore e resta scelta
    await page.locator('#modulo').getByText('Gallurese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await expect(page.getByRole('radio', { name: 'Gallurese' })).toBeChecked();
    // una lingua non ammessa sì, con tutte le ammesse nell'elenco
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Olbia si parla sardo logudorese o gallurese, non sassarese.');
    // si manda in gallurese (e si ritira)
    await page.locator('#modulo').getByText('Gallurese', { exact: true }).click();
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] pol ${run()}`);
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('«Anche da me si dice così»: la lingua è fissa, i comuni di un\'altra lingua sono in grigio e non si scelgono', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pea', { nickname: 'Pea ' + run().slice(-4) });
    await page.goto('/parola/?p=casa');
    const domu = page.locator('li.fr-gruppo[data-lingua=sro] li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
    await domu.locator('b').click();
    await domu.getByRole('button', { name: 'Anche da me si dice così' }).click();
    const dentro = page.locator('#modulo');
    await expect(dentro.getByRole('heading', { name: 'Anche da me si dice così' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);
    const paese = page.getByRole('combobox', { name: /Paese/ });

    await paese.fill('Nuoro');
    const nuoro = page.getByRole('option', { name: /^Nuoro/ });
    await expect(nuoro).toBeVisible();
    await expect(nuoro).toHaveAttribute('aria-disabled', 'true');
    await nuoro.click({ force: true });
    await expect(paese).toHaveValue('Nuoro');
    await paese.blur();
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese, non sardo campidanese. Se da te si dice in un\'altra lingua, usa «Da me si dice in un altro modo».');
    await dentro.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese');
    expect(invii).toHaveLength(0);

    // Cagliari è della lingua: sceglibile, e si manda
    await paese.fill('Cagliari');
    await expect(page.getByRole('option', { name: /^Cagliari/ })).not.toHaveAttribute('aria-disabled', 'true');
    await paese.press('Enter');
    await dentro.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('aggiungi una parola e aggiungi una frase: il disaccordo si blocca sul campo, l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pep', { nickname: 'Pep ' + run().slice(-4) });
    const invii = contaInvii(page, /\/v1\/(words|sayings)$/);

    await page.goto('/parole/aggiungi/');
    await expect(page.locator('#modulo')).toBeVisible();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await page.getByRole('radio', { name: 'Sassarese' }).check();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await page.locator('#forma').fill(`e2epaese${run().replace(/\d/g, 'a')}`);
    await page.locator('#italiano').fill('zucchero');
    await page.getByRole('button', { name: 'Aggiungi la parola' }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    expect(invii).toHaveLength(0);

    await page.goto('/frasi/aggiungi/');
    await expect(page.locator('#modulo')).toBeVisible();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await page.locator('#modulo .chips').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await page.getByLabel('Come si dice', { exact: true }).fill('[ESEMPIO] paese');
    await page.getByLabel('Cosa vuol dire').fill('[ESEMPIO] significato');
    await page.getByRole('button', { name: /^Aggiungi il (proverbio|modo di dire)$/ }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    expect(invii).toHaveLength(0);
  } finally {
    await ctx.close();
  }
});

test('modulo della cultura: il disaccordo si dice sul campo e l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pec', { nickname: 'Pec ' + run().slice(-4) });
    const invii = contaInvii(page, /\/v1\/culture\/contributions$/);
    await page.goto('/cultura/aggiungi/filastrocca/');
    await expect(page.locator('#modulo')).toBeVisible();
    await page.locator('#paese').fill('Nuoro');
    await page.locator('#lista-paesi li', { hasText: 'Nuoro' }).first().click();
    await expect(page.locator('input[name=lingua][value=nuorese]')).toBeChecked();
    await page.locator('label.chip', { hasText: 'Sassarese' }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await page.getByRole('button', { name: /^Aggiungi/ }).last().click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    expect(invii).toHaveLength(0);
  } finally {
    await ctx.close();
  }
});

test('una parola alla volta: i comuni della lingua vengono prima, gli altri sono spenti', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'peu', { nickname: 'Peu ' + run().slice(-4) });
    await page.goto('/parole/parola/?lingua=sdc');
    const luogo = page.locator('#luogo');
    await expect(luogo).toBeVisible({ timeout: 30_000 });
    await luogo.fill('S');
    const voci = page.locator('#lista-paesi li');
    await expect(voci.first()).toBeVisible();
    await expect(voci.first()).not.toHaveAttribute('aria-disabled', 'true');
    await luogo.fill('Nuoro');
    const nuoro = page.getByRole('option', { name: /^Nuoro/ });
    await expect(nuoro).toHaveAttribute('aria-disabled', 'true');
    await luogo.blur();
    await expect(page.locator('#err-luogo')).toContainText('A Nuoro si parla sardo nuorese: qui stai scrivendo in sassarese.');
    await luogo.fill('Sassari');
    await page.getByRole('option', { name: /^Sassari/ }).first().click();
    await expect(luogo).toHaveValue('Sassari');
    await expect(page.locator('#err-luogo')).toBeHidden();
  } finally {
    await ctx.close();
  }
});

test('rete di sicurezza: una scrittura diretta in disaccordo è un 422 con il corpo del contratto', async ({ browser }) => {
  test.setTimeout(60_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pes', { nickname: 'Pes ' + run().slice(-4) });
    const parola = (await (await ctx.request.get(`${BASE}/api/v1/word?it=questo`)).json()) as { results: { unitId: string }[] };
    const r = await ctx.request.post(`${BASE}/api/v1/units/${parola.results[0].unitId}/proposals`, {
      headers: { Origin: BASE }, data: { language: 'sdc', text: `[ESEMPIO] ${run()}`, comune: 'Nuoro' },
    });
    expect(r.status()).toBe(422);
    const corpo = await r.json();
    expect(corpo).toMatchObject({ error: 'place_language_mismatch', place: 'Nuoro', language: 'sdc', expected: 'nuorese' });
    expect(corpo.accepted).toContain('nuorese');
    // una lingua ammessa in un comune con più lingue passa
    const ok = await ctx.request.post(`${BASE}/api/v1/units/${parola.results[0].unitId}/proposals`, {
      headers: { Origin: BASE }, data: { language: 'sdn', text: `[ESEMPIO] ${run()}`, comune: 'Olbia' },
    });
    expect(ok.status()).toBe(201);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});
