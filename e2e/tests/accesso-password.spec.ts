// SPDX-License-Identifier: AGPL-3.0-or-later
// Registrazione, conferma dell'email una volta sola, accesso con username e con email, password dimenticata.
// Telefono (390) e computer: i due progetti di Playwright lanciano lo stesso giro.
import { expect, test } from '@playwright/test';
import { MAIL } from '../ambiente';
import { compilaRegistrazione, confermaEmail, entraConPassword, esciDaLimbas, linkFromMail, registra, uniqueEmail } from '../helpers';

const nuova = 'una-password-nuova-e-lunga-9';
const sigla = () => Date.now().toString(36).slice(-5) + Math.random().toString(36).slice(2, 5);

test('registrazione → conferma una volta sola → esci → entra con username → esci → entra con email → password dimenticata → entra con la nuova', async ({ page, context }) => {
  const email = uniqueEmail('pw');
  const username = 'pw' + sigla();
  const nick = 'Pw ' + sigla().slice(0, 5);

  // ---- registrazione e conferma ----------------------------------------------------------------
  await registra(page, email, { username, nickname: nick, next: '/profilo/' });
  await expect(page).toHaveURL(/\/profilo\/$/);
  const me = await (await page.request.get('/api/v1/me')).json();
  expect(me).toMatchObject({ email, username, hasPassword: true, consentGiven: true, profileComplete: true, nickname: nick });
  expect(JSON.stringify(me)).not.toMatch(/pbkdf2|password-di-prova/);

  // il link di conferma si usa una volta sola
  const link = await linkFromMail(email);
  await esciDaLimbas(context);
  await page.goto(link);
  await page.getByLabel('La password che hai scelto').fill('password-di-prova-per-gli-e2e');
  await page.getByRole('button', { name: /^Conferma/ }).click();
  await expect(page.getByRole('heading', { name: 'Questo link non vale più' })).toBeVisible();
  expect((await page.request.get('/api/v1/me')).status()).toBe(401);

  // ---- entra con lo username -------------------------------------------------------------------
  await page.goto('/entra/?next=' + encodeURIComponent('/profilo/'));
  await page.locator('#p-entra').getByLabel('Username o email').fill(username.toUpperCase());          // le maiuscole non contano
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill('una-password-sbagliata');
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page.locator('#err-entra')).toContainText('non vanno bene');
  await expect(page).toHaveURL(/\/entra\//);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill('password-di-prova-per-gli-e2e');
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page).toHaveURL(/\/profilo\/$/);
  await expect(page.locator('#p-username')).toHaveText(username);

  // ---- entra con l'email -----------------------------------------------------------------------
  await esciDaLimbas(context);
  await page.goto('/entra/');
  await page.locator('#p-entra').getByLabel('Username o email').fill(email);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill('password-di-prova-per-gli-e2e');
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page).toHaveURL((u) => !u.pathname.startsWith('/entra'));
  expect((await (await page.request.get('/api/v1/me')).json()).username).toBe(username);

  // ---- password dimenticata ----------------------------------------------------------------------
  await esciDaLimbas(context);
  await page.goto('/entra/');
  await page.getByRole('button', { name: 'Password dimenticata?' }).click();
  await expect(page.getByRole('heading', { name: 'Scegli una nuova password' })).toBeVisible();
  const since = Date.now() - 2000;
  await page.locator('#s-dimenticata').getByLabel('La tua email').fill(email);
  await page.getByRole('button', { name: /Mandami il link/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();
  await page.goto(await linkFromMail(email, since, /https?:\/\/\S+\/entra\/nuova-password\/\?token=\S+/));
  await expect(page.getByRole('heading', { name: 'Scegli la tua password' })).toBeVisible();
  await page.getByLabel('Nuova password', { exact: true }).fill('corta');
  await page.getByLabel('Ripeti la password').fill('corta');
  await page.getByRole('button', { name: /Salva la password/ }).click();
  await expect(page.locator('#err-n-pw')).toHaveText('La password deve avere almeno 10 caratteri.');   // il link non si brucia
  await page.getByLabel('Nuova password', { exact: true }).fill(nuova);
  await page.getByLabel('Ripeti la password').fill(nuova);
  await page.getByRole('button', { name: /Salva la password/ }).click();
  await expect(page.getByRole('heading', { name: 'Fatto' })).toBeVisible();
  await page.getByTestId('vai-entra').click();

  // la vecchia non vale più, la nuova sì
  await page.locator('#p-entra').getByLabel('Username o email').fill(username);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill('password-di-prova-per-gli-e2e');
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page.locator('#err-entra')).toContainText('non vanno bene');
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill(nuova);
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page).toHaveURL((u) => !u.pathname.startsWith('/entra'));
  expect((await page.request.get('/api/v1/me')).status()).toBe(200);
});

test('chi non ha confermato non entra, e un indirizzo già registrato riceve un avviso e nessun link di conferma', async ({ page, context }) => {
  const email = uniqueEmail('nc');
  const username = 'nc' + sigla();
  await page.goto('/entra/?scheda=registrati');
  const since = Date.now() - 2000;
  await compilaRegistrazione(page, { email, username });
  await page.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();

  // prima della conferma: stesso errore di una password sbagliata, nessuna sessione
  await esciDaLimbas(context);
  await page.goto('/entra/');
  await page.locator('#p-entra').getByLabel('Username o email').fill(username);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill('password-di-prova-per-gli-e2e');
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page.locator('#err-entra')).toContainText('conferma prima l\'indirizzo');
  expect((await page.request.get('/api/v1/me')).status()).toBe(401);

  // conferma e profilo
  await page.goto(await linkFromMail(email, since));
  await page.getByLabel('La password che hai scelto').fill('una-password-sbagliata');
  await page.getByRole('button', { name: /^Conferma/ }).click();
  await expect(page.locator('#err-conferma')).toContainText('La password non è quella che hai scelto registrandoti');   // il link resta valido
  await confermaEmail(page);
  await entraConPassword(page, username);
  await page.getByRole('textbox', { name: 'Soprannome' }).fill('Nc ' + sigla().slice(0, 5));
  await page.getByRole('button', { name: /Comincia/ }).click();
  await expect(page.locator('#user-btn')).toBeVisible();

  // di nuovo «Registrati» con lo stesso indirizzo: la risposta è quella di sempre, ma arriva un avviso senza link
  await esciDaLimbas(context);
  await page.goto('/entra/?scheda=registrati');
  const oggetti = async () => {
    const lista = (await (await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent('to:' + email)}`)).json()) as { messages?: { Subject: string; Created: string }[] };
    return (lista.messages ?? []).sort((a, b) => a.Created.localeCompare(b.Created)).map((m) => m.Subject);
  };
  const prima = (await oggetti()).length;                      // contando i messaggi, non l'ora: l'orologio della posta può non essere quello del test
  await compilaRegistrazione(page, { email, username: 'altro' + sigla() });
  await page.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();
  await expect.poll(async () => (await oggetti()).slice(prima)).toEqual(['Hai già un account su Limbas']);
});

test('«Imposta la password» dal profilo: un account senza password la sceglie dal link, poi entra', async ({ page, context }) => {
  // un account come quelli di una volta: confermato, senza password (qui si toglie la password a quello appena registrato)
  const email = uniqueEmail('imp');
  await registra(page, email, { next: '/profilo/' });
  const { psql } = await import('../ambiente');
  psql(`UPDATE limbas.users SET "PasswordHash" = NULL WHERE "NormalizedEmail" = '${email}'`);
  await page.goto('/profilo/');
  await expect(page.locator('#p-password')).toHaveText('Non impostata');
  const since = Date.now() - 2000;
  await page.getByRole('button', { name: 'Imposta la password' }).click();
  await expect(page.locator('#p-password-nota')).toContainText('Ti abbiamo mandato un link');
  await page.goto(await linkFromMail(email, since, /https?:\/\/\S+\/entra\/nuova-password\/\?token=\S+/));
  await page.getByLabel('Nuova password', { exact: true }).fill(nuova);
  await page.getByLabel('Ripeti la password').fill(nuova);
  await page.getByRole('button', { name: /Salva la password/ }).click();
  await expect(page.getByRole('heading', { name: 'Fatto' })).toBeVisible();

  await esciDaLimbas(context);
  await page.goto('/entra/');
  await page.locator('#p-entra').getByLabel('Username o email').fill(email);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill(nuova);
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  await expect(page).toHaveURL((u) => !u.pathname.startsWith('/entra'));

  // e dal profilo la cambia, chiedendo quella di adesso
  await page.goto('/profilo/');
  await page.locator('#cambia-password').click();
  await page.getByLabel('Password attuale', { exact: true }).fill('non-e-questa-password');
  await page.getByLabel('Nuova password', { exact: true }).fill('un-altra-password-lunga-3');
  await page.getByLabel('Ripeti la nuova password').fill('un-altra-password-lunga-3');
  await page.getByRole('button', { name: 'Salva la password' }).click();
  await expect(page.locator('#password-err')).toHaveText('La password di adesso non è questa.');
  await page.getByLabel('Password attuale', { exact: true }).fill(nuova);
  await page.getByRole('button', { name: 'Salva la password' }).click();
  await expect(page.locator('#p-password-nota')).toContainText('Password cambiata');
});

test('un link di nuova password senza token o scaduto lo dice, e un accesso senza password non esiste più', async ({ page, request }) => {
  await page.goto('/entra/nuova-password/');
  await expect(page.getByRole('heading', { name: 'Questo link non vale più' })).toBeVisible();
  await page.goto('/entra/nuova-password/?token=lnk_inventato');
  await page.getByLabel('Nuova password', { exact: true }).fill(nuova);
  await page.getByLabel('Ripeti la password').fill(nuova);
  await page.getByRole('button', { name: /Salva la password/ }).click();
  await expect(page.getByRole('heading', { name: 'Questo link non vale più' })).toBeVisible();
  await page.goto('/entra/conferma/');
  await expect(page.getByRole('heading', { name: 'Questo link non vale più' })).toBeVisible();
  // il vecchio «ti mandiamo un link per entrare» non c'è: né il modulo né la rotta
  await page.goto('/entra/');
  await expect(page.getByRole('button', { name: /Mandami il link/ })).toHaveCount(0);
  const r = await request.post('/api/v1/auth/link', { data: { email: 'x@esempio.it' }, headers: { Origin: 'http://prove.limbas.localhost:8090' } });
  expect([404, 405]).toContain(r.status());
});
