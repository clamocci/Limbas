// SPDX-License-Identifier: AGPL-3.0-or-later
// Le forme prese da Wikizionario si vedono con la loro fonte: voce originale, licenza, «non ancora rivista».
import { execSync } from 'node:child_process';
import { resolve } from 'node:path';
import { expect, test } from '@playwright/test';

test.beforeAll(() => {
  // Ripetibile: non aggiunge niente se le parole e le forme ci sono già.
  execSync('make -s parole forme-wikimedia AMBIENTE=prove', { cwd: resolve(__dirname, '../..'), stdio: 'pipe' });
});

test('pagina della parola, Archivio, Dati aperti e la risposta di /api/v1/archive portano l\'attribuzione', async ({ page, request }) => {
  await page.goto('/parola/?p=casa');
  const riga = page.locator('#categorie li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
  await expect(page.locator('#categorie .fonte-una')).toContainText('· CC BY-SA 4.0');      // la fonte e la licenza si dicono una volta sotto le forme
  await expect(riga.locator('.fr-fonte')).toHaveCount(0);                         // e non si ripetono sulla riga: c'è la «i»
  await riga.getByRole('button', { name: /^Apri «domu»/ }).click();               // aperta: con i collegamenti
  await expect(riga.locator('.credito')).toContainText('CC BY-SA 4.0 · non ancora rivista');
  await expect(riga.getByRole('link', { name: 'Wikizionario sardo in Incubator' })).toHaveAttribute('href', /incubator\.wikimedia\.org\/w\/index\.php\?title=Wt\/sc\/domo/);
  await expect(riga.getByRole('link', { name: 'CC BY-SA 4.0' })).toHaveAttribute('href', /creativecommons\.org\/licenses\/by-sa\/4\.0/);

  await page.goto('/archivio/');
  await expect(page.locator('#nota-fonti')).toContainText('non sono ancora riviste');
  await page.locator('#nota-fonti').getByRole('link', { name: 'Dati aperti' }).click();
  await expect(page.getByText('i contributori del Wikizionario sardo')).toBeVisible();
  // il piè di pagina è una riga sola: «Fonti e licenze» porta alla sezione delle licenze, dove sta l'attribuzione
  await page.locator('footer').getByRole('link', { name: 'Fonti e licenze' }).click();
  await expect(page).toHaveURL(/\/dati-aperti\/#licenze$/);
  await expect(page.getByRole('heading', { name: 'Licenze' })).toBeInViewport();

  const { words } = await (await request.get('/api/v1/archive')).json();
  const forme = words.flatMap((w: any) => w.forms).filter((f: any) => f.credit?.license === 'CC BY-SA 4.0');
  expect(forme.length).toBeGreaterThanOrEqual(368);
  // Il Wikizionario italiano non si pubblica.
  expect(JSON.stringify(words)).not.toContain('it.wiktionary.org');
  expect(forme.every((f: any) => f.credit.sources.every((s: any) => s.name && s.url.startsWith('https://')))).toBe(true);
});
