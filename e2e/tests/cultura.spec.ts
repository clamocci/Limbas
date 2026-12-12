// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';

// «Cultura» (C1): pagine di sola lettura. I contenuti sono quelli veri di data/cultura (Deledda, 1894, verificati sulla pagina originale),
// caricati dal global-setup con `make cultura`: il giorno in evidenza lo decide il server, quindi i test lo leggono da lì invece di indovinarlo.
// Gli stati vuoti e l'errore si simulano con page.route (dati sintetici, segnati [ESEMPIO]).

const FONTE = 'https://digitale-sammlungen.ulb.uni-bonn.de/ulbbndfg/content/pageview/1077583';

type Evidenza = { id: string; title: string; inPeriod: boolean; verses: string[] };
const panoramica = async (page: import('@playwright/test').Page) => {
  const r = await page.request.get('/api/v1/culture');
  expect(r.ok()).toBeTruthy();
  return (await r.json()) as { featured: Evidenza | null; riddles: { riddles: unknown[] }[]; curiosities: { id: string }[] };
};

test('cultura: dall\'elenco alla filastrocca, riga per riga, con la fonte', async ({ page }) => {
  const dati = await panoramica(page);
  expect(dati.featured, 'il file di data/cultura ha una filastrocca').not.toBeNull();
  await page.goto('/cultura/');
  await expect(page.getByRole('heading', { name: 'Cultura', level: 1 })).toBeVisible();
  // in evidenza, come dice il server
  const apre = page.locator('a.cu-apre');
  await expect(apre.getByRole('heading', { level: 2 })).toHaveText(dati.featured!.title);
  await expect(apre).toHaveAttribute('href', `/cultura/pezzo/?id=${dati.featured!.id}`);
  await expect(apre.locator('.sg')).toHaveText('NUO');
  await expect(apre.locator('.cu-versi')).toContainText(dati.featured!.verses[0]);
  // «Registrala tu» e «Aggiungi come si cantava da te» non ci sono (sono di un'altra fase); l'invito sì, e porta al modulo
  await expect(page.getByText(/Aggiungi come si cantava|Registrala tu/)).toHaveCount(0);
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/');

  await apre.click();
  await expect(page).toHaveURL(/\/cultura\/pezzo\/\?id=su-candelarju$/);
  await expect(page.getByRole('heading', { name: 'Su candelarju', level: 1 })).toBeVisible();
  await expect(page.locator('#tipo')).toHaveText('Filastrocca · 31 dicembre');
  await expect(page.locator('#meta')).toContainText('Sardo nuorese');
  await expect(page.locator('#meta')).toContainText('Nuoro');
  // testo e traduzione, riga per riga: dodici coppie
  await expect(page.locator('#canto p')).toHaveCount(12);
  await expect(page.locator('#canto p').nth(2).locator('i')).toHaveText('chi nor duret un annu,');
  await expect(page.locator('#canto p').nth(2).locator('span')).toHaveText('che ci duri un anno,');
  await expect(page.locator('#dati dt')).toHaveText(['Se non aprivano', 'Parole', 'Da dove viene']);
  const daDove = page.locator('#dati dd').last();
  await expect(daDove).toContainText('Grazia Deledda, «Tradizioni popolari di Nuoro in Sardegna», 1894, pagina 90.');
  await expect(daDove).toContainText('Pubblico dominio');
  const originale = daDove.getByRole('link', { name: /Vedi la pagina originale/ });
  await expect(originale).toHaveAttribute('href', FONTE);
  await expect(originale).toHaveAttribute('target', '_blank');
  await expect(originale).toHaveAttribute('rel', 'noopener');
  await expect(page.getByText(/Aggiungi come si cantava|Registrala tu/)).toHaveCount(0);
  // torna all'elenco
  await page.getByRole('link', { name: '← Cultura' }).click();
  await expect(page).toHaveURL(/\/cultura\/$/);
});

test('cultura: la curiosità si apre dall\'elenco, con le figure e la fonte', async ({ page }) => {
  await page.goto('/cultura/');
  const voce = page.locator('.cu-cur a', { hasText: 'Gli spauracchi dei bambini' });
  await expect(voce).toBeVisible();
  await voce.click();
  await expect(page.getByRole('heading', { name: 'Gli spauracchi dei bambini', level: 1 })).toBeVisible();
  await expect(page.locator('#tipo')).toHaveText('Curiosità');
  // ogni figura è una scheda che si apre sul posto (S1: schede al posto delle coppie)
  await expect(page.locator('.cu-figs > li')).toHaveCount(10);
  await expect(page.locator('.cu-figs > li').first().locator('summary b')).toHaveText('Bobboi');
  await expect(page.locator('#canto')).toBeHidden();
  await expect(page.locator('#dati dd').last()).toContainText('pagine 89 e 90');
});

test('indovinelli: la risposta si scopre con un bottone vero, anche da tastiera', async ({ page }) => {
  await page.goto('/cultura/indovinelli/');
  await expect(page.getByRole('heading', { name: 'Cultura', level: 1 })).toBeVisible();
  await expect(page.getByRole('navigation', { name: 'Sezioni di Cultura' }).locator('a[aria-current=page]')).toContainText('Indovinelli');
  const bottoni = page.getByRole('button', { name: 'Scopri la risposta' });
  await expect(bottoni).toHaveCount(3);
  const primo = bottoni.first();
  await expect(primo).toHaveAttribute('aria-expanded', 'false');
  const risposta = page.locator('#' + (await primo.getAttribute('aria-controls')));
  await expect(risposta).toBeHidden();
  await primo.focus();
  await page.keyboard.press('Enter');
  await expect(risposta).toBeVisible();
  await expect(risposta.locator('b')).toHaveText('Su puale');
  await expect(risposta.locator('span')).toHaveText('La secchia');
  const aperto = page.getByRole('button', { name: 'Nascondi la risposta' });
  await expect(aperto).toHaveAttribute('aria-expanded', 'true');
  // la barra spaziatrice la richiude
  await aperto.focus();
  await page.keyboard.press('Space');
  await expect(risposta).toBeHidden();
  await expect(page.getByRole('button', { name: 'Scopri la risposta' })).toHaveCount(3);
  // la seconda con il mouse; le altre restano chiuse
  await bottoni.nth(1).click();
  await expect(page.locator('.cu-risp:visible')).toHaveCount(1);
  await expect(page.locator('.cu-risp:visible b')).toHaveText('Sa sindria');
  // la fonte, con il collegamento che esce in un'altra scheda
  const fonte = page.locator('.fonte-una');
  await expect(fonte).toContainText('Grazia Deledda');
  await expect(fonte).toContainText('pagina 64');
  await expect(fonte.getByRole('link', { name: /Vedi la pagina originale/ })).toHaveAttribute('rel', 'noopener');
  await expect(fonte.getByRole('link', { name: /Vedi la pagina originale/ })).toHaveAttribute('target', '_blank');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/indovinello/');
});

test('cultura: due indovinelli nell\'elenco, con il rimando a tutti', async ({ page }) => {
  await page.goto('/cultura/');
  await expect(page.getByRole('heading', { name: 'Indovinelli', level: 2 })).toBeVisible();
  await expect(page.locator('#ind .cu-scopri')).toHaveCount(2);
  await page.getByRole('link', { name: /Tutti gli indovinelli/ }).click();
  await expect(page).toHaveURL(/\/cultura\/indovinelli\/$/);
});

test('home: la fascia «Cultura» c\'è, porta al contenuto del momento e sta fra le vetrine e il resto', async ({ page }) => {
  const dati = await panoramica(page);
  await page.goto('/');
  const fascia = page.locator('#cultura-sez');
  await expect(fascia.getByRole('heading', { name: 'Cultura', level: 2 })).toBeVisible();
  await expect(fascia.getByRole('heading', { level: 3 })).toHaveText(dati.featured!.title);
  await expect(fascia.locator('.cu-versi')).toContainText(dati.featured!.verses[0]);
  const vai = fascia.getByRole('link', { name: /Leggi la filastrocca/ });
  await expect(vai).toHaveAttribute('href', `/cultura/pezzo/?id=${dati.featured!.id}`);
  const [vetrine, cultura, resto] = await Promise.all(['.vetrine', '#cultura-sez', '#clas'].map(async (s) => (await page.locator(s).boundingBox())!.y));
  expect(vetrine).toBeLessThan(cultura);
  expect(cultura).toBeLessThan(resto);
  await vai.click();
  await expect(page).toHaveURL(/\/cultura\/pezzo\/\?id=su-candelarju$/);
});

test('home: senza nessun elemento la fascia non c\'è, e se il server non risponde la home resta com\'è', async ({ page }) => {
  await page.route('**/api/v1/culture', (r) => r.fulfill({ json: { featured: null, riddles: [], curiosities: [] } }));
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Benvenuti su Limbas', level: 1 })).toBeVisible();
  await expect(page.locator('#cultura-sez')).toBeHidden();
  await page.unroute('**/api/v1/culture');
  await page.route('**/api/v1/culture', (r) => r.fulfill({ status: 503, json: { error: 'x' } }));
  await page.goto('/');
  await expect(page.getByRole('searchbox', { name: 'Cerca una parola in italiano' })).toBeVisible();
  await expect(page.locator('#cultura-sez')).toBeHidden();
});

test('cultura: pagina vuota, errore e pezzo che non c\'è dicono la verità', async ({ page }) => {
  await page.route('**/api/v1/culture', (r) => r.fulfill({ json: { featured: null, riddles: [], curiosities: [] } }));
  await page.goto('/cultura/');
  await expect(page.locator('#stato')).toHaveText('Ancora niente da leggere.');
  await page.unroute('**/api/v1/culture');
  await page.route('**/api/v1/culture', (r) => r.fulfill({ status: 503, json: { error: 'x' } }));
  await page.goto('/cultura/');
  await expect(page.locator('#stato')).toContainText('Non riesco a caricare la pagina');
  await page.unroute('**/api/v1/culture');
  await page.goto('/cultura/pezzo/?id=non-esiste');
  await expect(page.locator('#stato')).toContainText('non c\'è');
  await page.goto('/cultura/pezzo/?id=%3Cscript%3E');
  await expect(page.locator('#stato')).toContainText('non c\'è');
  await page.goto('/cultura/pezzo/');
  await expect(page.locator('#stato')).toContainText('non c\'è');
});

test('cultura: nessun testo dei dati diventa HTML', async ({ page }) => {
  const velenoso = '<img src=x onerror="window.__xss=1"><b>grassetto</b>';
  const lingua = { code: 'nuorese', name: 'Sardo nuorese' };
  const fonte = { author: velenoso, work: velenoso, publisher: null, year: 1894, page: '1', pageImage: 'https://esempio.invalid/p', copy: null, license: 'pubblico dominio' };
  await page.route('**/api/v1/culture', (r) => r.fulfill({ json: {
    featured: { id: 'x', kind: 'filastrocca', title: velenoso, language: lingua, place: null, when: velenoso, preview: velenoso, verses: [velenoso], moreVerses: false, inPeriod: false },
    riddles: [{ id: 'y', title: 't', language: lingua, place: velenoso, riddles: [{ question: velenoso, italian: velenoso, answer: velenoso, answerItalian: velenoso }], source: fonte }],
    curiosities: [{ id: 'z', title: velenoso, preview: velenoso, language: lingua, place: null }],
  } }));
  for (const url of ['/cultura/', '/cultura/indovinelli/', '/']) {
    await page.goto(url);
    await page.waitForLoadState('networkidle');
    await expect(page.locator('main img[src="x"], main b:text-is("grassetto")')).toHaveCount(0);
    expect(await page.evaluate(() => (window as any).__xss)).toBeUndefined();
  }
  await expect(page.getByText(velenoso).first()).toBeVisible();
});

test('menu: la voce «Cultura» c\'è nella barra e nel telefono, e «Contribuisci» resta com\'è', async ({ page }, info) => {
  await page.goto('/cultura/');
  await expect(page.locator('#cu-box > a[style*="color:#1C1A17"]')).toHaveText('Cultura');
  const nomi = await page.locator('#contrib-menu [role=menuitem] b, #contrib-menu a.tutti').allTextContents();
  expect(nomi.map((v) => v.trim())).toEqual(['Traduci le parole', 'Aggiungi una parola', 'Aggiungi un proverbio', 'Aggiungi una poesia', 'Aggiungi una filastrocca o un canto', 'Aggiungi un indovinello', 'Traduci Macondo', 'Diventa curatore', 'Tutti i modi di contribuire']);
  if (info.project.name !== 'telefono') {
    await page.locator('#cu-box').getByRole('link', { name: 'Cultura' }).click();
    await expect(page).toHaveURL(/\/cultura\/$/);
    return;
  }
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'true');
  await page.locator('#pannello-voci').getByRole('link', { name: 'Tutta la Cultura' }).click();
  await expect(page).toHaveURL(/\/cultura\/$/);
});
