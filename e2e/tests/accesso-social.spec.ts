// SPDX-License-Identifier: AGPL-3.0-or-later
// Accesso con Google, Apple e Macondo, col doppio locale (`make up-social`): nessun account vero.
import { expect, test, type Page } from '@playwright/test';
import { esciDaLimbas, uniqueEmail } from '../helpers';

// Da /entra/ senza pagina di partenza, dopo l'accesso si va alla Home.
const HOME = (u: URL) => u.host === HOST && u.pathname === '/';
const nickname = () => `Social ${Date.now().toString(36).slice(-4)}`;

/** Dalla pagina /entra/ al provider finto, e di nuovo al sito. */
async function viaProvider(page: Page, provider: 'google' | 'apple' | 'macondo', email: string, opts: { senzaEmail?: boolean; annulla?: boolean } = {}) {
  await page.goto('/entra/');
  await page.locator(`[data-testid="accedi-${provider}"]`).click();
  await expect(page).toHaveURL(new RegExp(`accesso\\.${HOST.replace(/[.]/g, '\\.')}/${provider}/authorize`));
  await page.getByTestId('finto-email').fill(email);
  if (opts.senzaEmail) await page.getByTestId('finto-senza-email').check();
  await page.getByTestId(opts.annulla ? 'finto-annulla' : 'finto-entra').click();
}

import { HOST } from '../ambiente';
async function completaProfilo(page: Page) {
  await expect(page.getByRole('heading', { name: 'Come vuoi farti chiamare?' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Soprannome' }).fill(nickname());
  // un account esterno sceglie lo username (per poter entrare anche con una password) e dà il consenso qui
  await page.locator('#p-username').fill('soc' + Date.now().toString(36) + Math.random().toString(36).slice(2, 6));
  await page.locator('#s-primo').getByLabel(/Ho almeno 14 anni/).check();
  await page.getByRole('button', { name: /Comincia/ }).click();
  await expect(page).toHaveURL(HOME);
}

for (const provider of ['google', 'apple', 'macondo'] as const) {
  test(`accesso con ${provider}: primo accesso, profilo, poi di nuovo dentro senza altro`, async ({ page, context }) => {
    const email = uniqueEmail(provider);
    await viaProvider(page, provider, email);
    await expect(page).toHaveURL(/\/entra\//);
    await completaProfilo(page);
    const me = await (await page.request.get('/api/v1/me')).json();
    expect(me.email).toBe(email);

    // Esce e rientra: il profilo è completo, si va dritti alla destinazione. Apple la seconda volta non manda l'email.
    await esciDaLimbas(context);
    await viaProvider(page, provider, email, { senzaEmail: provider === 'apple' });
    await expect(page).toHaveURL(HOME);
    expect((await (await page.request.get('/api/v1/me')).json()).email).toBe(email);
  });

  test(`accesso con ${provider}: annullare dal provider riporta a /entra/ con il codice «annullato»`, async ({ page }) => {
    await viaProvider(page, provider, uniqueEmail('annulla'), { annulla: true });
    await expect(page).toHaveURL(/\/entra\/\?errore=annullato/);
    expect((await page.request.get('/api/v1/me')).status()).toBe(401);
  });
}

test('un indirizzo già registrato si collega all\'utente esistente', async ({ page, context }) => {
  const email = uniqueEmail('collega');
  await viaProvider(page, 'google', email);
  await completaProfilo(page);
  await esciDaLimbas(context);
  await viaProvider(page, 'apple', email);      // altro provider, stessa email verificata: stesso utente, profilo già completo
  await expect(page).toHaveURL(HOME);
  expect((await (await page.request.get('/api/v1/me')).json()).email).toBe(email);

  // Macondo non aggancia un account già confermato: chi lo possiede entra con username e password.
  await esciDaLimbas(context);
  await viaProvider(page, 'macondo', email);
  await expect(page).toHaveURL(/\/entra\/\?errore=usa_email/);
  expect((await page.request.get('/api/v1/me')).status()).toBe(401);
});

test('l\'elenco dei provider mostra Google e Apple col doppio acceso', async ({ request }) => {
  const res = await (await request.get('/api/v1/auth/providers')).json();
  expect(res.providers).toEqual(['google', 'apple', 'macondo']);
});
