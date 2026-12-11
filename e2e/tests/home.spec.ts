// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';

// La home legge /api/v1/home e /api/v1/search nel browser. Gli stati pieno e vuoto si simulano
// con page.route (dati sintetici); la ricerca usa il server vero, su una parola dell'archivio.

const VUOTA = {
  featured: null,
  phrase: null,
  latest: [],
  leaderboard: { month: [], all: [] },
  macondo: { language: 'sdc', languageName: 'Sassarese', approved: 0, total: 38 },
};

const PIENA = {
  featured: {
    italian: 'e2e-vetrina', category: 'nome m',
    forms: [
      { text: 'e2e-forma-uno', language: 'sdc', languageName: 'Sassarese', place: 'Sorso' },
      { text: 'e2e-forma-due', language: 'sro', languageName: 'Campidanese', place: null },
    ],
  },
  phrase: {
    kind: 'idiom', id: 'e2e-detto', text: 'e2e-detto in vetrina, lungo abbastanza da andare a capo più volte senza rompere la pagina', italian: 'e2e-significato',
    language: 'sdc', languageName: 'Sassarese', place: null,
    credit: { license: 'riservata', sources: [{ name: 'standard ortografico del sassarese, pagina 72', url: null }], reviewed: false },
  },
  latest: [{ italian: 'e2e-ultima', text: 'e2e-forma-ultima', language: 'sdc', languageName: 'Sassarese', place: 'Sassari', approvedAt: '2026-12-07T10:00:00Z' }],
  leaderboard: {
    month: [
      { name: 'E2E Primo', approved: 12, language: 'sdc', languageName: 'Sassarese' },
      { name: 'E2E Secondo', approved: 3, language: 'src', languageName: 'Logudorese' },
    ],
    all: [{ name: 'E2E Sempre', approved: 40, language: 'sdc', languageName: 'Sassarese' }],
  },
  macondo: { language: 'sdc', languageName: 'Sassarese', approved: 128, total: 500 },
};

test('home: si carica dal server, con mappa, ricerca e Partecipa', async ({ page }) => {
  const home = page.waitForResponse((r) => r.url().endsWith('/api/v1/home') && r.ok());
  await page.goto('/');
  await home;
  await expect(page.getByRole('heading', { name: 'Benvenuti su Limbas', level: 1 })).toBeVisible();
  await expect(page.getByRole('img', { name: /Mappa della Sardegna/ })).toBeVisible();
  // computer: nome per esteso con i luoghi; telefono: il nome corto accanto al punto
  const nomi = test.info().project.name === 'telefono'
    ? ['Sassarese', 'Algherese', 'Logudorese', 'Tabarchino', 'Gallurese', 'Nuorese', 'Campidanese']
    : ['Sassarese', 'Algherese', 'Sardo logudorese', 'Tabarchino', 'Gallurese', 'Sardo nuorese', 'Sardo campidanese'];
  for (const l of nomi)
    await expect(page.locator(test.info().project.name === 'telefono' ? '.nome-tel' : '.lng b', { hasText: new RegExp(`^${l}$`) })).toBeVisible();
  await expect(page.getByRole('searchbox', { name: 'Cerca una parola in italiano' })).toBeVisible();
  // vetrina o invito: una delle due, mai tutte e due
  await expect(page.locator('#vetrina:visible, #vetrina-vuota:visible')).toHaveCount(1);
  await expect(page.locator('#macondo')).toBeVisible();
  await expect(page.locator('#macondo').getByRole('link', { name: /Traduci una frase/ })).toHaveAttribute('href', '/traduci/');
  const partecipa = page.locator('section', { has: page.getByRole('heading', { name: 'Partecipa' }) });
  for (const href of ['/traduci/', '/entra/']) await expect(partecipa.locator(`a[href="${href}"]`)).toBeVisible();
  // niente fascia «Dimostrazione» sulla home
  await expect(page.getByText(/Dimostrazione \(F0\)/)).toHaveCount(0);
});

test('home: la parola in vetrina e le ultime voci aprono la pagina della parola', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: PIENA }));
  await page.route('**/api/v1/word?*', (r) => {
    const italian = new URL(r.request().url()).searchParams.get('it')!;
    return r.fulfill({ json: { results: [{ italian, category: 'nome m', forms: PIENA.featured.forms }] } });
  });
  await page.goto('/');
  await page.locator('#v-lemma').click();
  await expect(page).toHaveURL(/\/parola\/\?p=e2e-vetrina$/);
  await expect(page.getByRole('heading', { level: 1, name: 'e2e-vetrina' })).toBeVisible();
  await expect(page.locator('#categorie b', { hasText: 'e2e-forma-uno' })).toBeVisible();
  await page.goto('/');
  await page.locator('#voci').getByRole('link', { name: /e2e-ultima/ }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'e2e-ultima' })).toBeVisible();
});

test('home: il titolo segue il tipo, e una frase di tutti i giorni apre la sua pagina', async ({ page }) => {
  for (const [kind, titolo, href] of [['proverb', 'Proverbio', '/frasi/modo/?id=e2e-detto'], ['daily', 'Frase', '/frase/?id=e2e-detto']]) {
    await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...PIENA, phrase: { ...PIENA.phrase, kind, credit: null } } }));
    await page.goto('/');
    await expect(page.getByRole('heading', { name: `${titolo} in vetrina` })).toBeVisible();
    await expect(page.locator('#d-testo')).toHaveAttribute('href', href);
    await expect(page.locator('#d-fonte')).toBeHidden();
  }
});

test('parola che non c\'è: lo dice, e dal server vero', async ({ page }) => {
  await page.goto('/parola/?p=parola-che-non-esiste');
  await expect(page.getByText('Questa parola non è nell\'archivio.')).toBeVisible();
});

test('home vuota: inviti brevi al posto delle sezioni', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: VUOTA }));
  await page.goto('/');
  await expect(page.getByText(/Nessuna parola è ancora tradotta/)).toBeVisible();
  await expect(page.locator('#vetrina-vuota').getByRole('link', { name: /Traduci le parole/ })).toHaveAttribute('href', '/parole/');
  await expect(page.locator('#vetrina')).toBeHidden();
  // senza voci di «Frasi e proverbi» il riquadro non c'è e la parola prende tutta la riga
  await expect(page.locator('#detto-sez')).toBeHidden();
  const [riga, parola] = await Promise.all(['.vetrine', '#vetrina-sez'].map(async (s) => (await page.locator(s).boundingBox())!.width));
  expect(parola).toBeCloseTo(riga, 0);
  // senza nessuno la classifica non c'è, e «Ultime parole» prende la riga intera
  await expect(page.locator('#classifica-sez')).toBeHidden();
  await expect(page.locator('#clt')).toBeHidden();
  await expect(page.getByRole('tablist')).toBeHidden();
  await expect(page.getByText('Le parole approvate compariranno qui.')).toBeVisible();
  await expect(page.locator('#mac-pronte')).toHaveText('0 frasi pronte');
  await expect(page.locator('#mac-tot')).toHaveText('su 38');
});

test('home piena: vetrina, classifica a schede e ultime voci dai dati del server', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: PIENA }));
  await page.goto('/');
  await expect(page.locator('#v-lemma')).toHaveText('e2e-vetrina');
  await expect(page.locator('#v-forme tr')).toHaveCount(2);
  await expect(page.locator('#v-forme')).toContainText('Sorso, sassarese');
  await expect(page.getByRole('heading', { name: 'Modo di dire in vetrina' })).toBeVisible();
  await expect(page.locator('#d-testo')).toHaveAttribute('href', '/frasi/modo/?id=e2e-detto');
  await expect(page.locator('#d-italiano')).toHaveText('e2e-significato');
  await expect(page.locator('#d-forme')).toContainText('Sassarese');
  await expect(page.locator('#d-fonte')).toHaveText('Fonte: standard ortografico del sassarese, pagina 72 · con il permesso dell’Istituto Bellieni, non CC BY-SA');
  await expect(page.getByText('Lo sapevi che')).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
  await expect(page.getByRole('cell', { name: 'E2E Primo' })).toBeVisible();
  // la lingua: in colonna sul computer, sotto il soprannome sul telefono (una sola delle due si vede)
  const seconda = page.locator('#p-mese tbody tr').nth(1);
  await expect(seconda.locator('td.l:visible, td.s small:visible')).toHaveText('Logudorese');
  if (test.info().project.name === 'computer') await expect(page.getByRole('columnheader', { name: 'Lingua' }).first()).toBeVisible();
  await page.getByRole('tab', { name: 'Sempre' }).click();
  await expect(page.getByRole('cell', { name: 'E2E Sempre' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'E2E Primo' })).toBeHidden();
  await expect(page.locator('#voci li')).toHaveCount(1);
  await expect(page.locator('#voci')).toContainText('e2e-forma-ultima');
  await expect(page.locator('#mac-pronte')).toHaveText('128 frasi pronte');
  // l'anteprima del foglio è aria-hidden: l'avanzamento si legge da un testo fuori
  await expect(page.locator('#mac-stato')).toHaveText('Avanzamento in sassarese: 128 frasi pronte su 500.');
  await expect(page.locator('#home-errore')).toBeHidden();
});

test('home senza server: una riga sola, nessuno stato vuoto', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ status: 500, json: { error: 'e2e' } }));
  await page.route('**/api/v1/search?*', (r) => r.fulfill({ status: 500, json: { error: 'e2e' } }));
  await page.goto('/');
  await expect(page.getByText("Non riesco a caricare l'archivio, riprova fra poco.")).toBeVisible();
  for (const id of ['#vetrina', '#vetrina-vuota', '#macondo', '#classifica-sez', '#voci-vuote', '#clas'])
    await expect(page.locator(id)).toBeHidden();
  await expect(page.getByText(/Nessuna parola è ancora tradotta/)).toBeHidden();

  const box = page.getByRole('searchbox', { name: 'Cerca una parola in italiano' });
  await box.fill('casa');
  await box.press('Enter');
  await expect(page.locator('#esiti-testa')).toHaveText("Non riesco a caricare l'archivio, riprova fra poco.");
  await page.getByRole('navigation', { name: 'Sfoglia per lettera' }).getByRole('button', { name: 'K', exact: true }).click();
  await expect(page.locator('#esiti-testa')).toHaveText("Non riesco a caricare l'archivio, riprova fra poco.");
});

test('ricerca: una parola dell\'archivio non tradotta porta a «Traducila tu»', async ({ page, request }) => {
  // la parola si prende dal server: la prima ancora senza forme approvate fra quelle che finiscono come i verbi o i nomi comuni
  let parola: string | undefined;
  for (const q of ['are', 'ere', 'ire', 'one', 'ta']) {
    const api = await request.get(`/api/v1/search?q=${q}`);
    expect(api.ok()).toBeTruthy();
    parola = ((await api.json()).results as { italian: string; forms: unknown[] }[]).find((r) => r.forms.length === 0)?.italian;
    if (parola) break;
  }
  expect(parola, 'nell\'archivio deve esserci almeno una parola non tradotta').toBeTruthy();

  await page.goto('/');
  const box = page.getByRole('searchbox', { name: 'Cerca una parola in italiano' });
  await box.fill('a');
  await box.press('Enter');
  await expect(page.locator('#esiti-testa')).toHaveText('Scrivi almeno due lettere.');

  await box.fill(parola!);
  await box.press('Enter');
  const esatta = new RegExp('^' + parola!.replace(/[.*+?^$()|[\]\\{}]/g, '\\$&') + '$');
  const riga = page.locator('#trovate > li', { has: page.locator('b', { hasText: esatta }) }).first();
  await expect(riga).toBeVisible();
  await expect(riga).toContainText('Non ancora tradotta.');
  const link = riga.getByRole('link', { name: /Traducila tu/ });
  await expect(link).toHaveAttribute('href', '/parole/');
  await link.click();
  await expect(page).toHaveURL(/\/parole\/$/);
});

test('A–Z: tutte le lettere, e una senza parole tradotte dice cosa fare', async ({ page }) => {
  await page.route('**/api/v1/search?letter=*', (r) => r.fulfill({ json: { results: [], total: 0 } }));
  await page.goto('/');
  await expect(page.getByRole('navigation', { name: 'Sfoglia per lettera' }).getByRole('button'))
    .toHaveText('ABCDEFGHIJKLMNOPQRSTUVWXYZ'.split(''));
  await page.getByRole('navigation', { name: 'Sfoglia per lettera' }).getByRole('button', { name: 'Z', exact: true }).click();
  await expect(page.locator('#esiti-testa')).toContainText('Nessuna parola con la Z è ancora tradotta.');
  await expect(page.locator('#esiti-testa').getByRole('link', { name: /Traduci le parole/ })).toHaveAttribute('href', '/parole/');
});

test('home da telefono: nomi sulla mappa, alfabeto su una riga, cinque ultime parole', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'solo telefono');
  const latest = Array.from({ length: 8 }, (_, i) => ({ italian: `e2e-ultima${i}`, text: `e2e-forma${i}`, language: i % 2 ? 'src' : 'sro', languageName: i % 2 ? 'Sardo logudorese' : 'Sardo campidanese', place: null, approvedAt: '2026-12-01T10:00:00Z' }));
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...VUOTA, latest } }));
  await page.goto('/');
  await expect(page.locator('#voci')).toBeVisible();
  await expect(page.locator('.nome-tel:visible')).toHaveText(['Sassarese', 'Algherese', 'Logudorese', 'Tabarchino', 'Gallurese', 'Nuorese', 'Campidanese']);
  await expect(page.locator('.scena > .lng:visible')).toHaveCount(0);       // niente griglia sotto la mappa
  expect(await page.locator('.lettere').evaluate((e) => getComputedStyle(e).flexWrap)).toBe('nowrap');
  await expect(page.locator('#voci li:visible')).toHaveCount(5);
  await expect(page.locator('#voci li .sg').first()).toBeVisible();
  await expect(page.locator('.fai span:visible')).toHaveCount(0);           // «Partecipa» senza descrizioni
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0);
});

test('home da computer con ultime parole e senza classifica: due colonne sulla riga intera', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'solo computer');
  const latest = Array.from({ length: 4 }, (_, i) => ({ italian: `e2e-ultima${i}`, text: `e2e-forma${i}`, language: 'sro', languageName: 'Sardo campidanese', place: null, approvedAt: '2026-12-01T10:00:00Z' }));
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...VUOTA, latest } }));
  await page.goto('/');
  await expect(page.locator('#voci li')).toHaveCount(4);
  await expect(page.locator('#classifica-sez')).toBeHidden();
  const [riga, elenco] = await Promise.all(['#clas', '#voci-sez'].map(async (s) => (await page.locator(s).boundingBox())!.width));
  expect(elenco).toBeCloseTo(riga, 0);
  const x = await page.locator('#voci li').evaluateAll((l) => l.map((e) => Math.round(e.getBoundingClientRect().x)));
  expect(new Set(x).size).toBe(2);                                           // due colonne
  await expect(page.getByRole('link', { name: 'Tutte le parole →' })).toHaveAttribute('href', '/archivio/');
});
