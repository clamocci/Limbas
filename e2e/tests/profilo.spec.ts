// SPDX-License-Identifier: AGPL-3.0-or-later
// «I miei contributi», «Il mio profilo», il menu utente nella testata, Entra e l'immagine di profilo
// (mockup approvato 09/12/2026: docs/Da fare/2026-12-09-contributi-profilo-e-accesso/).
import { readFile } from 'node:fs/promises';
import { deflateSync } from 'node:zlib';
import { expect, test, type Page } from '@playwright/test';
import { compilaRegistrazione, goToPhraseWithPlaceholder, signIn, signUp } from '../helpers';
import { ADMIN } from '../ambiente';


/** Un PNG vero, colorato a fasce, della misura che si vuole: nessun file nel repository. */
function png(w: number, h: number): Buffer {
  const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (b: Buffer) => { let c = 0xffffffff; for (const x of b) c = crcTable[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type: string, data: Buffer) => {
    const body = Buffer.concat([Buffer.from(type), data]);
    const out = Buffer.alloc(body.length + 8);
    out.writeUInt32BE(data.length, 0); body.copy(out, 4); out.writeUInt32BE(crc(body), body.length + 4);
    return out;
  };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const o = y * (w * 3 + 1) + 1 + x * 3; raw[o] = (x * 255) / w; raw[o + 1] = (y * 255) / h; raw[o + 2] = 120; }
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

const me = async (page: Page) => (await (await page.request.get('/api/v1/me')).json());

test('menu utente: si apre col mouse, col clic e da tastiera, e porta alle pagine', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono il bottone apre il pannello (prova sotto)');
  await signUp(page, 'menu', { nickname: 'Menu ' + Date.now().toString(36).slice(-4) });
  await page.goto('/archivio/');
  const btn = page.locator('#user-btn');
  const menu = page.locator('#user-menu');
  await expect(btn).toBeVisible();
  await expect(menu).toBeHidden();

  // mouse: al passaggio si apre, quando se ne va si chiude
  await btn.hover();
  await expect(menu).toBeVisible();
  await expect(menu.getByRole('menuitem')).toHaveText(['I miei contributi', 'Il mio profilo', 'Esci']);   // «Amministrazione» solo a chi amministra
  await expect(menu).toContainText('@esempio.it');
  await page.mouse.move(700, 600);
  await expect(menu).toBeHidden();

  // clic: apre, un secondo clic chiude
  await btn.click();
  await expect(menu).toBeVisible();
  await page.mouse.move(700, 600);
  await expect(menu).toBeVisible();      // aperto da un clic resta anche senza il mouse: si chiude con un altro clic, fuori o con Esc
  await btn.click();
  await expect(menu).toBeHidden();

  // tastiera: Invio apre sulla prima voce, le frecce scorrono, Home e Fine vanno agli estremi, Esc torna sul nome, Tab chiude
  await page.mouse.move(700, 600);
  await btn.focus();
  await page.keyboard.press('Enter');
  await expect(menu).toBeVisible();
  await expect(menu.getByRole('menuitem').first()).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: 'Il mio profilo' })).toBeFocused();
  await page.keyboard.press('End');
  await expect(menu.getByRole('menuitem', { name: 'Esci' })).toBeFocused();
  await page.keyboard.press('ArrowDown');                       // oltre l'ultima si riparte dalla prima
  await expect(menu.getByRole('menuitem', { name: 'I miei contributi' })).toBeFocused();
  await page.keyboard.press('ArrowUp');
  await expect(menu.getByRole('menuitem', { name: 'Esci' })).toBeFocused();
  await page.keyboard.press('Home');
  await expect(menu.getByRole('menuitem').first()).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();
  await expect(btn).toBeFocused();
  await page.keyboard.press('ArrowUp');                          // freccia su: apre sull'ultima
  await expect(menu.getByRole('menuitem', { name: 'Esci' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(menu).toBeHidden();
  await btn.focus();                                              // spazio apre; Invio su una voce segue il link
  await page.keyboard.press('Space');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/profilo\/$/);
  // nessuna voce della barra è sottolineata nelle pagine dell'utente
  await expect(page.locator('.nav-voci a[style*="color:#1C1A17"]')).toHaveCount(0);

  // «Esci» dal menu
  await btn.hover();
  await menu.getByRole('menuitem', { name: 'Esci' }).click();
  await expect(page).toHaveURL((u) => u.pathname === "/");
  await expect(page.locator('#user-entra')).toBeVisible();
});

test('menu utente da telefono: il tondo apre il pannello con la persona e le sue voci', async ({ page }, info) => {
  test.skip(info.project.name !== 'telefono', 'sul computer il menu si apre sul nome (prova sopra)');
  const nickname = 'Tel ' + Date.now().toString(36).slice(-4);
  await signUp(page, 'tel', { nickname });
  await page.goto('/archivio/');
  await expect(page.locator('#menu-pannello')).toBeHidden();
  await page.locator('#user-btn').tap();
  const pannello = page.locator('#menu-pannello');
  await expect(pannello).toBeVisible();
  const utente = page.locator('#mp-utente');
  await expect(utente).toContainText(nickname);
  // dal tondo il blocco dell'utente si apre da solo, gli altri restano chiusi
  await expect(page.locator('#mp-b-utente')).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'false');
  await expect(utente.getByRole('link')).toHaveText(['I miei contributi', 'Il mio profilo']);
  await expect(utente.getByRole('button', { name: 'Esci' })).toBeVisible();
  await utente.getByRole('link', { name: 'Il mio profilo' }).tap();
  await expect(page).toHaveURL(/\/profilo\/$/);
  await expect(page.getByRole('heading', { name: 'Il mio profilo' })).toBeVisible();
});

test('amministratore: «Amministrazione» sta nel menu e nel profilo, non nella barra', async ({ page }, info) => {
  await signIn(page, ADMIN, 'Admin E2E');
  await page.goto('/archivio/');
  await expect(page.locator('.nav-voci').getByText('Amministrazione')).toHaveCount(0);
  if (info.project.name === 'computer') {
    await page.locator('#user-btn').hover();
    await expect(page.locator('#user-menu').getByRole('menuitem', { name: 'Amministrazione' })).toBeVisible();
  } else {
    await page.locator('#user-btn').tap();
    await page.locator('#mp-b-utente').tap();
    await expect(page.locator('#mp-utente').getByRole('link', { name: 'Amministrazione' })).toBeVisible();
  }
  // la testata si ricorda dell'amministratore: alla pagina dopo c'è già, prima che il server risponda
  expect(JSON.parse((await page.evaluate(() => localStorage.getItem('limbas.testata')))!).admin).toBe(true);
  await page.goto('/profilo/');
  await expect(page.getByText('Amministratore', { exact: true })).toBeVisible();
  await page.getByRole('link', { name: 'Amministrazione', exact: true }).first().click();
  await expect(page).toHaveURL(/\/amministrazione\//);
});

test('profilo: cambia il soprannome sul posto, la spunta, e cancellare l\'account chiede conferma', async ({ page }) => {
  const nick = 'Prof ' + Date.now().toString(36).slice(-4);
  await signUp(page, 'prof', { nickname: nick });
  await page.goto('/profilo/');
  await expect(page.getByRole('heading', { name: 'Il mio profilo' })).toBeVisible();
  await expect(page.locator('#p-nick')).toHaveText(nick);
  await expect(page.getByRole('heading', { name: 'I tuoi ruoli' })).toHaveCount(0);        // chi non ha ruoli non vede il gruppo

  // «Cambia» apre il campo al posto della riga (niente finestre del browser)
  await page.locator('#cambia').click();
  await expect(page.locator('#f-nick')).toBeVisible();
  await page.locator('#nuovo-nick').fill('Nome <x>');
  await page.getByRole('button', { name: 'Salva' }).click();
  await expect(page.locator('#nick-err')).toBeVisible();
  await page.locator('#nuovo-nick').fill(nick + ' bis');
  await page.getByRole('button', { name: 'Salva' }).click();
  await expect(page.locator('#p-nick')).toHaveText(nick + ' bis');
  expect((await me(page)).nickname).toBe(nick + ' bis');
  await expect(page.locator('#user-nome')).toHaveText(nick + ' bis');                      // anche la testata

  // la spunta
  const mostra = page.getByLabel(/Mostra il mio soprannome fra chi ha aiutato/);
  await expect(mostra).toBeChecked();
  await mostra.uncheck();
  await expect.poll(async () => (await me(page)).showName).toBe(false);
  await expect(page.getByText('Oggi non compare.')).toBeVisible();
  await expect(page.getByText(/l'immagine la vedi solo tu/)).toBeVisible();

  // «Cancella» chiede conferma sul posto: «No» non cancella niente
  await page.getByRole('button', { name: 'Cancella il mio account' }).click();
  await expect(page.locator('#cancella-conf')).toContainText(/registrazioni vocali.*vengono cancellate.*testi già approvati restano, senza il tuo nome/);
  await page.locator('#cancella-no').click();
  await expect(page.locator('#cancella-conf')).toBeHidden();
  expect((await page.request.get('/api/v1/me')).status()).toBe(200);
  await page.evaluate(() => { localStorage.setItem('limbas.cultura.bozza.poesia', '{"titolo":"x"}'); localStorage.setItem('limbas.oggi.archivio.sdc', '{"n":3}'); });
  await page.getByRole('button', { name: 'Cancella il mio account' }).click();
  await expect(page.locator('#cancella-conf')).toContainText("Il nome dell'autore di una poesia, se l'hai fatto comparire, resta con la poesia");
  await page.getByRole('button', { name: "Cancella l'account" }).click();
  await expect(page).toHaveURL((u) => u.pathname === "/");
  expect((await page.request.get('/api/v1/me')).status()).toBe(401);
  // dopo la cancellazione il browser non ricorda più niente di lei: nessuna chiave limbas.* (bozze, contatori, testata)
  expect(await page.evaluate(() => Object.keys(localStorage).filter((k) => k.startsWith('limbas.')))).toEqual([]);
});

test('«Esci» toglie dal browser bozze e contatori', async ({ page }) => {
  await signUp(page, 'esci', { nickname: 'Esci ' + Date.now().toString(36).slice(-4) });
  await page.goto('/profilo/');
  await page.evaluate(() => { localStorage.setItem('limbas.cultura.bozza.poesia', '{"titolo":"x"}'); localStorage.setItem('limbas.oggi.archivio.sdc', '{"n":3}'); });
  await page.locator('#esci').click();
  await expect(page).toHaveURL((u) => u.pathname === '/');
  expect(await page.evaluate(() => Object.keys(localStorage).filter((k) => k.startsWith('limbas.')))).toEqual([]);
});

test('profilo e contributi senza accesso mandano a Entra, e tornano qui', async ({ page }) => {
  await page.goto('/profilo/');
  await expect(page).toHaveURL(/\/entra\/\?next=%2Fprofilo%2F/);
  await page.goto('/traduci/contributi/');
  await expect(page).toHaveURL(/\/entra\/\?next=%2Ftraduci%2Fcontributi%2F/);
});

test('I miei contributi: da vuota niente filtri né tabella, poi solo i filtri con qualcosa dentro', async ({ page }) => {
  await signUp(page, 'contr');
  await page.goto('/traduci/contributi/');
  await expect(page.getByText('Non hai ancora proposto niente.')).toBeVisible();
  await expect(page.locator('#filtri')).toBeHidden();
  for (const t of await page.locator('.testa').all()) await expect(t).toBeHidden();      // due intestazioni di tabella: ognuna nascosta
  await expect(page.locator('#vuoto').getByRole('link', { name: 'Traduci le parole' })).toBeVisible();
  await expect(page.locator('#vuoto').getByRole('link', { name: 'Frasi e proverbi' })).toBeVisible();

  await page.goto('/traduci/frase/?lingua=sdc');
  await goToPhraseWithPlaceholder(page);
  const chips = await page.locator('#frase .sp').allInnerTexts();
  await page.getByLabel(/Come lo diresti/).fill(`[ESEMPIO] ${chips.join(' ')} contributi ${Date.now().toString(36)}`);
  await page.getByRole('button', { name: /Invia/ }).click();
  await expect(page.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

  await page.goto('/traduci/contributi/');
  await expect(page.locator('#filtri .filtro')).toHaveText(['Tutte 1', 'In attesa 1']);          // i filtri a zero non compaiono
  await expect(page.getByText('Non hai ancora proposto niente.')).toBeHidden();
  await expect(page.getByText('Il tuo profilo')).toHaveCount(0);                               // il profilo ha la sua pagina
  await page.getByRole('button', { name: 'Ritira la proposta' }).click();
  await expect(page.locator('#filtri .filtro')).toHaveText(['Tutte 1', 'Ritirate 1']);
});

test('Entra: due schede, prima i campi poi «oppure» con gli altri, errori sotto il campo, e l\'invito', async ({ page }) => {
  await page.goto('/entra/');
  await expect(page.getByRole('heading', { name: 'Entra in Limbas' })).toBeVisible();
  await expect(page.getByRole('tab', { name: 'Entra' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('tab', { name: 'Registrati' })).toHaveAttribute('aria-selected', 'false');
  const entra = page.locator('#p-entra');
  const id = entra.getByLabel('Username o email');
  await expect(id).toHaveAttribute('autocomplete', 'username');
  await expect(entra.getByLabel('Password', { exact: true })).toHaveAttribute('autocomplete', 'current-password');
  const oppure = page.locator('.oppure');
  await expect(oppure).toBeVisible();
  const [yId, yOppure, yMacondo] = await Promise.all([id, oppure, page.getByTestId('accedi-macondo')].map(async (l) => (await l.boundingBox())!.y));
  expect(yId).toBeLessThan(yOppure);
  expect(yOppure).toBeLessThan(yMacondo);
  await expect(page.locator('.p-entra aside')).toHaveCount(0);                                  // niente seconda colonna
  await expect(page.getByRole('button', { name: 'Password dimenticata?' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);   // nemmeno a 390 px scorre di lato

  // l'errore sta sotto il campo, che si segna; è un avviso letto dal lettore di schermo
  await id.fill('maria');
  await entra.getByLabel('Password', { exact: true }).fill('quella-sbagliata-1');
  await page.route('**/api/v1/auth/login', (r) => r.fulfill({ status: 401, json: { error: 'invalid_credentials' } }));
  await entra.getByRole('button', { name: /^Entra/ }).click();
  await expect(page.locator('#err-entra')).toHaveAttribute('role', 'alert');
  await expect(page.locator('#err-entra')).toContainText('Username, email o password non vanno bene');
  await expect(entra.getByLabel('Password', { exact: true })).toHaveAttribute('aria-invalid', 'true');
  await page.unroute('**/api/v1/auth/login');

  // la scheda «Registrati»: gli errori stanno sotto ciascun campo
  await page.getByRole('tab', { name: 'Registrati' }).click();
  await expect(page.getByRole('heading', { name: 'Crea il tuo account' })).toBeVisible();
  const reg = page.locator('#p-registrati');
  await expect(reg.getByLabel('Username', { exact: true })).toHaveAttribute('autocomplete', 'username');
  await expect(reg.getByLabel('Password', { exact: true })).toHaveAttribute('autocomplete', 'new-password');
  await reg.getByLabel('La tua email').fill('maria@esempio');
  await reg.getByLabel('Username', { exact: true }).fill('ab');
  await reg.getByLabel('Password', { exact: true }).fill('corta');
  await reg.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.locator('#err-r-email')).toHaveText('Questo indirizzo non sembra giusto. Controlla e riprova.');
  await expect(page.locator('#err-r-user')).toContainText('da 3 a 30 caratteri');
  await expect(page.locator('#err-r-pw')).toHaveText('La password deve avere almeno 10 caratteri.');
  await expect(page.locator('#err-registrati')).toContainText('casella sull\'età');
  await expect(reg.getByLabel('Username', { exact: true })).toHaveAttribute('aria-invalid', 'true');

  await compilaRegistrazione(page, { email: 'maria@esempio.it', username: 'maria.rossi', password: 'una-password-lunga-1' });
  await reg.getByLabel('Ripeti la password').fill('una-password-lunga-2');
  await reg.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.locator('#err-r-pw2')).toHaveText('Le due password non sono uguali.');
  await reg.getByLabel('Ripeti la password').fill('una-password-lunga-1');
  await page.route('**/api/v1/auth/register', (r) => r.fulfill({ status: 409, json: { error: 'username_taken' } }));
  await reg.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.locator('#err-r-user')).toHaveText('Questo username è già preso. Scegline un altro.');
  await page.unroute('**/api/v1/auth/register');

  // un errore dell'accesso con Macondo resta nel riquadro in alto
  await page.goto('/entra/?errore=annullato');
  await expect(page.locator('#err-social')).toContainText('Hai annullato l\'accesso');

  // da un invito si sa perché
  await page.goto('/entra/?next=' + encodeURIComponent('/invito/?id=esempio'));
  await expect(page.getByRole('heading', { name: "Entra per accettare l'invito" })).toBeVisible();
  await expect(page.locator('#intro-acc')).toContainText("l'email a cui è arrivato l'invito");
  await page.getByRole('tab', { name: 'Registrati' }).click();
  await expect(page.getByRole('heading', { name: "Registrati per accettare l'invito" })).toBeVisible();
  // nessuna voce della barra è sottolineata in Entra
  await expect(page.locator('.nav-voci a[style*="color:#1C1A17"]')).toHaveCount(0);
});

test('immagine di profilo: scelta, ritaglio, salvataggio di 256 px, visibilità, «Togli» e cancellazione', async ({ page, browser }) => {
  const nick = 'Img ' + Date.now().toString(36).slice(-4);
  await signUp(page, 'img', { nickname: nick });
  await page.goto('/profilo/');
  await expect(page.locator('#av-tondo')).toHaveText(nick.charAt(0).toUpperCase());              // senza immagine, l'iniziale
  await expect(page.getByRole('button', { name: "Scegli un'immagine" })).toBeVisible();

  // controlli nel browser, prima del ritaglio
  const file = page.locator('#av-file');
  await file.setInputFiles({ name: 'testo.png', mimeType: 'image/png', buffer: Buffer.from('questo non è un\'immagine, anche se si chiama .png') });
  await expect(page.locator('#av-err')).toContainText('Questo formato non va bene');
  await expect(page.locator('#av-ritaglio')).toBeHidden();
  await file.setInputFiles({ name: 'grande.png', mimeType: 'image/png', buffer: Buffer.concat([png(10, 10), Buffer.alloc(3 * 1024 * 1024)]) });
  await expect(page.locator('#av-err')).toContainText('Questo file è troppo grande');
  await expect(page.locator('#av-err')).toContainText('Il massimo è 2 MB');

  // un file vero: si apre il ritaglio, si sposta, si ingrandisce, si salva
  await file.setInputFiles({ name: 'prova.png', mimeType: 'image/png', buffer: png(400, 240) });
  await expect(page.locator('#av-ritaglio')).toBeVisible();
  await expect(page.locator('#av-err')).toBeHidden();
  const prima = await page.locator('#rt-img').evaluate((i) => (i as HTMLElement).style.transform);
  await page.locator('#rt-zoom').fill('200');
  await page.locator('#rt-area').focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowUp');
  expect(await page.locator('#rt-img').evaluate((i) => (i as HTMLElement).style.transform)).not.toBe(prima);
  // trascinamento con il mouse (su telefono con il dito: stessi eventi del puntatore)
  const box = (await page.locator('#rt-area').boundingBox())!;
  await page.mouse.move(box.x + 120, box.y + 120);
  await page.mouse.down();
  await page.mouse.move(box.x + 160, box.y + 140, { steps: 4 });
  await page.mouse.up();
  await page.getByRole('button', { name: 'Usa questa' }).click();
  await expect(page.locator('#av-togli')).toBeVisible();                                         // «Cambia» e «Togli»
  await expect(page.locator('#av-tondo img')).toBeVisible();
  const dopo = await me(page);
  expect(dopo.avatar).toMatch(/^[0-9a-f]{32}$/);
  await expect(page.locator('#user-tondo img')).toBeVisible();                                    // anche nella testata
  expect(JSON.parse((await page.evaluate(() => localStorage.getItem('limbas.testata')))!).avatar).toBe(dopo.avatar);

  // quello che sta sul server è un JPEG di 256 px
  const res = await page.request.get('/api/v1/avatars/' + dopo.avatar);
  expect(res.status()).toBe(200);
  expect(res.headers()['content-type']).toBe('image/jpeg');
  const lato = await page.evaluate(async (k) => { const b = await createImageBitmap(await (await fetch('/api/v1/avatars/' + k)).blob()); return [b.width, b.height]; }, dopo.avatar);
  expect(lato).toEqual([256, 256]);

  // visibilità: con la spunta la vede anche chi non è entrato; senza, solo lei
  const ospite = await (await browser.newContext(test.info().project.use)).newPage();
  expect((await ospite.request.get('/api/v1/avatars/' + dopo.avatar)).status()).toBe(200);
  await page.getByLabel(/Mostra il mio soprannome fra chi ha aiutato/).uncheck();
  await expect(page.getByText(/l'immagine la vedi solo tu/)).toBeVisible();
  expect((await ospite.request.get('/api/v1/avatars/' + dopo.avatar)).status()).toBe(404);
  expect((await page.request.get('/api/v1/avatars/' + dopo.avatar)).status()).toBe(200);
  await page.getByLabel(/Mostra il mio soprannome fra chi ha aiutato/).check();
  await expect.poll(async () => (await ospite.request.get('/api/v1/avatars/' + dopo.avatar)).status()).toBe(200);

  // «Grazie a chi ha tradotto»: chi compare col soprannome compare col tondo
  await page.route('**/api/v1/projects/*/progress', async (route) => {
    const j = await (await route.fetch()).json();
    for (const l of j.languages) if (l.open) { l.contributors = [nick]; l.people = [{ name: nick, avatar: dopo.avatar }, { name: 'Senza Immagine', avatar: null }]; }
    await route.fulfill({ json: j });
  });
  await page.goto('/traduci/');
  await expect(page.locator('#grazie li.gz').first().locator('img')).toHaveAttribute('src', '/api/v1/avatars/' + dopo.avatar);
  await expect(page.locator('#grazie li.gz', { hasText: 'Senza Immagine' }).locator('.gz-tondo')).toHaveText('S');
  await page.unroute('**/api/v1/projects/*/progress');

  // «Togli» chiede conferma sul posto
  await page.goto('/profilo/');
  await page.locator('#av-togli').click();
  await expect(page.getByText("Togliere l'immagine? Torna il tondo con l'iniziale.")).toBeVisible();
  await page.locator('#av-togli-no').click();
  expect((await me(page)).avatar).toBe(dopo.avatar);
  await page.locator('#av-togli').click();
  await page.locator('#av-togli-si').click();
  await expect.poll(async () => (await me(page)).avatar).toBeNull();
  await expect(page.locator('#av-tondo')).toHaveText(nick.charAt(0).toUpperCase());
  await expect(page.locator('#user-tondo')).toHaveText(nick.charAt(0).toUpperCase());
  expect((await page.request.get('/api/v1/avatars/' + dopo.avatar)).status()).toBe(404);          // il file non c'è più

  // con l'account sparisce anche l'immagine
  await file.setInputFiles({ name: 'ancora.png', mimeType: 'image/png', buffer: png(240, 400) });
  await page.getByRole('button', { name: 'Usa questa' }).click();
  await expect.poll(async () => (await me(page)).avatar).not.toBeNull();
  const ultima = (await me(page)).avatar;
  await page.getByRole('button', { name: 'Cancella il mio account' }).click();
  await page.getByRole('button', { name: "Cancella l'account" }).click();
  await expect(page).toHaveURL((u) => u.pathname === "/");
  expect((await ospite.request.get('/api/v1/avatars/' + ultima)).status()).toBe(404);
});

test('profilo: «Scarica i tuoi dati» salva il file JSON di GET /v1/me/export', async ({ page }) => {
  await signUp(page, 'esporta', { nickname: 'Esporta ' + Date.now().toString(36).slice(-4) });
  await page.goto('/profilo/');
  const [scarico] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Scarica i tuoi dati' }).click()]);
  expect(scarico.suggestedFilename()).toMatch(/^limbas-i-miei-dati-\d{4}-\d{2}-\d{2}\.json$/);
  const path = await scarico.path();
  const dati = JSON.parse(await readFile(path!, 'utf8'));
  expect(typeof dati).toBe('object');
  expect(dati.account.email).toMatch(/^esporta\./);
});
