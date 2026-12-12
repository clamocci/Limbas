// SPDX-License-Identifier: AGPL-3.0-or-later
// Revisione della UI, pacchetto 2: indirizzi /parola/ e /frase/, «Registrala tu», «Ascolta» in home, fonte detta una volta e «i» di ogni riga,
// modulo spento per chi non è entrato, «Dove si dice», «non ancora rivista», immagine da condividere (1080 × 1350, disegnata nel browser).
import { execSync } from 'node:child_process';
import { resolve } from 'node:path';
import { expect, test } from '@playwright/test';

test.beforeAll(() => {
  // Ripetibile: non aggiunge niente se le parole e le forme ci sono già.
  execSync('make -s parole forme-wikimedia AMBIENTE=prove', { cwd: resolve(__dirname, '../..'), stdio: 'pipe' });
});

const HOME = {
  featured: { italian: 'e2e-vetrina', category: 'nome m', forms: [
    { text: 'e2e-forma-uno', language: 'sdc', languageName: 'Sassarese', place: 'Sorso', id: 'f1', voices: [],
      credit: { license: 'CC BY-SA 4.0', sources: [{ name: 'Wikizionario italiano, voce «x»', url: 'https://it.wiktionary.org/wiki/x' }], reviewed: false } },
    { text: 'e2e-forma-due', language: 'sro', languageName: 'Sardo campidanese', place: null, id: 'f2', voices: [] },
  ] },
  phrase: null, latest: [], leaderboard: { month: [], all: [] }, macondo: null, heard: [],
};

test('/parola/: «Registrala tu» su ogni forma senza voce, «Non ancora rivista» sulle importate, nessun «senza voce»', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  const righe = page.locator('#categorie li.fr');
  await expect(righe).toHaveCount(3);
  for (let i = 0; i < 3; i++) {
    await expect(righe.nth(i).getByRole('button', { name: /^Registrala tu/ })).toBeVisible();
    await expect(righe.nth(i)).toContainText('Non ancora rivista');
    await expect(righe.nth(i)).not.toContainText('Paese non indicato');
  }
  await expect(page.locator('#categorie')).not.toContainText('senza voce');
  // la sigla della lingua accanto al nome
  await expect(page.locator('li.fr-gruppo[data-lingua=src] .sg')).toHaveText('LOG');
});

test('/parola/: la fonte si dice una volta sotto le forme, con licenza e «il paese non è indicato»; la «i» apre il foglietto', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  const una = page.locator('#categorie .fonte-una');
  await expect(una).toHaveCount(1);
  await expect(una).toContainText('Fonte delle tre forme: Wikizionario sardo in Incubator');
  await expect(una).toContainText('CC BY-SA 4.0');
  await expect(una).toContainText('il paese non è indicato');
  const riga = page.locator('#categorie li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
  await expect(riga.locator('.fr-fonte')).toHaveCount(0);                          // la CC BY-SA non si ripete sulla riga
  const i = riga.getByRole('button', { name: /Da dove viene «domu»/ });
  await expect(i).toHaveAttribute('aria-expanded', 'false');
  await i.click();
  await expect(i).toHaveAttribute('aria-expanded', 'true');
  const foglietto = riga.getByRole('group', { name: 'Fonte' });
  await expect(foglietto).toContainText('campo CAMPIDANESU');
  await expect(foglietto.getByRole('link', { name: /Apri la pagina originale/ })).toHaveAttribute('href', /incubator\.wikimedia\.org/);
  await page.keyboard.press('Escape');                                              // Esc chiude e rimette il fuoco sul tasto
  await expect(foglietto).toBeHidden();
  await expect(i).toBeFocused();
  await i.click();
  await page.locator('h1').click();                                                 // un clic fuori chiude
  await expect(foglietto).toBeHidden();
});

test('/parola/: «Registrala tu» da non entrato mostra il modulo spento con «Entra per mandarlo» e torna lì', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  const riga = page.locator('#categorie li.fr', { has: page.locator('b', { hasText: /^domo$/ }) }).first();
  await riga.getByRole('button', { name: /^Registrala tu/ }).click();
  const modulo = page.locator('#modulo');
  await expect(modulo).toBeVisible();
  await expect(modulo.locator('#entra-modulo')).toContainText('Per mandarla entra con il tuo account');
  await expect(modulo.locator('#rec-prepara')).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Aggiungi la traduzione' })).toBeHidden();
  const entra = modulo.getByRole('link', { name: 'Entra per mandarlo →' });
  const next = decodeURIComponent((await entra.getAttribute('href'))!.split('next=')[1]);
  expect(next).toMatch(/^\/parola\/\?p=casa&aggiungi=1&forma=[0-9a-f-]+&modo=anche&registra=1$/);
  await entra.click();
  await expect(page).toHaveURL(/\/entra\/\?next=/);
});

test('/parola/: anche «Aggiungi come lo dici tu» da non entrato è il modulo intero, spento', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
  await expect(page.locator('#modulo')).toBeVisible();
  await expect(page.locator('#forma')).toBeDisabled();
  await expect(page.getByRole('link', { name: /Entra per aggiungere/ })).toHaveAttribute('href', '/entra/?next=' + encodeURIComponent('/parola/?p=casa&aggiungi=1'));
});

test('/parola/: «Dove si dice» (un punto per forma) e «Nelle frasi e nei proverbi»', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  const dove = page.locator('[data-dove]');
  await expect(dove).toBeVisible();
  await expect(dove.locator('.dove-punto')).toHaveCount(3);
  await expect(dove.locator('.dove-et')).toContainText(['domo', 'domo', 'domu']);
  await expect(dove).toContainText('paesi di riferimento delle lingue');
  await expect(dove.getByRole('link', { name: /Apri l'Atlante/ })).toHaveAttribute('href', '/atlante/');
  const detti = page.locator('[data-detti]');
  await expect(detti.locator('.dd-elenco li').first()).toBeVisible();
  await expect(detti.getByRole('link', { name: 'Tutte le frasi con «casa» →' })).toHaveAttribute('href', '/frasi/?q=casa');
  await expect(detti.locator('.fonte-i-b').first()).toBeVisible();
});

test('/parola/: senza detti né forme le due sezioni non compaiono', async ({ page }) => {
  await page.route('**/api/v1/word?*', (r) => r.fulfill({ json: { results: [{ unitId: 'u1', italian: 'e2e-vuota', category: 'nome m', example: null, forms: [] }] } }));
  await page.route('**/api/v1/search?*', (r) => r.fulfill({ json: { results: [], total: 0, sayings: [] } }));
  await page.goto('/parola/?p=e2e-vuota');
  await expect(page.getByRole('heading', { level: 1, name: 'e2e-vuota' })).toBeVisible();
  await expect(page.locator('#sotto-parola')).toBeHidden();
});

test('/frasi/: «Registrala tu» al posto di «Senza voce», fonte una volta più su ogni riga per la licenza riservata, linguetta a zero nascosta', async ({ page }) => {
  await page.goto('/frasi/?tipo=modi');
  await expect(page.locator('.el > li').first()).toBeVisible();
  await expect(page.locator('main')).not.toContainText('Senza voce');
  await expect(page.locator('main')).not.toContainText('senza voce');
  const prima = page.locator('.el > li').first();
  await expect(prima.getByRole('link', { name: /^Registrala tu/ })).toHaveAttribute('href', /^\/frasi\/aggiungi\/\?come=[^&]+&registra=1$/);
  await expect(prima.locator('.fonte-breve')).toHaveText(/^Bellieni, pp?\. \S+/);       // sulla riga la forma breve; il permesso intero sta una volta sopra l'elenco e nella «i»
  await expect(prima).not.toContainText('con il permesso');
  await expect(page.locator('#fonte-una .fonte-una')).toContainText('con il permesso dell’Istituto Bellieni, non CC BY-SA');
  await expect(page.locator('.fonte-i-b').first()).toBeVisible();
  const schede = page.locator('#schede a');
  await expect(schede.filter({ hasText: 'Frasi di tutti i giorni' })).toHaveCount(0);                // a zero non compare
  // il foglietto della «i» dice la pagina del libro
  await prima.locator('.fonte-i-b').click();
  await expect(prima.getByRole('group', { name: 'Fonte' })).toContainText('pagina');
});

test('/frasi/aggiungi/: da non entrato il modulo è intero, spento, con «Entra per mandarlo →»', async ({ page }) => {
  await page.goto('/frasi/aggiungi/');
  await expect(page.locator('#accedi')).toBeVisible();
  await expect(page.locator('#modulo')).toBeVisible();
  await expect(page.locator('#forma')).toBeDisabled();
  await expect(page.locator('#significato')).toBeDisabled();
  await expect(page.getByRole('button', { name: /^Aggiungi il (proverbio|modo di dire)$/ })).toBeHidden();
  await expect(page.getByRole('link', { name: 'Entra per mandarlo →' })).toHaveAttribute('href', '/entra/?next=' + encodeURIComponent('/frasi/aggiungi/'));
});

test('/frasi/: ?q= cerca nell\'elenco (da «Tutte le frasi con…»)', async ({ page }) => {
  await page.goto('/frasi/?q=casa');
  await expect(page.locator('#q')).toHaveValue('casa');
  await expect(page.locator('.el > li').first()).toBeVisible();
});

test('home senza voci pubblicate: niente «Ascolta»', async ({ page }) => {
  const r = page.waitForResponse((x) => x.url().endsWith('/api/v1/home') && x.ok());
  await page.goto('/');
  expect((await (await r).json()).heard).toEqual([]);
  await expect(page.locator('#vetrina:visible, #vetrina-vuota:visible, #errore:visible').first()).toBeVisible();
  await expect(page.locator('#ascolta-sez')).toBeHidden();
  await expect(page.getByRole('heading', { name: 'Ascolta' })).toHaveCount(0);
});

test('home con voci pubblicate: «Ascolta» con le ultime tre', async ({ page }) => {
  const heard = [['àcua', 'acqua', 'sro', 'Cagliari'], ['domo', 'casa', 'src', 'Ozieri'], ['fazzu', 'falso', 'sdc', 'Sassari']]
    .map(([text, italian, language, place], i) => ({ id: `00000000-0000-0000-0000-00000000000${i}`, italian, text, language, languageName: language, place }));
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...HOME, heard } }));
  await page.goto('/');
  const sez = page.locator('#ascolta-sez');
  await expect(sez.getByRole('heading', { name: 'Ascolta' })).toBeVisible();
  await expect(sez.locator('li')).toHaveCount(3);
  await expect(sez.getByRole('button', { name: 'Ascolta la voce da Ozieri' })).toBeVisible();
  await expect(sez.getByRole('link', { name: 'Frasi e proverbi con la voce →' })).toHaveAttribute('href', '/frasi/?voce=1');
});

test('condividi come immagine: 1080 × 1350 disegnata nel browser, nessuna richiesta a un server, senza indirizzo del sito', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: HOME }));
  const fuori: string[] = [];
  await page.goto('/');
  page.on('request', (r) => { if (r.method() !== 'GET' || /image|png/.test(r.url())) fuori.push(r.method() + ' ' + r.url()); });
  await page.getByRole('button', { name: 'Condividi come immagine' }).click();
  const finestra = page.getByRole('dialog', { name: /Condividi «e2e-vetrina»/ });
  await expect(finestra).toBeVisible();
  const dim = await finestra.locator('canvas').evaluate((c: HTMLCanvasElement) => [c.width, c.height]);
  expect(dim).toEqual([1080, 1350]);
  await expect(finestra.getByRole('button', { name: 'Scarica l\'immagine' })).toBeVisible();
  await expect(finestra.getByRole('button', { name: 'Copia il link' })).toBeVisible();
  await expect(finestra).toContainText('1080 × 1350');
  const [file] = await Promise.all([page.waitForEvent('download'), finestra.getByRole('button', { name: 'Scarica l\'immagine' }).click()]);
  expect(file.suggestedFilename()).toBe('limbas-e2e-vetrina.png');
  const png = await (await import('node:fs/promises')).readFile((await file.path())!);
  expect(png.readUInt32BE(16)).toBe(1080);                                          // larghezza e altezza nell'intestazione PNG
  expect(png.readUInt32BE(20)).toBe(1350);
  await page.keyboard.press('Escape');
  await expect(finestra).toBeHidden();
  expect(fuori).toEqual([]);
});

test('/parola/: «Condividi» accanto al titolo apre la stessa finestra', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  await page.getByRole('button', { name: 'Condividi' }).click();
  const finestra = page.getByRole('dialog', { name: /Condividi «casa»/ });
  await expect(finestra.locator('canvas')).toBeVisible();
  expect(await finestra.locator('canvas').evaluate((c: HTMLCanvasElement) => [c.width, c.height])).toEqual([1080, 1350]);
});

const RISERVATA = { license: 'riservata', sources: [{ name: 'standard ortografico del sassarese, pagina 13', url: null }], reviewed: false };
const conTesti = (page: import('@playwright/test').Page) => page.addInitScript(() => {
  const w = window as unknown as { __testi: string[] };
  w.__testi = [];
  const f = CanvasRenderingContext2D.prototype.fillText;
  CanvasRenderingContext2D.prototype.fillText = function (t: string, ...r: [number, number]) { w.__testi.push(t); return f.call(this, t, ...r); };
});

test('immagine di una parola a licenza riservata: né «CC BY-SA» né un\'opera protetta dichiarata libera, con fonte e pagina', async ({ page }) => {
  await conTesti(page);
  const forms = [{ text: 'fazzu', language: 'sdc', languageName: 'Sassarese', place: null, id: 'f1', voices: [], credit: RISERVATA }];
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...HOME, featured: { italian: 'falso', category: 'aggettivo', forms } } }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Condividi come immagine' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  const testi = await page.evaluate(() => (window as unknown as { __testi: string[] }).__testi);
  expect(testi.join('|')).not.toContain('CC BY-SA');
  expect(testi).toContain('standard ortografico del sassarese, pagina 13, © Istituto Bellieni · con permesso');
  expect(testi).toContain('fazzu');
  expect(testi.join('|')).not.toContain('limbas.localhost');                    // niente indirizzo del sito
});

test('immagine con forme libere e riservate: una riga di fonte per ciascuna licenza', async ({ page }) => {
  await conTesti(page);
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...HOME, featured: { italian: 'mista', category: 'nome f', forms: [
    ...HOME.featured.forms, { text: 'fazzu', language: 'sdc', languageName: 'Sassarese', place: null, id: 'f3', voices: [], credit: RISERVATA }] } } }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Condividi come immagine' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  const testi = await page.evaluate(() => (window as unknown as { __testi: string[] }).__testi);
  expect(testi).toContain('Wikizionario italiano, CC BY-SA 4.0');
  expect(testi).toContain('standard ortografico del sassarese, pagina 13, © Istituto Bellieni · con permesso');
});

test('doppio clic su «Condividi come immagine»: una finestra sola', async ({ page }) => {
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: HOME }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Condividi come immagine' }).dblclick();
  await expect(page.getByRole('dialog')).toHaveCount(1);
});

test('home: la fonte riservata sta sotto la vetrina, e «Partecipa» non ha «Aggiungi una parola»', async ({ page }) => {
  const forms = [{ text: 'fazzu', language: 'sdc', languageName: 'Sassarese', place: null, id: 'f1', voices: [], credit: RISERVATA }];
  await page.route('**/api/v1/home', (r) => r.fulfill({ json: { ...HOME, featured: { italian: 'falso', category: 'aggettivo', forms },
    latest: [{ italian: 'falso', text: 'fazzu', language: 'sdc', languageName: 'Sassarese', place: null, approvedAt: '2026-12-07T10:00:00Z', credit: RISERVATA }] } }));
  await page.goto('/');
  await expect(page.locator('#nota-vetrina .fonte-r')).toContainText('standard ortografico del sassarese, pagina 13 · con il permesso dell’Istituto Bellieni, non CC BY-SA');
  await expect(page.locator('#nota-ultime .fonte-r')).toContainText('con il permesso');
  await expect(page.locator('main').getByText('Aggiungi una parola')).toHaveCount(0);       // nella pagina; il menu «Contribuisci» ce l'ha
  await expect(page.locator('.attr-mappa')).toContainText('ISTAT (via openpolis), CC BY 4.0');
  await expect(page.locator('footer')).toContainText('Testi CC BY-SA 4.0 · Software AGPL');
});

test('/parola/: i detti riservati hanno la fonte anche su ogni riga; senza voci il tasto dice «Segnala un errore»', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  await expect(page.locator('[data-detti] .dd-elenco li').first().locator('.fonte-breve')).toHaveText(/^Bellieni, pp?\. \S+/);
  await expect(page.locator('[data-detti-fonte]')).toContainText('con il permesso dell’Istituto Bellieni, non CC BY-SA');
  await expect(page.locator('[data-dove]')).toContainText('ISTAT (via openpolis), CC BY 4.0');
  await expect(page.getByRole('button', { name: 'Segnala un errore', exact: true })).toBeAttached();
});

test('telefono: parola e freccia sulla prima riga, paesi e comandi sulla seconda; nessuna riga con la sola freccia', async ({ page }) => {
  test.skip(test.info().project.name !== 'telefono', 'solo telefono');   // il confronto di posizione vale solo sul telefono
  for (const p of ['casa', 'mangiare']) {
    await page.goto(`/parola/?p=${p}`);
    const righe = page.locator('#categorie li.fr');
    const n = await righe.count();
    for (let i = 0; i < n; i++) {
      const riga = righe.nth(i);
      const parola = await riga.locator('.fr-riga > b').boundingBox();
      const freccia = await riga.locator('.fr-apri').boundingBox();
      const comandi = await riga.locator('.cluster-az').boundingBox();
      expect(Math.abs(parola!.y + parola!.height / 2 - (freccia!.y + freccia!.height / 2))).toBeLessThan(30);   // la freccia sta con la parola
      expect(comandi!.y).toBeGreaterThan(freccia!.y + freccia!.height / 2);                                       // i comandi sono sotto
    }
  }
});

test('/parola/: il bottone di invio dice «Aggiungi la traduzione» in tutti e tre i modi', async ({ page }) => {
  await page.goto('/parola/?p=casa');
  const manda = page.locator('#manda');
  // «Aggiungi come lo dici tu» (modo nuovo)
  await page.getByRole('button', { name: 'Aggiungi come lo dici tu' }).click();
  await expect(manda).toHaveText('Aggiungi la traduzione');
  await page.locator('#modulo').getByRole('button', { name: 'Annulla' }).click();
  // «Registrala tu» (modo anche)
  const riga = page.locator('#categorie li.fr', { has: page.locator('b', { hasText: /^domo$/ }) }).first();
  await riga.getByRole('button', { name: /^Registrala tu/ }).click();
  await expect(page.locator('#modulo-t')).toHaveText('Anche da me si dice così');
  await expect(manda).toHaveText('Aggiungi la traduzione');
  await page.locator('#modulo').getByRole('button', { name: 'Annulla' }).click();
  // «Anche da me si dice così» aperto da una forma
  const domu = page.locator('li.fr-gruppo[data-lingua=sro] li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
  await domu.locator('b').click();
  await domu.getByRole('button', { name: 'Anche da me si dice così' }).click();
  await expect(page.locator('#modulo-t')).toHaveText('Anche da me si dice così');
  await expect(manda).toHaveText('Aggiungi la traduzione');
  await page.locator('#modulo').getByRole('button', { name: 'Annulla' }).click();
  // «Da me si dice in un altro modo»
  await domu.getByRole('button', { name: 'Da me si dice in un altro modo' }).click();
  await expect(page.locator('#modulo-t')).toHaveText('Da me si dice in un altro modo');
  await expect(manda).toHaveText('Aggiungi la traduzione');
});
