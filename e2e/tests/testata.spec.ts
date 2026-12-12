// SPDX-License-Identifier: AGPL-3.0-or-later
// La testata non «vibra» cambiando scheda: le voci stanno ferme, alla stessa altezza, già prima che il server dica chi si è.
import { expect, test, type Page } from '@playwright/test';
import { signUp } from '../helpers';

const posizioni = (page: Page) => page.$$eval('.nav-voci > a, .nav-voci #contrib-btn, .nav-voci #progetto-btn, #user-slot .utente:not([hidden])', (a) => a.map((e) => {
  const r = e.getBoundingClientRect();
  return `${(e.getAttribute("aria-label") ?? e.textContent)!.trim()} ${Math.round(r.x)},${Math.round(r.y)}`;
}));

test('testata: stesse posizioni su ogni scheda, da ospite e da entrato', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono le voci stanno nel menu ☰');
  const giro = async () => {
    await page.goto('/archivio/');
    const attese = await posizioni(page);
    // il server risponde con calma: le posizioni devono essere giuste anche prima
    await page.route('**/api/v1/me', async (r) => { await new Promise((ok) => setTimeout(ok, 1000)); await r.continue(); });
    for (const u of ['/', '/atlante/', '/frasi/', '/dati-aperti/']) {
      await page.goto(u);
      expect(await posizioni(page), u).toEqual(attese);
      await page.waitForResponse('**/api/v1/me');
      expect(await posizioni(page), u + ' dopo la risposta').toEqual(attese);
    }
    await page.unroute('**/api/v1/me');
    return attese;
  };
  expect((await giro()).at(-1)).toMatch(/^Entra /);
  await signUp(page, 'testata', { nickname: 'E2E testata ' + Date.now().toString(36).slice(-4) });
  expect((await giro()).at(-1)).toMatch(/E2E testata/);
});

test('«Il progetto»: la tendina ha «Chi siamo» e «Contattaci», la voce è attiva su entrambe e la testata non scorre', async ({ page }, info) => {
  const senzaScorrimento = async () =>
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
  for (const [url, nome] of [['/chi-siamo/', 'Chi siamo'], ['/contatti/', 'Contattaci']]) {
    await page.goto(url);
    if (info.project.name === 'computer') {
      const btn = page.locator('#progetto-btn');
      const menu = page.locator('#progetto-menu');
      await expect(btn).toHaveText('Il progetto');
      await expect(btn).toHaveAttribute('aria-expanded', 'false');
      await expect(menu).toBeHidden();
      await expect(btn).toHaveAttribute('aria-current', 'page');
      await expect(btn).toHaveCSS('border-bottom-color', 'rgb(169, 82, 44)');
      await btn.click();
      await expect(btn).toHaveAttribute('aria-expanded', 'true');
      await expect(menu.getByRole('menuitem')).toHaveCount(2);
      await expect(menu.getByRole('menuitem').nth(0)).toContainText('Chi siamo');
      await expect(menu.getByRole('menuitem').nth(0)).toHaveAttribute('href', '/chi-siamo/');
      await expect(menu.getByRole('menuitem').nth(1)).toContainText('Contattaci');
      await expect(menu.getByRole('menuitem').nth(1)).toHaveAttribute('href', '/contatti/');
      await expect(menu.getByRole('menuitem', { name: new RegExp('^' + nome) })).toHaveAttribute('aria-current', 'page');
      await page.screenshot({ path: `/private/tmp/claude-501/s/009729489878/scratchpad/progetto-aperto-${nome === 'Chi siamo' ? 'chi' : 'contatti'}-1440.png`, clip: { x: 0, y: 0, width: 1440, height: 420 } });
      await page.keyboard.press('Escape');
      await expect(menu).toBeHidden();
      await btn.click();
      await page.mouse.click(300, 600);
      await expect(menu).toBeHidden();
      // la testata resta su una riga
      const y = await page.$$eval('.nav-voci > a, #contrib-btn, #progetto-btn', (e) => new Set(e.map((x) => Math.round(x.getBoundingClientRect().y))).size);
      expect(y).toBe(1);
      expect(await page.locator('.testata-wrap').evaluate((e) => e.getBoundingClientRect().height)).toBeLessThanOrEqual(90);
      // si arriva alle due pagine dalla tendina
      await btn.click();
      await menu.getByRole('menuitem', { name: nome === 'Chi siamo' ? /^Contattaci/ : /^Chi siamo/ }).click();
      await expect(page).toHaveURL(nome === 'Chi siamo' ? /\/contatti\/$/ : /\/chi-siamo\/$/);
      await expect(page.locator('#progetto-btn')).toHaveAttribute('aria-current', 'page');
    } else {
      await page.locator('#menu-tel').click();
      const pannello = page.locator('#pannello-voci');
      await expect(pannello.locator('.mp-et').last()).toHaveText('Il progetto');
      await expect(pannello.getByRole('link', { name: nome })).toHaveAttribute('aria-current', 'page');
      await expect(pannello.getByRole('link', { name: 'Chi siamo' })).toHaveAttribute('href', '/chi-siamo/');
      await expect(pannello.getByRole('link', { name: 'Contattaci' })).toHaveAttribute('href', '/contatti/');
      await page.screenshot({ path: `/private/tmp/claude-501/s/009729489878/scratchpad/progetto-pannello-${nome === 'Chi siamo' ? 'chi' : 'contatti'}-390.png`, fullPage: true });
    }
    await senzaScorrimento();
  }
});

test('«Revisione» dei curatori resta prima di «Il progetto»', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono è nel pannello, stesso script');
  await page.route('**/api/v1/me', (r) => r.fulfill({ json: { email: 'c@e2e.test', nickname: 'Curatore', profileComplete: true, isAdmin: false, avatar: null, curatorLanguages: ['sc'] } }));
  await page.goto('/archivio/');
  const ordine = await page.locator('.nav-voci > a, .nav-voci > span > a, .nav-voci > span > button.nav-btn').evaluateAll((e) => e.map((x) => x.textContent!.trim()));
  expect(ordine.slice(-2)).toEqual(['Revisione', 'Il progetto']);
});
