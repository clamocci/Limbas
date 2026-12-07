// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';

// La home legge /api/v1/home e /api/v1/search nel browser. Gli stati pieno e vuoto si simulano
// con page.route (dati sintetici); la ricerca usa il server vero, su una parola dell'archivio.

const VUOTA = {
  counts: { words: 0, forms: 0, contributors: 0 },
  featured: null,
  latest: [],
  leaderboard: { month: [], all: [] },
  macondo: { language: 'sdc', languageName: 'Sassarese', approved: 0, total: 38 },
};

const PIENA = {
  counts: { words: 1, forms: 2, contributors: 2 },
  featured: {
    italian: 'e2e-vetrina', category: 'nome m',
    forms: [
      { text: 'e2e-forma-uno', language: 'sdc', languageName: 'Sassarese', place: 'Sorso' },
      { text: 'e2e-forma-due', language: 'sro', languageName: 'Campidanese', place: null },
    ],
  },
  latest: [{ italian: 'e2e-ultima', text: 'e2e-forma-ultima', language: 'sdc', languageName: 'Sassarese', place: 'Sassari', approvedAt: '2026-12-07T10:00:00Z' }],
  leaderboard: {
    month: [{ name: 'E2E Primo', approved: 12 }, { name: 'E2E Secondo', approved: 3 }],
    all: [{ name: 'E2E Sempre', approved: 40 }],
  },
  macondo: { language: 'sdc', languageName: 'Sassarese', approved: 128, total: 500 },
};

test('home: si carica dal server, con mappa, ricerca e Partecipa', async ({ page }) => {
  const home = page.waitForResponse((r) => r.url().endsWith('/api/v1/home') && r.ok());
  await page.goto('/');
  await home;
  await expect(page.getByRole('heading', { name: 'Benvenuti su Limbas', level: 1 })).toBeVisible();
  await expect(page.getByRole('img', { name: /Mappa della Sardegna/ })).toBeVisible();
  for (const l of ['Sassarese', 'Algherese', 'Sardo logudorese', 'Tabarchino', 'Gallurese', 'Sardo nuorese', 'Sardo campidanese'])
    await expect(page.locator('.lng b', { hasText: new RegExp(`^${l}$`) })).toBeVisible();
  await expect(page.getByRole('searchbox', { name: 'Cerca una parola in italiano' })).toBeVisible();
  // vetrina o invito: una delle due, mai tutte e due
  await expect(page.locator('#vetrina:visible, #vetrina-vuota:visible')).toHaveCount(1);
  await expect(page.locator('#macondo')).toBeVisible();
  await expect(page.locator('#macondo').getByRole('link', { name: /Traduci una frase/ })).toHaveAttribute('href', '/traduci/');
  const partecipa = page.locator('section', { has: page.getByRole('heading', { name: 'Partecipa' }) });
  for (const href of ['/parole/', '/traduci/', '/entra/']) await expect(partecipa.locator(`a[href="${href}"]`)).toBeVisible();
  // niente fascia «Dimostrazione» sulla home
  await expect(page.getByText(/Dimostrazione \(F0\)/)).toHaveCount(0);
});

test('home vuota: inviti brevi al posto delle sezioni', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: VUOTA }));
  await page.goto('/');
  await expect(page.getByText(/Nessuna parola è ancora tradotta/)).toBeVisible();
  await expect(page.locator('#vetrina-vuota').getByRole('link', { name: /Traduci le parole/ })).toHaveAttribute('href', '/parole/');
  await expect(page.locator('#vetrina')).toBeHidden();
  await expect(page.getByText(/Ancora nessuna frase approvata/)).toBeVisible();
  await expect(page.getByRole('tablist')).toBeHidden();
  await expect(page.getByText('Le voci approvate compariranno qui.')).toBeVisible();
  await expect(page.locator('#mac-pronte')).toHaveText('0 frasi pronte');
  await expect(page.locator('#mac-tot')).toHaveText('su 38');
});

test('home piena: vetrina, classifica a schede e ultime voci dai dati del server', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: PIENA }));
  await page.goto('/');
  await expect(page.locator('#v-lemma')).toHaveText('e2e-vetrina');
  await expect(page.locator('#v-forme tr')).toHaveCount(2);
  await expect(page.locator('#v-forme')).toContainText('Sorso, sassarese');
  await expect(page.getByRole('cell', { name: 'E2E Primo' })).toBeVisible();
  await page.getByRole('tab', { name: 'Sempre' }).click();
  await expect(page.getByRole('cell', { name: 'E2E Sempre' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'E2E Primo' })).toBeHidden();
  await expect(page.locator('#voci li')).toHaveCount(1);
  await expect(page.locator('#voci')).toContainText('e2e-forma-ultima');
  await expect(page.locator('#mac-pronte')).toHaveText('128 frasi pronte');
});

test('ricerca: una parola dell\'archivio non tradotta porta a «Traducila tu»', async ({ page, request }) => {
  const parola = 'aggressione';
  // la parola è nell'archivio e (ancora) senza forme approvate
  const api = await request.get(`/api/v1/search?q=${parola}`);
  expect(api.ok()).toBeTruthy();
  const trovata = ((await api.json()).results as { italian: string; forms: unknown[] }[]).find((r) => r.italian === parola);
  expect(trovata, `«${parola}» deve essere nell'archivio`).toBeTruthy();
  expect(trovata!.forms).toEqual([]);

  await page.goto('/');
  const box = page.getByRole('searchbox', { name: 'Cerca una parola in italiano' });
  await box.fill('a');
  await box.press('Enter');
  await expect(page.locator('#esiti-testa')).toHaveText('Scrivi almeno due lettere.');

  await box.fill(parola);
  await box.press('Enter');
  const riga = page.locator('#trovate > li', { has: page.locator('b', { hasText: new RegExp(`^${parola}$`) }) });
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('Non ancora tradotta.');
  const link = riga.getByRole('link', { name: /Traducila tu/ });
  await expect(link).toHaveAttribute('href', '/parole/');
  await link.click();
  await expect(page).toHaveURL(/\/parole\/$/);
});

test('A–Z: una lettera senza parole tradotte dice cosa fare', async ({ page }) => {
  await page.route('**/api/v1/search?letter=*', (r) => r.fulfill({ json: { results: [], total: 0 } }));
  await page.goto('/');
  await page.getByRole('navigation', { name: 'Sfoglia per lettera' }).getByRole('button', { name: 'Z', exact: true }).click();
  await expect(page.locator('#esiti-testa')).toContainText('Nessuna parola con la Z è ancora tradotta.');
  await expect(page.locator('#esiti-testa').getByRole('link', { name: /Traduci le parole/ })).toHaveAttribute('href', '/parole/');
});
