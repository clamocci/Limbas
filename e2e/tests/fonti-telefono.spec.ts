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
  expect(m.fs).toBe(11.5);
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

// ---- la regola legale, in ogni pagina -----------------------------------------------------------------------------------------
// Dove compare una forma del volume a licenza riservata la frase del permesso sta almeno una volta nel testo visibile (non nel foglietto «i»
// chiuso): in ogni caso, anche con licenze miste, forme scritte da persone, fonti diverse, elenchi misti.
const CC = { license: 'CC BY-SA 4.0', sources: [{ name: 'Wikizionario italiano, voce «e2e-cc»', url: 'https://it.wiktionary.org/wiki/e2e-cc' }], reviewed: false };
const BELL = FONTE(72);

async function permessoNelTestoVisibile(page: Page) {
  const brevi = await page.locator('.fonte-breve').allInnerTexts();
  expect(brevi.some((t) => t.trim().startsWith('Bellieni')), 'la pagina deve mostrare una forma breve «Bellieni…»').toBe(true);
  const testo = await page.evaluate(() => document.body.innerText);   // il foglietto «i» chiuso è hidden: non conta
  expect(testo).toContain('non CC BY-SA');
}

const forma = (text: string, credit: unknown, extra: object = {}) => ({ text, language: 'sdc', languageName: 'Sassarese', place: null, id: `f-${text}`, voices: [], credit, ...extra });
const detto = (n: number, credit: unknown) => ({ id: `${n}`, unitId: `u${n}`, kind: 'idiom', text: `[ESEMPIO] modo ${n}`, language: 'sdc', languageName: 'Sassarese', meaning: '[ESEMPIO] significato', literal: null, usage: null,
  approvedAt: '2026-01-01T00:00:00Z', forms: [forma(`[ESEMPIO] modo ${n}`, credit)], sources: [] });
const frase = { id: 'fr1', italian: '[ESEMPIO] frase di tutti i giorni', situation: 'Salutare', forms: [forma('[ESEMPIO] frase sassarese', CC)] };
const voce = (forme: unknown[]) => ({ results: [{ unitId: 'u1', italian: 'e2e-generale', category: 'nome m', example: null, forms: forme }] });

const SCENARI: { nome: string; vai: (page: Page) => Promise<void> }[] = [
  { nome: 'elenco Frasi, scheda «Tutti», con frasi di tutti i giorni', vai: async (page) => {
    await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings: [detto(1, BELL), detto(2, BELL)], daily: [frase] } }));
    await page.goto('/frasi/');
    await expect(page.locator('.el .fonte-breve').first()).toBeVisible();
  } },
  { nome: 'elenco Frasi misto (volume, Wikizionario, nessun credito)', vai: async (page) => {
    await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings: [detto(1, BELL), detto(2, CC), detto(3, null)], daily: [] } }));
    await page.goto('/frasi/?tipo=modi');
    await expect(page.locator('.el .fonte-breve').first()).toBeVisible();
  } },
  { nome: 'elenco Frasi filtrato dalla ricerca', vai: async (page) => {
    await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings: [detto(1, BELL), detto(2, CC)], daily: [frase] } }));
    await page.goto('/frasi/?q=modo');
    await expect(page.locator('.el .fonte-breve').first()).toBeVisible();
  } },
  { nome: 'scheda parola con forme del volume e di un\'altra licenza', vai: async (page) => {
    await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: voce([forma('[ESEMPIO] uno', BELL, { place: 'Sassari' }), forma('[ESEMPIO] due', CC, { place: 'Sorso' })]) }));
    await page.goto('/parola/?p=e2e-generale');
    await expect(page.locator('li.fr')).toHaveCount(2);
  } },
  { nome: 'scheda parola con una forma proposta da una persona', vai: async (page) => {
    await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: voce([forma('[ESEMPIO] uno', BELL, { place: 'Sassari' }), forma('[ESEMPIO] due', null, { place: 'Sorso', author: '[ESEMPIO] Maria' })]) }));
    await page.goto('/parola/?p=e2e-generale');
    await expect(page.locator('li.fr')).toHaveCount(2);
  } },
  { nome: 'scheda parola, «Nelle frasi» misto', vai: async (page) => {
    await page.route('**/api/v1/word?**', (r) => r.fulfill({ json: voce([forma('[ESEMPIO] uno', CC, { place: 'Sassari' })]) }));
    await page.route('**/api/v1/search?q=*', (r) => r.fulfill({ json: { results: [], total: 0, sayings: [
      { id: '1', kind: 'idiom', text: '[ESEMPIO] modo 1', meaning: '[ESEMPIO] significato', language: 'sdc', languageName: 'Sassarese', place: null, credit: BELL },
      { id: '2', kind: 'idiom', text: '[ESEMPIO] modo 2', meaning: '[ESEMPIO] significato', language: 'sdc', languageName: 'Sassarese', place: null, credit: CC },
    ] } }));
    await page.goto('/parola/?p=e2e-generale');
    await expect(page.locator('[data-detti-elenco] li')).toHaveCount(2);
  } },
  { nome: 'scheda del modo di dire con «altrove» del volume e principale che non lo è', vai: async (page) => {
    const principale = detto(1, null);
    const altrove = { ...detto(2, BELL), forms: [forma('[ESEMPIO] modo altrove', BELL)] };
    await page.route('**/api/v1/phrases/saying/1', (r) => r.fulfill({ json: { status: 'approved', saying: principale, elsewhere: [altrove] } }));
    await page.goto('/frasi/modo/?id=1');
    await expect(page.locator('#forme .fonte-breve')).toHaveCount(1);
  } },
  { nome: 'home, risultati di ricerca', vai: async (page) => {
    await page.route('**/api/v1/search?*', (r) => r.fulfill({ json: { results: [], total: 0, sayings: [
      { id: '1', kind: 'idiom', text: '[ESEMPIO] modo 1', meaning: '[ESEMPIO] significato', language: 'sdc', languageName: 'Sassarese', place: null, credit: BELL },
    ] } }));
    await page.goto('/');
    await page.getByRole('searchbox', { name: 'Cerca una parola in italiano' }).fill('modo');
    await page.keyboard.press('Enter');
    await expect(page.locator('#detti .fonte-breve').first()).toBeVisible();
  } },
];

for (const { nome, vai } of SCENARI) {
  test(`permesso del volume nel testo visibile: ${nome}`, async ({ page }) => {
    await vai(page);
    await permessoNelTestoVisibile(page);
  });
}
