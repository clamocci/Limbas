// SPDX-License-Identifier: AGPL-3.0-or-later
// Un collegamento che arriva da un dato (fonte di una forma, pagina originale di un testo) non può portare javascript: né data:.
import { expect, test } from '@playwright/test';

const CATTIVI = ['javascript:window.__eseguito=1', 'JaVaScRiPt:window.__eseguito=1', 'data:text/html,<script>window.__eseguito=1</script>', 'vbscript:x'];

test('la fonte di una forma con un indirizzo malevolo non diventa un collegamento', async ({ page }) => {
  const forme = CATTIVI.map((url, i) => ({ text: `[ESEMPIO] forma${i}`, language: 'sdc', languageName: 'Sassarese', place: 'Sassari', id: `m${i}`, voices: [], author: null,
    credit: { license: 'CC BY-SA 4.0', sources: [{ name: `Fonte malevola ${i}`, url }, { name: 'Fonte buona', url: 'https://it.wikipedia.org/wiki/Casa' }], reviewed: false } }));
  await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: { results: [{ unitId: 'u1', italian: 'e2e-malevolo', category: 'nome m', example: null, forms }] } }));
  await page.goto('/parola/?p=e2e-malevolo');
  await expect(page.locator('li.fr')).toHaveCount(CATTIVI.length);
  for (const b of await page.locator('li.fr .fonte-i-b').all()) await b.click();
  const href = await page.locator('a[href]').evaluateAll((v) => v.map((a) => a.getAttribute('href') ?? ''));
  expect(href.filter((h) => /^\s*(javascript|data|vbscript):/i.test(h))).toEqual([]);
  expect(href.some((h) => h.startsWith('https://it.wikipedia.org/wiki/Casa'))).toBe(true);   // il collegamento buono resta
  for (const a of await page.locator('li.fr a', { hasText: /Fonte malevola/ }).all()) await a.click({ trial: true }).catch(() => undefined);
  expect(await page.evaluate(() => (window as any).__eseguito)).toBeUndefined();
});

test('«Vedi la pagina originale» di un testo con indirizzo malevolo non compare', async ({ page }) => {
  await page.route('**/api/v1/culture/e2e-malevola', (r) => r.fulfill({ json: {
    id: 'e2e-malevola', kind: 'poesia', title: '[ESEMPIO] poesia', language: { code: 'nuorese', name: 'Sardo nuorese' }, place: null, when: null, intro: null,
    note: null, topics: [], verses: [], alternative: [], words: [], riddles: [], figures: [],
    source: { author: '[ESEMPIO] Autore', work: '[ESEMPIO] Libro', publisher: null, year: 1854, page: '56', pageImage: 'https://x.invalid/\njavascript:window.__eseguito=1', copy: null, license: 'pubblico dominio' },
  } }));
  await page.goto('/cultura/pezzo/?id=e2e-malevola');
  await expect(page.locator('dd.cita')).toContainText('[ESEMPIO] Autore');
  const href = await page.locator('a[href]').evaluateAll((v) => v.map((a) => a.getAttribute('href') ?? ''));
  expect(href.filter((h) => /(javascript|data|vbscript):/i.test(h))).toEqual([]);
});
