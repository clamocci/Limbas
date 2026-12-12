// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, type BrowserContext, type Page } from '@playwright/test';
import { BASE, MAIL, psql } from './ambiente';

export const uniqueEmail = (tag: string) => `${tag}.${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}@esempio.it`;

/** La password di tutti gli account di prova: nessun valore vero, serve solo a entrare nell'ambiente delle prove. */
export const PASSWORD_PROVA = 'password-di-prova-per-gli-e2e';
const LINK_CONFERMA = /https?:\/\/\S+\/entra\/conferma\/\?token=\S+/;
const LINK_NUOVA_PASSWORD = /https?:\/\/\S+\/entra\/nuova-password\/\?token=\S+/;

/** Legge dalla posta in uscita (mailpit) il link mandato a `email` (di conferma, se non si dice altro). */
export async function linkFromMail(email: string, since = 0, link = LINK_CONFERMA): Promise<string> {
  for (let i = 0; i < 30; i++) {
    const res = await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent('to:' + email)}`);
    const list = (await res.json()) as { messages?: { ID: string; Created: string }[] };
    if (list.messages?.length) {
      const fresh = list.messages.filter((m) => Date.parse(m.Created) >= since);
      if (!fresh.length) { await new Promise((r) => setTimeout(r, 500)); continue; }
      const newest = [...fresh].sort((a, b) => b.Created.localeCompare(a.Created))[0];
      const msg = (await (await fetch(`${MAIL}/api/v1/message/${newest.ID}`)).json()) as { Text: string };
      const m = msg.Text.match(link);
      if (m) return m[0];
    }
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error('Nessuna email arrivata a ' + email);
}

/** Compila la scheda «Registrati» di /entra/ (senza inviare). */
export async function compilaRegistrazione(page: Page, dati: { email: string; username: string; password?: string; eta?: boolean }) {
  const pw = dati.password ?? PASSWORD_PROVA;
  const modulo = page.locator('#p-registrati');
  await modulo.getByLabel('La tua email').fill(dati.email);
  await modulo.getByLabel('Username', { exact: true }).fill(dati.username);
  await modulo.getByLabel('Password', { exact: true }).fill(pw);
  await modulo.getByLabel('Ripeti la password').fill(pw);
  if (dati.eta !== false) await modulo.getByLabel(/Ho almeno 14 anni/).check();
}

/** Nella pagina del link di conferma: la password scelta alla registrazione, «Conferma», poi «Email confermata, ora entra». La conferma non apre la sessione. */
export async function confermaEmail(page: Page, password = PASSWORD_PROVA) {
  await page.getByLabel('La password che hai scelto').fill(password);
  await page.getByRole('button', { name: /^Conferma/ }).click();
  await expect(page.locator('#ok-confermata')).toContainText('Email confermata, ora entra');
}

/** Dalla scheda «Entra» con username (o email) e password. */
export async function entraConPassword(page: Page, utente: string, password = PASSWORD_PROVA) {
  await page.locator('#p-entra').getByLabel('Username o email').fill(utente);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill(password);
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
}

/** Dalla pagina /entra/ già aperta: scheda «Registrati» → link di conferma letto dalla posta → «Conferma» → soprannome → «Comincia». */
export async function registraDaEntra(page: Page, email: string, opts: { nickname?: string; showName?: boolean; username?: string } = {}) {
  const username = opts.username ?? 'e2e' + Date.now().toString(36) + Math.random().toString(36).slice(2, 6);
  const since = Date.now() - 2000;
  await page.getByRole('tab', { name: 'Registrati' }).click();
  await compilaRegistrazione(page, { email, username });
  await page.getByRole('button', { name: /^Registrati/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();

  await page.goto(await linkFromMail(email, since));
  await expect(page.getByRole('heading', { name: 'Eccoti!' })).toBeVisible();
  await confermaEmail(page);
  await entraConPassword(page, username);

  await expect(page.getByRole('heading', { name: 'Come vuoi farti chiamare?' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Soprannome' }).fill(opts.nickname ?? `E2E ${username.slice(3, 9)} ${Date.now().toString(36).slice(-4)}`);
  if (opts.showName === false) await page.getByLabel(/Mostra il mio soprannome/).uncheck();
  await page.getByRole('button', { name: /Comincia/ }).click();
  return { username };
}

/**
 * Registra un indirizzo dall'interfaccia. `next` è la pagina dove si torna alla fine (il link dell'email la porta con sé).
 */
export async function registra(page: Page, email: string, opts: { nickname?: string; showName?: boolean; next?: string; username?: string } = {}) {
  const next = opts.next ?? '/traduci/frase/?lingua=sdc';
  // il giro intero di Macondo (senza categoria): le pagine di Traduci hanno ora più «Inizia», una per categoria
  await page.goto('/entra/?next=' + encodeURIComponent(next));
  const { username } = await registraDaEntra(page, email, opts);
  // il link dell'email porta con sé la pagina di partenza: dopo il profilo si torna lì
  await expect(page).toHaveURL(new RegExp(next.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '$'));
  return { username };
}

/** Entra come un volontario nuovo: registrazione, conferma dell'email, soprannome. */
export async function signUp(page: Page, tag: string, opts: { nickname?: string; showName?: boolean } = {}) {
  const email = uniqueEmail(tag);
  const { username } = await registra(page, email, opts);
  return { email, username };
}

/** Salta finché la frase mostrata ha almeno una parte colorata (segnaposto o tag). */
export async function goToPhraseWithPlaceholder(page: Page) {
  for (let i = 0; i < 15; i++) {
    await expect(page.locator('#frase')).toBeVisible();
    if ((await page.locator('#frase .sp').count()) > 0) return;
    await page.getByRole('button', { name: 'Salta' }).click();
    await page.waitForTimeout(300);
  }
  throw new Error('Nessuna frase con segnaposto trovata');
}

/**
 * Entra con un indirizzo. Se l'account non c'è, lo registra (con il soprannome dato). Se c'è già (l'amministratore, un curatore invitato) e
 * non ha una password, la sceglie dal link di «Password dimenticata?» come farebbe una persona; poi entra da «Entra» con email e password.
 */
export async function signIn(page: Page, email: string, nickname = 'E2E ' + Math.random().toString(36).slice(2, 6)) {
  const esiste = psql(`SELECT count(*) FROM limbas.users WHERE "NormalizedEmail" = '${email.replace(/'/g, '')}'`) !== '0';
  if (!esiste) { await registra(page, email, { nickname, next: '/' }); await expect(page.locator('#user-btn')).toBeVisible(); return; }

  resetLinks(email);
  const since = Date.now() - 2000;
  const origin = { Origin: BASE };
  expect((await page.request.post('/api/v1/auth/password/forgot', { data: { email }, headers: origin })).status()).toBe(202);
  const token = new URL(await linkFromMail(email, since, LINK_NUOVA_PASSWORD)).searchParams.get('token');
  expect((await page.request.post('/api/v1/auth/password/reset', { data: { token, password: PASSWORD_PROVA }, headers: origin })).status()).toBe(204);

  await page.goto('/entra/');
  await page.locator('#p-entra').getByLabel('Username o email').fill(email);
  await page.locator('#p-entra').getByLabel('Password', { exact: true }).fill(PASSWORD_PROVA);
  await page.locator('#p-entra').getByRole('button', { name: /^Entra/ }).click();
  const profilo = page.getByRole('heading', { name: 'Come vuoi farti chiamare?' });
  const nuovo = await Promise.race([
    profilo.waitFor({ timeout: 10000 }).then(() => true),
    page.waitForURL((u) => !u.pathname.startsWith('/entra'), { timeout: 10000 }).then(() => false),
  ]);
  if (nuovo) {
    await page.getByRole('textbox', { name: 'Soprannome' }).fill(nickname);
    if (await page.locator('#riga-eta').isVisible()) await page.locator('#s-primo').getByLabel(/Ho almeno 14 anni/).check();
    await page.getByRole('button', { name: /Comincia/ }).click();
  }
  await expect(page.locator('#user-btn')).toBeVisible();
}

/** Solo in locale: azzera i link già mandati a un indirizzo, per non toccare il limite orario (5 all'ora) fra una prova e l'altra. */
export function resetLinks(email: string) {
  psql(`DELETE FROM limbas.login_tokens WHERE "UserId" IN (SELECT "Id" FROM limbas.users WHERE "NormalizedEmail" = '${email.replace(/'/g, '')}')`);
}

/** L'amministratore invita da /amministrazione/, il curatore (già entrato) apre il link e accetta le regole. */
export async function invitaCuratore(adm: Page, cur: Page, email: string, lingua: string) {
  const since = Date.now() - 2000;
  await adm.goto('/amministrazione/');
  await adm.getByLabel('Email della persona').fill(email);
  await adm.getByLabel('Lingua').selectOption(lingua);
  await adm.getByRole('button', { name: "Manda l'invito" }).click();
  await expect(adm.locator(`#inviti [data-email="${email}"]`).first()).toBeVisible();
  await cur.goto(await linkFromMail(email, since, /https?:\/\/\S+\/invito\/\?id=\S+/));
  await expect(cur.getByRole('heading', { name: /^Ti invitano a curare/ })).toBeVisible();
  const accetta = cur.getByRole('button', { name: 'Accetto, divento curatore' });
  await expect(accetta).toBeDisabled();
  await cur.getByLabel('Ho letto e accetto le regole del curatore.').check();
  await accetta.click();
  await expect(cur.getByRole('heading', { name: 'Benvenuto fra i curatori.' })).toBeVisible();
}

/** Le pagine di /parole/ come prima dei corsi: nessuna lezione da proporre (la lettura delle lezioni risponde «non trovato»). */
export async function senzaLezioni(page: Page) {
  await page.route('**/api/v1/course/lessons*', (r) => r.fulfill({ status: 404, json: { error: 'not_found' } }));
}

/** Esce da Limbas (toglie i cookie del sito) ma resta dentro l'accesso riservato: senza il suo cookie il sito delle prove non si apre. */
export const esciDaLimbas = (context: BrowserContext) => context.clearCookies({ name: /^(?!(__Host-)?limbas_accesso$)/ });
