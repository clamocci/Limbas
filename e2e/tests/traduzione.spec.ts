// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';
import { goToPhraseWithPlaceholder, signUp } from '../helpers';
import { BASE, psql } from '../ambiente';
const run = Date.now().toString(36);

test('un volontario entra con il link, propone, sbaglia un segnaposto, salta e un altro sostiene la proposta', async ({ browser }) => {
  test.setTimeout(120_000);
  // ---- A: entra con il link letto dalla posta ----------------------------------------------
  const ctxA = await browser.newContext(test.info().project.use);
  const a = await ctxA.newPage();
  await signUp(a, 'a');

  // ---- A: una frase con segnaposto; se ne toglie uno vede l'errore e «Invia» resta spento --------
  await goToPhraseWithPlaceholder(a);
  const italiano = (await a.locator('#frase').innerText()).trim();
  const chips = await a.locator('#frase .sp').allInnerTexts();
  const proposta = `[ESEMPIO] ${chips.join(' ')} ${run}`;      // tutte le parti colorate, nello stesso numero
  const area = a.getByLabel(/Come lo diresti/);

  await area.fill(`[ESEMPIO] senza parti colorate ${run}`);
  await expect(a.locator('#err')).toBeVisible();
  await expect(a.locator('#err-testo')).toContainText(/Manca|devono/);
  await expect(a.getByRole('button', { name: /Invia/ })).toBeDisabled();

  // un tocco sul segnaposto lo rimette al suo posto
  await area.fill('[ESEMPIO] ');
  for (const c of [...new Set(chips)]) await a.locator('#inserisci').getByRole('button', { name: c, exact: true }).click();
  expect(await area.inputValue()).toContain(chips[0]);
  await area.fill(proposta);
  await expect(a.locator('#err')).toBeHidden();
  await expect(a.getByRole('button', { name: /Invia/ })).toBeEnabled();

  await a.getByRole('button', { name: /Invia/ }).click();
  await expect(a.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

  // ---- A: salta la frase successiva e ne vede un'altra -------------------------------------
  await a.getByRole('button', { name: /Prossima frase/ }).click();
  await expect(a.locator('#frase')).toBeVisible();
  const seconda = (await a.locator('#frase').innerText()).trim();
  expect(seconda).not.toBe(italiano);
  await a.getByRole('button', { name: 'Salta' }).click();
  await expect(a.locator('#frase')).not.toHaveText(seconda);

  // ---- B: nuovo volontario; vede la proposta di A e la sostiene --------------------------------
  const ctxB = await browser.newContext(test.info().project.use);
  const b = await ctxB.newPage();
  await signUp(b, 'b');
  // Una frase libera passa sempre prima di una con proposte altrui, e nell'intero elenco ce ne sono troppe: B arriva a quella di A
  // restando nella sua sezione, dove salta le libere finché la raggiunge.
  const sezione = psql(`SELECT coalesce(u."Section", 'Altro') FROM limbas.proposals p JOIN limbas.units u ON u."Id" = p."UnitId" WHERE p."Text" = '${proposta.replace(/'/g, "''")}' LIMIT 1`);
  expect(sezione, 'la sezione della frase di A').not.toBe('');
  const url = new URL(b.url());
  url.searchParams.set('sezione', sezione);
  await b.goto(url.pathname + url.search);
  let trovata = false;
  for (let i = 0; i < 40 && !trovata; i++) {
    await expect(b.locator('#frase')).toBeVisible();
    if ((await b.locator('#frase').innerText()).trim() === italiano) {
      const card = b.locator('.proposta', { hasText: run });
      if (await card.count()) {
        await expect(card.first()).toContainText('nessuno ancora');
        await card.first().getByRole('button', { name: 'Va bene così' }).click();
        trovata = true;
        break;
      }
    }
    const prima = (await b.locator('#frase').innerText()).trim();
    await b.getByRole('button', { name: 'Salta' }).click();
    await expect(b.locator('#frase')).not.toHaveText(prima);
  }
  expect(trovata, 'B non ha visto la proposta di A').toBeTruthy();
  // D12: dopo «Va bene così» passa subito a un'altra frase
  await expect.poll(async () => (await b.locator('#frase').innerText()).trim()).not.toBe(italiano);

  // ---- A: in «I miei contributi» la sua proposta è in attesa, con un sostegno --------------
  await a.goto('/traduci/contributi/');
  const riga = a.locator('.riga', { hasText: run });
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('In attesa');
  await expect(riga.getByRole('button', { name: 'Ritira la proposta' })).toBeVisible();

  await ctxA.close();
  await ctxB.close();
});

test('si può ritirare una proposta in attesa e cancellare l\'account', async ({ page }) => {
  await signUp(page, 'r');
  await goToPhraseWithPlaceholder(page);
  const chips = await page.locator('#frase .sp').allInnerTexts();
  await page.getByLabel(/Come lo diresti/).fill(`[ESEMPIO] ${chips.join(' ')} ritira ${run}`);
  await page.getByRole('button', { name: /Invia/ }).click();
  await expect(page.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

  await page.goto('/traduci/contributi/');
  const riga = page.locator('.riga', { hasText: `ritira ${run}` });
  await riga.getByRole('button', { name: 'Ritira la proposta' }).click();
  await expect(riga).toContainText('Ritirata da te');

  await page.goto('/profilo/');
  await page.getByRole('button', { name: 'Cancella il mio account' }).click();
  await page.getByRole('button', { name: "Cancella l'account" }).click();
  await expect.poll(() => new URL(page.url()).pathname).toBe('/');   // dopo la cancellazione si torna alla home
  await page.goto('/traduci/contributi/');
  await expect(page).toHaveURL(/\/entra\//);           // la sessione non c'è più
});

test('un link usato o inventato non fa entrare, e un vecchio link dell\'accesso senza password lo dice', async ({ page }) => {
  await page.goto('/entra/conferma/?token=lnk_inventato');
  await page.getByLabel('La password che hai scelto').fill('x');
  await page.getByRole('button', { name: /^Conferma/ }).click();
  await expect(page.getByRole('heading', { name: 'Questo link non vale più' })).toBeVisible();
  expect((await page.request.get('/api/v1/me')).status()).toBe(401);
  await page.goto('/entra/?token=lnk_di_una_volta');
  await expect(page.locator('#err-social')).toContainText('non vale più');
  await expect(page.getByRole('tab', { name: 'Entra' })).toBeVisible();
});

test('da telefono e da computer la pagina non scorre in orizzontale, anche con un soprannome lunghissimo', async ({ page }) => {
  await signUp(page, 'w', { nickname: 'SoprannomeLunghissimoSenzaSpazi1234567890' });
  for (const url of ['/traduci/', '/traduci/frase/?lingua=sdc', '/traduci/contributi/', '/profilo/']) {
    await page.goto(url);
    await page.waitForLoadState('networkidle');
    const larghi = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
    expect(larghi, url).toBeFalsy();
  }
});

test('da telefono il menu ☰ si apre e porta alle pagine', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il ☰ c\'è solo su telefono');
  await page.goto('/traduci/');
  const pannello = page.locator('#menu-pannello');
  await expect(pannello).toBeHidden();
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(pannello).toBeVisible();
  await expect(pannello.getByRole('link', { name: 'Traduci Macondo' })).toBeVisible();
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(pannello).toBeHidden();
});

test('un indirizzo esterno in «next» non porta fuori dal sito', async ({ page }) => {
  await signUp(page, 'n');
  for (const evil of ['/\\evil.example/x', '//evil.example', 'https://evil.example', '/%09/evil.example']) {
    await page.goto('/entra/?next=' + encodeURIComponent(evil), { waitUntil: 'commit' }).catch(() => {});
    // già entrato: viene mandato via da /entra/, ma sempre su limbas.localhost (anche /%09/… resta un percorso nostro)
    await page.waitForURL((u) => !u.pathname.startsWith('/entra'), { timeout: 15_000 });
    expect(new URL(page.url()).origin).toBe(BASE);
  }
});
