// SPDX-License-Identifier: AGPL-3.0-or-later
// La testata non «vibra» cambiando scheda: le voci stanno ferme, alla stessa altezza, già prima che il server dica chi si è.
import { expect, test, type Page } from '@playwright/test';
import { signUp } from '../helpers';

const posizioni = (page: Page) => page.$$eval('.nav-voci > a, .nav-voci #contrib-btn, #user-slot .utente:not([hidden])', (a) => a.map((e) => {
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
