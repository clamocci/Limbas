// SPDX-License-Identifier: AGPL-3.0-or-later
// Un collegamento che arriva da un dato (fonte di una forma, pagina originale di un testo) non può portare javascript: né data:.
import { expect, test, type Page } from '@playwright/test';

const CATTIVI = ['javascript:window.__eseguito=1', 'JaVaScRiPt:window.__eseguito=1', ' \tjavascript:window.__eseguito=1', 'data:text/html,<script>window.__eseguito=1</script>', 'vbscript:x'];
const PERICOLOSO = /^[\s\u0000-\u001f]*(javascript|data|vbscript):/i;

const href = (page: Page) => page.locator('a[href]').evaluateAll((v) => v.map((a) => a.getAttribute('href') ?? ''));
/** Clicca davvero ogni collegamento senza destinazione (quelli con destinazione portano fuori pagina): se un indirizzo malevolo fosse passato, `__eseguito` sarebbe impostato. */
const cliccaTutto = (page: Page) => page.locator('a:not([href])').evaluateAll((v) => v.forEach((a) => (a as HTMLAnchorElement).click()));

test('la fonte di una forma con un indirizzo malevolo non diventa un collegamento, nemmeno cliccandolo', async ({ page }) => {
  const forme = CATTIVI.map((url, i) => ({ text: `[ESEMPIO] forma${i}`, language: 'sdc', languageName: 'Sassarese', place: 'Sassari', id: `m${i}`, voices: [], author: null,
    credit: { license: 'CC BY-SA 4.0', sources: [{ name: `Fonte malevola ${i}`, url }, { name: 'Fonte buona', url: 'https://it.wikipedia.org/wiki/Casa' }], reviewed: false } }));
  await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: { results: [{ unitId: 'u1', italian: 'e2e-malevolo', category: 'nome m', example: null, forms: forme }] } }));
  await page.goto('/parola/?p=e2e-malevolo');
  await expect(page.locator('li.fr')).toHaveCount(CATTIVI.length);
  for (const b of await page.getByRole('button', { name: /^Apri «forma/ }).all()) await b.click();
  const tutti = await href(page);
  expect(tutti.filter((h) => PERICOLOSO.test(h))).toEqual([]);
  expect(tutti.some((h) => h.startsWith('https://it.wikipedia.org/wiki/Casa'))).toBe(true);   // il collegamento buono resta
  await page.evaluate(() => { (window as any).__eseguito = undefined; });
  await cliccaTutto(page);
  expect(await page.evaluate(() => (window as any).__eseguito)).toBeUndefined();
});

for (const cattivo of CATTIVI) {
  test(`«Vedi la pagina originale»: pageImage «${cattivo.slice(0, 18).replace(/\s/g, '_')}…» non diventa un collegamento`, async ({ page }) => {
    await page.route('**/api/v1/culture/e2e-malevola', (r) => r.fulfill({ json: {
      id: 'e2e-malevola', kind: 'poesia', title: '[ESEMPIO] poesia', language: { code: 'nuorese', name: 'Sardo nuorese' }, place: null, when: null, intro: null,
      note: null, topics: [], verses: [], alternative: [], words: [], riddles: [], figures: [],
      source: { author: '[ESEMPIO] Autore', work: '[ESEMPIO] Libro', publisher: null, year: 1854, page: '56', pageImage: cattivo, copy: null, license: 'pubblico dominio' },
    } }));
    await page.goto('/cultura/pezzo/?id=e2e-malevola');
    await expect(page.locator('dd.cita')).toContainText('[ESEMPIO] Autore');
    expect((await href(page)).filter((h) => PERICOLOSO.test(h))).toEqual([]);
    await cliccaTutto(page);
    expect(await page.evaluate(() => (window as any).__eseguito)).toBeUndefined();
  });
}

test('un pageImage http valido resta un collegamento', async ({ page }) => {
  await page.route('**/api/v1/culture/e2e-buona', (r) => r.fulfill({ json: {
    id: 'e2e-buona', kind: 'poesia', title: '[ESEMPIO] poesia', language: { code: 'nuorese', name: 'Sardo nuorese' }, place: null, when: null, intro: null,
    note: null, topics: [], verses: [], alternative: [], words: [], riddles: [], figures: [],
    source: { author: '[ESEMPIO] Autore', work: '[ESEMPIO] Libro', publisher: null, year: 1854, page: '56', pageImage: 'https://example.org/pagina', copy: null, license: 'pubblico dominio' },
  } }));
  await page.goto('/cultura/pezzo/?id=e2e-buona');
  await expect(page.getByRole('link', { name: /Vedi la pagina originale/ })).toHaveAttribute('href', 'https://example.org/pagina');
});

// ---- la CSP non ha più bisogno di 'unsafe-inline' per gli script -----------------------------------------------------------------
test('su più pagine nessuno script in linea e nessuna violazione della CSP senza unsafe-inline negli script', async ({ page }) => {
  const CSP = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
  // la CSP si impone dalla prova (il proxy delle prove può non averla): la si mette come intestazione sulle pagine HTML
  await page.route('**/*', async (r) => {
    if (r.request().resourceType() !== 'document') return r.continue();
    const res = await r.fetch();
    await r.fulfill({ response: res, headers: { ...res.headers(), 'content-security-policy': CSP } });
  });
  const violazioni: string[] = [];
  await page.exposeFunction('segnala', (m: string) => violazioni.push(m));
  await page.addInitScript(() => document.addEventListener('securitypolicyviolation', (e) => (window as any).segnala(`${e.violatedDirective} ${e.blockedURI}`)));
  for (const p of ['/', '/chi-siamo/', '/dati-aperti/', '/archivio/', '/frasi/', '/atlante/', '/cultura/', '/entra/', '/contatti/', '/parola/?p=casa']) {
    await page.goto(p);
    await page.waitForLoadState('networkidle');
    expect(await page.locator('script:not([src])').count(), p).toBe(0);
  }
  expect(violazioni).toEqual([]);
});
