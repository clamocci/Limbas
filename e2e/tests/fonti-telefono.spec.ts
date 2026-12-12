// SPDX-License-Identifier: AGPL-3.0-or-later
// Le fonti su telefono: sulla riga la forma breve («Bellieni, p. 72») in una riga sola, il permesso intero una volta per pagina e nella «i»,
// le note sul testo di Cultura in un «Note sul testo» chiuso. Risposte del server finte, testi inventati.
import { expect, test, type Page } from '@playwright/test';

const FONTE = (pagina: number) => ({ license: 'riservata', sources: [{ name: `standard ortografico del sassarese, pagina ${pagina}`, url: null }], reviewed: false });
const PERMESSO = 'con il permesso dell’Istituto Bellieni, non CC BY-SA';

test.beforeEach(async ({ page }) => { await page.setViewportSize({ width: 390, height: 844 }); });

const quanteVolte = (page: Page, frase: string) => page.evaluate((f) => (document.body.innerText.toLowerCase().split(f.toLowerCase()).length - 1), frase);

test('elenco Frasi: la fonte di ogni riga sta su una riga sola, nel grigio leggibile, e il permesso è detto una volta', async ({ page }) => {
  const detto = (n: number) => {
    const forma = { text: `[ESEMPIO] modo ${n}`, language: 'sdc', languageName: 'Sassarese', place: null, id: `f${n}`, voices: [], credit: FONTE(72) };
    return { id: `${n}`, unitId: `u${n}`, kind: 'idiom', text: forma.text, language: 'sdc', languageName: 'Sassarese', meaning: '[ESEMPIO] significato', literal: null, usage: null,
      approvedAt: '2026-01-01T00:00:00Z', forms: [forma], sources: [{ kind: 'book', place: null, bookTitle: '[ESEMPIO] libro', bookAuthor: null, bookPage: '72' }] };
  };
  await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings: [detto(1), detto(2), detto(3)], daily: [] } }));
  await page.goto('/frasi/');
  const brevi = page.locator('.el .fonte-breve');
  await expect(brevi).toHaveCount(3);
  await expect(brevi.first()).toHaveText('Bellieni, p. 72');
  const m = await brevi.first().evaluate((e) => {
    const s = getComputedStyle(e);
    return { fs: parseFloat(s.fontSize), h: e.getBoundingClientRect().height, colore: s.color };
  });
  expect(m.fs).toBe(12);
  expect(m.h).toBeLessThanOrEqual(m.fs * 1.5);
  expect(m.colore).toBe('rgb(107, 101, 92)');
  expect(await quanteVolte(page, PERMESSO)).toBe(1);

  // la «i» dice titolo, pagina e permesso
  await page.locator('.el > li').first().locator('.fonte-i-b').click();
  const foglietto = page.locator('.el > li').first().getByRole('group', { name: 'Fonte' });
  await expect(foglietto).toContainText('standard ortografico del sassarese, pagina 72');
  await expect(foglietto).toContainText('permesso dell’Istituto Bellieni, non CC BY-SA');
});

test('parola con più forme del volume: il permesso compare una sola volta nella pagina', async ({ page }) => {
  const forma = (place: string, pagina: number) => ({ text: `[ESEMPIO] ${place}`, language: 'sdc', languageName: 'Sassarese', place, id: `f${pagina}`, voices: [], credit: FONTE(pagina), author: null });
  await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: { results: [{ unitId: 'u1', italian: 'e2e-bellieni', category: 'nome m', example: null,
    forms: [forma('Sassari', 11), forma('Porto Torres', 12), forma('Sorso', 13)] }] } }));
  await page.goto('/parola/?p=e2e-bellieni');
  await expect(page.locator('li.fr')).toHaveCount(3);
  await expect(page.locator('.fr-fonte.fonte-breve')).toHaveText(['Bellieni, p. 11 · non rivista', 'Bellieni, p. 12 · non rivista', 'Bellieni, p. 13 · non rivista']);
  await expect(page.locator('.fonte-una')).toContainText(PERMESSO);
  expect(await quanteVolte(page, PERMESSO)).toBe(1);
  const colore = await page.locator('.fr-fonte').first().evaluate((e) => getComputedStyle(e).color);
  expect(colore).toBe('rgb(107, 101, 92)');
});

test('Cultura: le note sul testo stanno in un «Note sul testo» chiuso, la citazione intera una volta', async ({ page }) => {
  await page.route('**/api/v1/culture/e2e-poesia', (r) => r.fulfill({ json: {
    id: 'e2e-poesia', kind: 'poesia', title: '[ESEMPIO] poesia', language: { code: 'nuorese', name: 'Sardo nuorese' }, place: null, when: null, intro: null,
    note: '[ESEMPIO] Prime sei strofe delle diciannove. La traduzione è in versi e non letterale.', topics: [], verses: [], alternative: [], words: [], riddles: [], figures: [],
    source: { author: '[ESEMPIO] Autore', work: '[ESEMPIO] Libro', publisher: null, year: 1854, page: '56', pageImage: null, copy: null, license: 'pubblico dominio' },
  } }));
  await page.goto('/cultura/pezzo/?id=e2e-poesia');
  const note = page.locator('details.note');
  await expect(note).toHaveCount(1);
  expect(await note.evaluate((d: HTMLDetailsElement) => d.open)).toBe(false);
  await expect(page.locator('dd.cita')).toContainText('[ESEMPIO] Autore');
  await expect(page.getByText('Prime sei strofe delle diciannove')).toBeHidden();
  await note.locator('summary').click();
  await expect(page.getByText('Prime sei strofe delle diciannove')).toBeVisible();
  const colore = await page.locator('dd.cita').evaluate((e) => getComputedStyle(e).color);
  expect(colore).toBe('rgb(107, 101, 92)');
});
