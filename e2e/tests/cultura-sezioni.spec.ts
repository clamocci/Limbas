// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';
import { AUTORI, installaCulturaFinta } from '../helpers/cultura-finto';

// «Cultura», fase S1 (sezioni, poesie, autori, schede delle curiosità). Il server è finto (helpers/cultura-finto.ts, dati [ESEMPIO]):
// le pagine si provano sul contratto, non sui dati veri, e nessuna richiesta arriva al server vero.

test('menu: «Cultura» è un link con la sua tendina (mouse, tastiera, Esc) e sul telefono ha le quattro voci rientrate', async ({ page }, info) => {
  await installaCulturaFinta(page);
  await page.goto('/cultura/');
  const nomi = ['Filastrocche', 'Indovinelli', 'Poesie', 'Curiosità'];
  if (info.project.name === 'telefono') {
    await page.getByRole('button', { name: 'Menu' }).click();
    await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'true');   // sulle pagine di Cultura il gruppo parte aperto
    await expect(page.locator('#pannello-voci a.mp-cu')).toHaveText(nomi);
    await page.locator('#pannello-voci a.mp-cu', { hasText: 'Poesie' }).click();
    await expect(page).toHaveURL(/\/cultura\/poesie\/$/);
    return;
  }
  await expect(page.locator('#cu-box > a')).toHaveAttribute('href', '/cultura/');
  const btn = page.locator('#cu-btn');
  await expect(btn).toHaveAttribute('aria-expanded', 'false');
  await btn.focus();
  await page.keyboard.press('ArrowDown');
  await expect(btn).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#cu-menu [role=menuitem] b')).toHaveText(nomi);
  await expect(page.locator('#cu-menu a.tutti')).toHaveAttribute('href', '/cultura/');
  await expect(page.locator('#cu-menu [role=menuitem]').first()).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('#cu-menu [role=menuitem]').nth(1)).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(page.locator('#cu-menu')).toBeHidden();
  await expect(btn).toHaveAttribute('aria-expanded', 'false');
  await expect(btn).toBeFocused();
  // con il mouse: si apre al passaggio e un voce porta alla sezione
  await page.locator('#cu-box').hover();
  await page.locator('#cu-menu').getByRole('menuitem', { name: /Curiosità/ }).click();
  await expect(page).toHaveURL(/\/cultura\/curiosita\/$/);
});

test('linguette: su ogni pagina di Cultura, con i conteggi, e la sezione aperta è segnata', async ({ page }) => {
  await installaCulturaFinta(page);
  for (const [url, aperta] of [['/cultura/', 'Tutto'], ['/cultura/filastrocche/', 'Filastrocche'], ['/cultura/indovinelli/', 'Indovinelli'], ['/cultura/poesie/', 'Poesie'], ['/cultura/autori/', 'Poesie'], ['/cultura/curiosita/', 'Curiosità']] as const) {
    await page.goto(url);
    const nav = page.getByRole('navigation', { name: 'Sezioni di Cultura' });
    await expect(nav.locator('a')).toHaveText(['Tutto', 'Filastrocche6', 'Indovinelli3', 'Poesie7', 'Curiosità1']);
    await expect(nav.locator('a[aria-current=page]')).toContainText(aperta);
  }
});

test('poesie: ricerca e filtri stanno nell\'indirizzo, i menu vengono dalle faccette e si può togliere tutto', async ({ page }) => {
  const viste = await installaCulturaFinta(page);
  await page.goto('/cultura/poesie/');
  await expect(page.locator('#conta')).toHaveText('7 poesie · le ultime inserite prima');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(7);
  await expect(page.locator('#f-lingua option')).toHaveText(['Tutte', 'Nuorese', 'Campidanese', 'Logudorese', 'Gallurese']);
  // un menu alla volta: l'indirizzo cambia e l'elenco con lui
  await page.locator('#f-lingua').selectOption('sro');
  await expect(page).toHaveURL(/\?lingua=sro$/);
  await expect(page.locator('#conta')).toHaveText('2 poesie · le ultime inserite prima');
  // la faccetta non si svuota da sola: Lingua resta con tutti i suoi valori e Argomento mostra solo ciò che c'è
  await expect(page.locator('#f-lingua option')).toHaveCount(5);
  await page.locator('#f-argomento').selectOption('lavoro-campagna');
  await expect(page).toHaveURL(/\?lingua=sro&argomento=lavoro-campagna$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  await expect(page.locator('#elenco .cu-el b')).toContainText('Su trigu');
  const ultima = viste.filter((r) => r.path === '/items').at(-1)!;
  expect(ultima.query.get('section')).toBe('poesie');
  expect(ultima.query.get('language')).toBe('sro');
  expect(ultima.query.get('topic')).toBe('lavoro-campagna');
  // l'indirizzo si condivide: ricaricando i filtri tornano
  await page.reload();
  await expect(page.locator('#f-lingua')).toHaveValue('sro');
  await expect(page.locator('#f-argomento')).toHaveValue('lavoro-campagna');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  // il testo libero, anche senza accenti, nei versi e nei nomi
  await page.goto('/cultura/poesie/');
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('LUNA');
  await expect(page).toHaveURL(/\?q=LUNA$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  // niente da trovare: una frase e il modo di togliere tutto
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('zzzz');
  await expect(page.locator('#stato')).toHaveText('Niente con queste parole o con questi filtri.');
  await page.getByRole('button', { name: 'Togli ricerca e filtri' }).click();
  await expect(page).toHaveURL(/\/cultura\/poesie\/$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(7);
});

test('poesie: «Mostra altri 20» aggiunge le righe, senza sostituirle', async ({ page }) => {
  await installaCulturaFinta(page);
  const riga = (n: number) => ({ id: `esempio-${n}`, kind: 'poesia', title: `[ESEMPIO] Poesia ${n}`, language: { code: 'nuorese', name: 'Sardo nuorese' }, topics: [], source: { label: 'Quaderno' } });
  await page.route('**/api/v1/culture/items?section=poesie*', (r) => {
    const u = new URL(r.request().url());
    const off = Number(u.searchParams.get('offset') ?? 0);
    const n = Math.min(Number(u.searchParams.get('limit')), 25 - off);
    r.fulfill({ json: { total: 25, items: Array.from({ length: n }, (_, i) => riga(off + i)), facets: {} } });
  });
  await page.goto('/cultura/poesie/');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(20);
  await page.getByRole('button', { name: 'Mostra altri 20' }).click();
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(25);
  await expect(page.getByRole('button', { name: 'Mostra altri 20' })).toBeHidden();
  // un solo valore per menu: niente menu inutili
  await expect(page.locator('#r-lingua')).toBeHidden();
});

test('poesie: il nome dell\'autore è un collegamento vero, e l\'invito porta al modulo vero', async ({ page }) => {
  await installaCulturaFinta(page);
  await page.goto('/cultura/poesie/');
  const prima = page.locator('#elenco .cu-el > li').first();
  const autore = prima.locator('a.chi');
  await expect(autore).toHaveAttribute('href', `/cultura/autore/?id=${AUTORI[0].id}`);
  // mai un collegamento dentro un altro collegamento
  await expect(page.locator('#elenco a a')).toHaveCount(0);
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/poesia/');
  await expect(page.locator('#invito-t')).not.toBeEmpty();
  await expect(page.getByText(/Inserita da/)).toHaveCount(0);
  await prima.locator('a').first().click();
  await expect(page).toHaveURL(/\/cultura\/pezzo\/\?id=esempio-sa-domo$/);
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Sa domo in sa costa');
  await expect(page.locator('#meta .tema')).toHaveText(['Casa e famiglia', 'Nostalgia']);
  await expect(page.locator('#canto p')).toHaveCount(3);
  await expect(page.locator('#autore-nome')).toHaveAttribute('href', `/cultura/autore/?id=${AUTORI[0].id}`);
  await expect(page.getByText('Lo racconta Anna, sua nipote')).toBeVisible();
  await expect(page.getByText(/Inserita da/)).toHaveCount(0);
});

test('autori: l\'elenco, la pagina dell\'autore e «Non è lui?» sull\'omonimo', async ({ page }) => {
  await installaCulturaFinta(page);
  await page.goto('/cultura/autori/');
  await expect(page.locator('#conta')).toHaveText('5 autori · in ordine alfabetico');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(5);
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('giuanne');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(2);
  await expect(page.locator('#r-argomento')).toHaveCount(0);
  await page.locator('#elenco .cu-el > li', { hasText: 'Bitti' }).locator('a').first().click();
  await expect(page).toHaveURL(new RegExp(`/cultura/autore/\\?id=${AUTORI[0].id}$`));
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Giuanne Esempiu');
  await expect(page.locator('#meta')).toContainText('Bitti');
  await expect(page.locator('#meta')).toContainText('1921–1998');
  await expect(page.locator('#bio-t')).toContainText('Faceva il pastore');
  await expect(page.locator('#conta')).toHaveText('3 poesie');
  const omonimo = page.locator('#omonimi a');
  await expect(omonimo).toContainText('Sanluri · 1950–2015');
  await omonimo.click();
  await expect(page).toHaveURL(new RegExp(`id=${AUTORI[1].id}$`));
  await expect(page.locator('#meta')).toContainText('Sanluri');
  await expect(page.locator('#conta')).toHaveText('1 poesia');
  await expect(page.locator('#bio')).toBeHidden();          // niente «Chi era» se la fonte non lo ha
  await expect(page.locator('#omonimi a')).toContainText('Bitti · 1921–1998');
});

test('autore che non c\'è: la stessa frase, qualunque sia il motivo', async ({ page }) => {
  await installaCulturaFinta(page);
  for (const id of ['00000000-0000-4000-8000-000000000999', '../x']) {
    await page.goto(`/cultura/autore/?id=${encodeURIComponent(id)}`);
    await expect(page.locator('#stato')).toHaveText('Questa pagina non c\'è, o non è pubblicata.');
  }
});

test('curiosità: la scheda di una figura si apre da tastiera e dove la fonte tace lo scrive', async ({ page }) => {
  await installaCulturaFinta(page);
  await page.goto('/cultura/curiosita/');
  await page.getByRole('link', { name: /Gli spauracchi/ }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Gli spauracchi dei bambini');
  const schede = page.locator('.cu-figs > li');
  await expect(schede).toHaveCount(3);
  const prima = schede.first().locator('details');
  await expect(prima).not.toHaveAttribute('open', '');
  await expect(schede.first().getByText('Un mostro nero, con una voce terribile.')).toBeHidden();
  await schede.first().locator('summary').focus();
  await page.keyboard.press('Enter');
  await expect(prima).toHaveAttribute('open', '');
  await expect(prima.locator('summary .chiudi-t')).toBeVisible();
  await expect(prima.getByText('Un mostro nero, con una voce terribile.')).toBeVisible();
  await expect(prima.locator('dt', { hasText: 'Quando, dove' }).locator('xpath=following-sibling::dd')).toHaveText('La fonte non lo dice.');
  const passo = prima.locator('blockquote');
  await expect(passo).toContainText('Bobboi');
  const vedi = prima.getByRole('link', { name: /Vedi la pagina/ });
  await expect(vedi).toHaveAttribute('rel', 'noopener');
  await expect(vedi).toHaveAttribute('target', '_blank');
  await expect(prima.locator('dd.parole a').first()).toHaveAttribute('href', /archivio\/\?q=boche&lingua=nuorese/);
  // la parola che manca ha il suo invito, e una figura senza altro dice tutto con la frase fissa
  await schede.nth(1).locator('summary').click();
  await expect(schede.nth(1).locator('dd.parole')).toContainText('Manca ancora «orso» in sardo nuorese');
  await schede.nth(2).locator('summary').click();
  await expect(schede.nth(2).locator('dd.manca')).toHaveText(['La fonte non lo dice.', 'La fonte non lo dice.', 'La fonte non lo dice.']);
  await expect(schede.nth(2).locator('dt', { hasText: 'Nella fonte' })).toHaveCount(0);
  // senza JavaScript la scheda è un <details>: si apre da sola con l'ancora
  await page.goto(page.url() + '#fig-3');
  await page.reload();
  await expect(page.locator('#fig-3 details')).toHaveAttribute('open', '');
  await expect(page.locator('#fig-1 details')).not.toHaveAttribute('open', '');
});

test('filastrocche: il filtro piccolo cambia l\'elenco e l\'indirizzo', async ({ page }) => {
  const viste = await installaCulturaFinta(page);
  await page.goto('/cultura/filastrocche/');
  await expect(page.locator('#conta')).toHaveText('6 pezzi');
  await expect(page.locator('#sit a')).toHaveText(['Tutte', 'Filastrocche', 'Canti', 'Ninne nanne']);
  await page.getByRole('link', { name: 'Canti' }).click();
  await expect(page).toHaveURL(/\?tipo=canto$/);
  await expect(page.locator('#conta')).toHaveText('1 pezzo');
  await expect(page.locator('#sit a[aria-current]')).toHaveText('Canti');
  await expect(page.locator('#sit a[aria-current]')).toBeFocused();
  expect(viste.filter((r) => r.path === '/items').at(-1)!.query.get('kind')).toBe('canto');
  await page.reload();
  await expect(page.locator('#sit a[aria-current]')).toHaveText('Canti');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
});

test('ingresso: in evidenza e un assaggio per sezione, con l\'invito che porta a «Aggiungi»', async ({ page }) => {
  await installaCulturaFinta(page);
  await page.goto('/cultura/');
  await expect(page.locator('a.cu-apre h2')).toHaveText('Su candelarju');
  await expect(page.getByRole('heading', { level: 2 })).toHaveText(['Su candelarju', 'Filastrocche', 'Indovinelli', 'Poesie', 'Curiosità']);
  await expect(page.locator('#fil .cu-el > li')).toHaveCount(2);
  await expect(page.locator('#poe .cu-el > li')).toHaveCount(2);
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/');
  await page.getByRole('link', { name: 'Tutte le poesie →' }).click();
  await expect(page).toHaveURL(/\/cultura\/poesie\/$/);
});

test('pagina vuota: una frase, senza filtri né conteggi né menu', async ({ page }) => {
  await installaCulturaFinta(page, { vuoto: true });
  for (const [url, frase] of [['/cultura/poesie/', 'Qui non ci sono ancora poesie.'], ['/cultura/autori/', 'Qui non ci sono ancora autori.']] as const) {
    await page.goto(url);
    await expect(page.locator('#stato')).toHaveText(frase);
    await expect(page.locator('#cu-corpo')).toBeHidden();
    await expect(page.locator('select:visible')).toHaveCount(0);
    await expect(page.locator('#conta')).toBeHidden();
    await expect(page.locator('#invito-t')).not.toBeEmpty();
    await expect(page.locator('#invito-a')).toHaveAttribute('href', /\/cultura\/aggiungi\//);
  }
  await page.goto('/cultura/filastrocche/');
  await expect(page.locator('#stato')).toHaveText('Qui non c\'è ancora niente.');
  await expect(page.locator('#sit')).toBeHidden();
});

test('se il server non risponde le pagine lo dicono', async ({ page }) => {
  await installaCulturaFinta(page, { errore: true });
  for (const url of ['/cultura/poesie/', '/cultura/autori/', '/cultura/filastrocche/', '/cultura/curiosita/']) {
    await page.goto(url);
    await expect(page.locator('#stato')).toHaveText('Non riesco a caricare la pagina, riprova fra poco.');
  }
});

test('nessun testo dei dati diventa HTML: elenchi, autore, poesia e schede', async ({ page }) => {
  const v = '<img src=x onerror="window.__xss=1"><b>grassetto</b>';
  const lingua = { code: 'nuorese', name: 'Sardo nuorese' };
  const autore = { id: AUTORI[0].id, name: v, place: v, born: 1900, died: 1950 };
  const poesia = { id: 'x', kind: 'poesia', title: v, language: lingua, place: v, topics: [{ key: 'natura', label: v }], firstVerse: { text: v, translation: v }, author: autore, source: { label: v } };
  await installaCulturaFinta(page);
  await page.route('**/api/v1/culture/items?section=poesie*', (r) => r.fulfill({ json: { total: 1, items: [poesia], facets: { languages: [{ code: 'nuorese', name: v, count: 1 }, { code: 'src', name: v, count: 1 }], places: [{ name: v, count: 1 }, { name: 'B', count: 1 }], topics: [] } } }));
  await page.route(`**/api/v1/culture/authors/${AUTORI[0].id}`, (r) => r.fulfill({ json: { ...autore, bio: v, bioBy: v, languages: [lingua], poems: [poesia], homonyms: [{ id: AUTORI[1].id, name: v, place: v, born: 1900 }] } }));
  await page.route('**/api/v1/culture/gli-spauracchi', (r) => r.fulfill({ json: {
    id: 'gli-spauracchi', kind: 'curiosita', title: v, language: lingua, place: v, when: null, intro: v, note: v, topics: [], verses: [], alternative: [], words: [], riddles: [],
    figures: [{ name: v, summary: v, looks: v, threatens: v, whenWhere: v, quote: { text: v, page: v, imageUrl: 'javascript:alert(1)' }, words: [{ word: v, language: 'nuorese' }] }],
    source: { author: v, work: v, publisher: null, year: 1894, page: '1', pageImage: 'https://esempio.invalid/p', copy: null, license: 'pubblico dominio' },
  } }));
  for (const url of ['/cultura/poesie/', `/cultura/autore/?id=${AUTORI[0].id}`, '/cultura/pezzo/?id=gli-spauracchi']) {
    await page.goto(url);
    await page.waitForLoadState('networkidle');
    await expect(page.locator('main img[src="x"], main b:text-is("grassetto")')).toHaveCount(0);
    expect(await page.evaluate(() => (window as any).__xss)).toBeUndefined();
  }
  // un indirizzo che non è http o https non diventa un collegamento
  await expect(page.locator('.cu-figs a[href^="javascript"]')).toHaveCount(0);
});
