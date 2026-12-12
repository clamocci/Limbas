// SPDX-License-Identifier: AGPL-3.0-or-later
// La testata non «vibra» cambiando scheda: le voci stanno ferme, alla stessa altezza, già prima che il server dica chi si è.
import { expect, test, type Page } from '@playwright/test';
import { signUp } from '../helpers';
import { installaCulturaFinta } from '../helpers/cultura-finto';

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
      await expect(btn).not.toHaveAttribute('aria-current', /.*/);
      await expect(btn).toHaveClass(/attiva/);
      await expect(btn).toHaveCSS('border-bottom-color', 'rgb(169, 82, 44)');
      await btn.click();
      await expect(btn).toHaveAttribute('aria-expanded', 'true');
      await expect(menu.getByRole('menuitem')).toHaveCount(2);
      await expect(menu.getByRole('menuitem').nth(0)).toContainText('Chi siamo');
      await expect(menu.getByRole('menuitem').nth(0)).toHaveAttribute('href', '/chi-siamo/');
      await expect(menu.getByRole('menuitem').nth(1)).toContainText('Contattaci');
      await expect(menu.getByRole('menuitem').nth(1)).toHaveAttribute('href', '/contatti/');
      await expect(menu.getByRole('menuitem', { name: new RegExp('^' + nome) })).toHaveAttribute('aria-current', 'page');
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
      await expect(page.locator('#progetto-btn')).toHaveClass(/attiva/);
    } else {
      await page.locator('#menu-tel').click();
      const pannello = page.locator('#pannello-voci');
      await expect(pannello.locator('.mp-gb').last()).toHaveText('Il progetto');
      await expect(page.locator('#mp-b-progetto')).toHaveAttribute('aria-expanded', 'true');
      await expect(pannello.getByRole('link', { name: nome })).toHaveAttribute('aria-current', 'page');
      await expect(pannello.getByRole('link', { name: 'Chi siamo' })).toHaveAttribute('href', '/chi-siamo/');
      await expect(pannello.getByRole('link', { name: 'Contattaci' })).toHaveAttribute('href', '/contatti/');
    }
    await senzaScorrimento();
  }
});

const mockCuratore = (page: Page) => page.route('**/api/v1/me', (r) => r.fulfill({ json: { email: 'c@e2e.test', nickname: 'Curatore', profileComplete: true, isAdmin: false, avatar: null, curatorLanguages: ['sc'] } }));

test('«Revisione» dei curatori resta prima di «Il progetto», senza doppioni dopo due caricamenti', async ({ page }, info) => {
  await mockCuratore(page);
  for (const url of ['/archivio/', '/archivio/']) {
    await page.goto(url);
    if (info.project.name === 'computer') {
      const ordine = await page.locator('.nav-voci > a, .nav-voci > span > a, .nav-voci > span > button.nav-btn').evaluateAll((e) => e.map((x) => x.textContent!.trim()));
      expect(ordine.slice(-2)).toEqual(['Revisione', 'Il progetto']);
      expect(ordine.filter((x) => x === 'Revisione')).toHaveLength(1);
    } else {
      await page.locator('#menu-tel').click();
      const voci = await page.locator('#pannello-voci > *').evaluateAll((e) => e.map((x) => (x.querySelector('.mp-gb') ?? x).textContent!.trim()));
      const r = voci.indexOf('Revisione');
      expect(voci.filter((x) => x === 'Revisione')).toHaveLength(1);
      expect(r).toBeGreaterThan(voci.indexOf('Contribuisci'));
      expect(r).toBeLessThan(voci.indexOf('Il progetto'));
    }
  }
});

test('telefono: nel pannello i gruppi sono chiusi, si aprono al tocco uno alla volta e la pagina corrente apre il suo', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await page.goto('/archivio/');
  await page.locator('#menu-tel').click();
  const gruppi = { cultura: '#mp-b-cultura', contribuisci: '#mp-b-contribuisci', progetto: '#mp-b-progetto' } as const;
  for (const b of Object.values(gruppi)) {
    await expect(page.locator(b)).toBeVisible();
    await expect(page.locator(b)).toHaveAttribute('aria-expanded', 'false');
    expect((await page.locator(b).boundingBox())!.height).toBeGreaterThanOrEqual(44);
  }
  // all'apertura le voci interne non si vedono, quelle semplici sì
  await expect(page.locator('#pannello-voci > a', { hasText: 'Atlante' })).toBeVisible();
  for (const p of ['#mp-p-cultura a', '#mp-p-contribuisci a', '#mp-p-progetto a']) await expect(page.locator(p).first()).toBeHidden();
  // «Cultura» si apre, «Contribuisci» resta chiuso
  await page.locator(gruppi.cultura).click();
  await expect(page.locator(gruppi.cultura)).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#pannello-voci a.mp-cu')).toHaveText(['Filastrocche', 'Indovinelli', 'Poesie', 'Curiosità']);
  await expect(page.locator('#pannello-voci a.mp-cu').first()).toBeVisible();
  await expect(page.locator('#mp-p-contribuisci a').first()).toBeHidden();
  // «Contribuisci» chiude «Cultura»
  await page.locator(gruppi.contribuisci).click();
  await expect(page.locator(gruppi.contribuisci)).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator(gruppi.cultura)).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#mp-p-contribuisci a').first()).toBeVisible();
  await expect(page.locator('#mp-p-cultura a').first()).toBeHidden();
  // tastiera: Esc chiude il gruppo aperto
  await page.locator('#mp-p-contribuisci a').first().focus();
  await page.keyboard.press('Escape');
  await expect(page.locator(gruppi.contribuisci)).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator(gruppi.contribuisci)).toBeFocused();
  // Invio apre
  await page.locator(gruppi.progetto).focus();
  await page.keyboard.press('Enter');
  await expect(page.locator('#mp-p-progetto a').first()).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
});

test('telefono: su una pagina di Cultura il gruppo parte aperto e la voce corrente è segnata', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await page.goto('/cultura/poesie/');
  await page.locator('#menu-tel').click();
  await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#mp-b-contribuisci')).toHaveAttribute('aria-expanded', 'false');
  const voce = page.locator('#pannello-voci a.mp-cu', { hasText: 'Poesie' });
  await expect(voce).toBeVisible();
  await expect(voce).toHaveAttribute('aria-current', 'page');
  await expect(page.locator('#pannello-voci a.mp-cu[aria-current=page]')).toHaveCount(1);
});

test('telefono: il blocco dell\'utente è chiuso, si apre al tocco, chiude e si fa chiudere dagli altri gruppi', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await signUp(page, 'tg', { nickname: 'Tg ' + Date.now().toString(36).slice(-4) });
  await page.goto('/archivio/');
  await page.locator('#menu-tel').click();
  const riga = page.locator('#mp-b-utente');
  await expect(riga).toBeVisible();
  await expect(riga).toHaveAttribute('aria-expanded', 'false');
  expect((await riga.boundingBox())!.height).toBeGreaterThanOrEqual(44);
  await expect(page.locator('#mp-p-utente a').first()).toBeHidden();
  await expect(page.locator('#mp-email')).toBeHidden();
  await expect(page.locator('#mp-utente .mp-esci')).toBeHidden();
  // si apre: voci ed email, «Cultura» resta chiuso
  await riga.click();
  await expect(riga).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#mp-p-utente a:visible')).toHaveText(['I miei contributi', 'Il mio profilo']);
  await expect(page.locator('#mp-p-utente a').first()).toBeVisible();
  await expect(page.locator('#mp-utente .mp-esci')).toBeVisible();
  await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'false');
  // «Cultura» chiude il blocco dell'utente
  await page.locator('#mp-b-cultura').click();
  await expect(riga).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#mp-p-utente a').first()).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
});

test('telefono: su /profilo/ il blocco dell\'utente parte aperto con la voce corrente segnata', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await signUp(page, 'tp', { nickname: 'Tp ' + Date.now().toString(36).slice(-4) });
  await page.goto('/profilo/');
  await page.locator('#menu-tel').click();
  await expect(page.locator('#mp-b-utente')).toHaveAttribute('aria-expanded', 'true');
  const voce = page.locator('#mp-p-utente a', { hasText: 'Il mio profilo' });
  await expect(voce).toBeVisible();
  await expect(voce).toHaveAttribute('aria-current', 'page');
  await expect(page.locator('#mp-p-utente a[aria-current=page]')).toHaveCount(1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
});

const aperti = (page: Page) => page.locator('#pannello-voci .mp-gr.aperto, #mp-utente.aperto').count();

test('telefono: chiudere e riaprire il pannello riporta allo stato di partenza', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await page.goto('/archivio/');
  await page.locator('#menu-tel').click();
  await page.locator('#mp-b-progetto').click();
  await expect(page.locator('#mp-b-progetto')).toHaveAttribute('aria-expanded', 'true');
  await page.locator('#menu-tel').click();
  await page.locator('#menu-tel').click();
  await expect(page.locator('#mp-b-progetto')).toHaveAttribute('aria-expanded', 'false');
  expect(await aperti(page)).toBe(0);
});

test('telefono: a gruppi chiusi Tab non raggiunge le voci interne', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await signUp(page, 'tb', { nickname: 'Tb ' + Date.now().toString(36).slice(-4) });
  await page.goto('/archivio/');
  await page.locator('#menu-tel').click();
  await page.locator('#menu-tel').focus();
  const visti = new Set<string>();
  for (let i = 0; i < 40; i++) {
    await page.keyboard.press('Tab');
    const d = await page.evaluate(() => { const e = document.activeElement as HTMLElement; return e && e.closest('.mp-gp') ? (e.textContent ?? '').trim() : ''; });
    if (d) visti.add(d);
  }
  expect([...visti]).toEqual([]);
});

test('telefono: le pagine per contribuire aprono Contribuisci con la voce segnata, e un solo gruppo è aperto', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await installaCulturaFinta(page);
  await signUp(page, 'tc', { nickname: 'Tc ' + Date.now().toString(36).slice(-4) });
  for (const url of ['/parole/aggiungi/', '/traduci/', '/contribuisci/']) {
    await page.goto(url);
    await page.locator('#menu-tel').click();
    await expect(page.locator('#mp-b-contribuisci')).toHaveAttribute('aria-expanded', 'true');
    await expect(page.locator('#mp-p-contribuisci a[aria-current=page]')).toHaveCount(url === '/contribuisci/' ? 1 : 1);
    expect(await aperti(page)).toBe(1);
  }
  for (const url of ['/cultura/aggiungi/poesia/', '/cultura/aggiungi/', '/cultura/poesie/', '/chi-siamo/', '/profilo/']) {
    await page.goto(url);
    await page.locator('#menu-tel').click();
    expect(await aperti(page), url).toBe(1);
    if (url.startsWith('/cultura/aggiungi/')) await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'false');
  }
});

test('telefono: con movimento ridotto il pannello si apre senza transizione', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'il pannello ☰ è del telefono');
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/archivio/');
  await page.locator('#menu-tel').click();
  expect(await page.locator('#mp-p-progetto').evaluate((e) => getComputedStyle(e).transitionDuration)).toBe('0s');
  expect(await page.locator('#mp-b-progetto svg').evaluate((e) => getComputedStyle(e).transitionDuration)).toBe('0s');
});
