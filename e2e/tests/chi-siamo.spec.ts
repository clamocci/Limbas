// SPDX-License-Identifier: AGPL-3.0-or-later
// «Chi siamo»: la pagina, la voce nel menu (computer e telefono), «Contatti» nel piede e l'invito a scriverci.
import { expect, test, type Page } from '@playwright/test';

const senzaScorrimentoOrizzontale = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);

test('la pagina si apre e dice chi siamo', async ({ page }) => {
  const r = await page.goto('/chi-siamo/');
  expect(r!.status()).toBe(200);
  await expect(page).toHaveTitle(/Chi siamo · Limbas/);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Vogliamo che nessuna parola di Sardegna vada perduta');
  for (const t of ['Non è di una persona sola: è di tutta la comunità', 'Una comunità, prima di tutto', 'Dati liberi, per tutti e tutte', 'Limbas e Macondo, un solo progetto'])
    await expect(page.getByRole('heading', { level: 2, name: t })).toBeVisible();
  // il link a «Fonti e licenze» sta sia nella sezione in evidenza sia nella carta «Dati liberi»
  const fonti = page.getByRole('link', { name: 'Fonti e licenze →' });
  await expect(fonti).toHaveCount(2);
  for (const l of await fonti.all()) await expect(l).toHaveAttribute('href', '/dati-aperti/#licenze');
  await expect(page.getByRole('link', { name: 'Scopri Macondo ↗' })).toHaveAttribute('href', 'https://macondoapp.eu/');
  await senzaScorrimentoOrizzontale(page);
});

test('«Chi siamo» è nel menu ed è la voce attiva; la testata non va a capo né scorre', async ({ page }, info) => {
  await page.goto('/chi-siamo/');
  if (info.project.name === 'computer') {
    const voci = page.locator('.nav-voci > a');
    expect(await voci.allTextContents()).toEqual(['Parole', 'Frasi e proverbi', 'Atlante']);   // «Cultura», «Contribuisci» e «Il progetto» hanno la loro tendina
    const voce = page.locator('#progetto-btn');
    await expect(voce).toHaveClass(/attiva/);
    await expect(voce).toHaveCSS('border-bottom-color', 'rgb(169, 82, 44)');                       // la voce attiva ha la riga color terra
    await expect(page.locator('.nav-voci').getByRole('link', { name: 'Atlante' })).toHaveCSS('border-bottom-color', 'rgba(0, 0, 0, 0)');
    // Larghezze da computer: la testata resta su una riga e la pagina non scorre di lato.
    for (const larghezza of [1440, 1100, 880]) {
      await page.setViewportSize({ width: larghezza, height: 800 });
      const alte = await page.$$eval('.testata-wrap, .nav-voci > a, #contrib-btn, #progetto-btn', (e) => e.map((x) => Math.round(x.getBoundingClientRect().height)));
      const testata = alte[0];
      expect(testata, `testata a ${larghezza}px`).toBeLessThanOrEqual(90);
      const y = await page.$$eval('.nav-voci > a, #contrib-btn, #progetto-btn', (e) => new Set(e.map((x) => Math.round(x.getBoundingClientRect().y))).size);
      expect(y, `voci su una riga a ${larghezza}px`).toBe(1);
      await senzaScorrimentoOrizzontale(page);
    }
  } else {
    await expect(page.locator('.nav-voci')).toBeHidden();
    await page.locator('#menu-tel').click();
    const voce = page.locator('#pannello-voci').getByRole('link', { name: 'Chi siamo' });
    await expect(voce).toBeVisible();
    await expect(voce).toHaveAttribute('aria-current', 'page');
    await expect(voce).toHaveAttribute('href', '/chi-siamo/');
    await senzaScorrimentoOrizzontale(page);
  }
});

test('il piede ha «Chi siamo» e «Contatti», che porta alla pagina dei contatti', async ({ page }) => {
  await page.goto('/dati-aperti/');
  await expect(page.locator('footer').getByRole('link', { name: 'Chi siamo' })).toHaveAttribute('href', '/chi-siamo/');
  await page.locator('footer').getByRole('link', { name: 'Contatti' }).click();
  await expect(page).toHaveURL(/\/contatti\/$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Scrivici' })).toBeVisible();
});

test('in fondo a «Chi siamo» l\'invito porta ai contatti', async ({ page }) => {
  await page.goto('/chi-siamo/');
  await expect(page.locator('#cs-form')).toHaveCount(0);
  await page.getByRole('link', { name: 'Scrivici →' }).click();
  await expect(page).toHaveURL(/\/contatti\/$/);
});

test('il vecchio indirizzo /chi-siamo/#scrivici arriva ai contatti', async ({ page }) => {
  await page.goto('/chi-siamo/#scrivici');
  await expect(page).toHaveURL(/\/contatti\/$/);
  await expect(page.locator('#scrivici')).toBeVisible();
  // Il rinvio è un replace: «Indietro» non riporta su /chi-siamo/#scrivici.
  await page.goBack();
  await expect(page).not.toHaveURL(/chi-siamo/);
});

test('l\'invito in fondo a «Chi siamo» è a 17 px', async ({ page }) => {
  await page.goto('/chi-siamo/');
  expect(await page.locator('.cs-invito').evaluate((e) => getComputedStyle(e).fontSize)).toBe('17px');
});

test('da curatore (con «Revisione») la testata sta su una riga e non scorre di lato', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono le voci stanno nel menu ☰');
  await page.route('**/api/v1/me', (r) => r.fulfill({ json: { email: 'c@e2e.test', nickname: 'Curatore', profileComplete: true, isAdmin: false, avatar: null, curatorLanguages: ['sc'] } }));
  await page.goto('/chi-siamo/');
  await expect(page.locator('.nav-voci a[data-extra]')).toHaveText('Revisione');
  for (const larghezza of [1280, 1100, 900, 880]) {
    await page.setViewportSize({ width: larghezza, height: 800 });
    const y = await page.$$eval('.nav-voci > a, .nav-voci > span > a, #contrib-btn, #progetto-btn', (e) => new Set(e.map((x) => Math.round(x.getBoundingClientRect().y))).size);
    expect(y, `voci su una riga a ${larghezza}px`).toBe(1);
    expect(await page.locator('.testata-wrap').evaluate((e) => e.getBoundingClientRect().height), `testata a ${larghezza}px`).toBeLessThanOrEqual(90);
    await senzaScorrimentoOrizzontale(page);
  }
});

test('il codice sorgente si raggiunge dal piede di ogni pagina, e i loghi non sono sotto licenza libera', async ({ page }) => {
  for (const percorso of ['/', '/chi-siamo/', '/dati-aperti/', '/pagina-che-non-esiste/']) {
    await page.goto(percorso);
    await expect(page.locator('footer').getByRole('link', { name: 'Codice su GitHub' })).toHaveAttribute('href', 'https://github.com/clamocci/Limbas');
  }
  await page.goto('/chi-siamo/');
  await expect(page.getByText('non sono sotto AGPL né CC BY-SA').first()).toBeVisible();
});
