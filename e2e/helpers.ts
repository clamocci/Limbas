// SPDX-License-Identifier: AGPL-3.0-or-later
import { execFileSync } from 'node:child_process';
import { expect, type Page } from '@playwright/test';

const MAIL = process.env.LIMBAS_MAIL ?? 'http://mail.limbas.localhost';

export const uniqueEmail = (tag: string) => `${tag}.${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}@esempio.it`;

/** Legge dalla posta in uscita (mailpit) il link mandato a `email` (di accesso, se non si dice altro). */
export async function linkFromMail(email: string, since = 0, link = /https?:\/\/\S+\/entra\/\?token=\S+/): Promise<string> {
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

/** Entra come un volontario nuovo: email → link dalla posta → «Entra» → soprannome e consenso. */
export async function signUp(page: Page, tag: string, opts: { nickname?: string; showName?: boolean } = {}) {
  const email = uniqueEmail(tag);
  // il giro intero di Macondo (senza categoria): le pagine di Traduci hanno ora più «Inizia», una per categoria
  await page.goto('/entra/?next=' + encodeURIComponent('/traduci/frase/?lingua=sdc'));
  await page.getByLabel('La tua email').fill(email);
  await page.getByRole('button', { name: /Mandami il link/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();

  const link = await linkFromMail(email);
  await page.goto(link);
  await expect(page.getByRole('heading', { name: 'Eccoti!' })).toBeVisible();
  await page.getByRole('button', { name: /^Entra/ }).click();

  await expect(page.getByRole('heading', { name: 'Come vuoi farti chiamare?' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Soprannome' }).fill(opts.nickname ?? `E2E ${tag} ${Date.now().toString(36).slice(-4)}`);
  if (opts.showName === false) await page.getByLabel(/Mostra il mio soprannome/).uncheck();
  await page.getByLabel(/Ho almeno 14 anni/).check();
  await page.getByRole('button', { name: /Comincia/ }).click();
  // il link dell'email porta con sé la pagina di partenza: dopo il profilo si torna lì
  await expect(page).toHaveURL(/\/traduci\/frase\/\?lingua=sdc$/);
  return { email };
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

/** Entra con un indirizzo già noto al sito (admin, curatore). Se manca il profilo lo compila. */
export async function signIn(page: Page, email: string, nickname = 'E2E ' + Math.random().toString(36).slice(2, 6)) {
  resetLinks(email);
  const since = Date.now() - 2000;
  await page.goto('/entra/');
  await page.getByLabel('La tua email').fill(email);
  await page.getByRole('button', { name: /Mandami il link/ }).click();
  await expect(page.getByRole('heading', { name: 'Controlla la posta' })).toBeVisible();
  await page.goto(await linkFromMail(email, since));
  await expect(page.getByRole('heading', { name: 'Eccoti!' })).toBeVisible();
  await page.getByRole('button', { name: /^Entra/ }).click();
  const profilo = page.getByRole('heading', { name: 'Come vuoi farti chiamare?' });
  const nuovo = await Promise.race([
    profilo.waitFor({ timeout: 10000 }).then(() => true),
    page.waitForURL((u) => !u.pathname.startsWith('/entra'), { timeout: 10000 }).then(() => false),
  ]);
  if (nuovo) {
    await page.getByRole('textbox', { name: 'Soprannome' }).fill(nickname);
    await page.getByLabel(/Ho almeno 14 anni/).check();
    await page.getByRole('button', { name: /Comincia/ }).click();
  }
  await expect(page.locator('#user-btn')).toBeVisible();
}

/** Solo in locale: azzera i link già mandati a un indirizzo, per non toccare il limite orario (5 all'ora) fra una prova e l'altra. */
export function resetLinks(email: string) {
  execFileSync('docker', ['exec', process.env.LIMBAS_DB_CONTAINER ?? 'limbas-db', 'psql', '-U', process.env.POSTGRES_USER ?? 'limbas_api_user', '-d', process.env.POSTGRES_DB ?? 'limbas_dev', '-c',
    `DELETE FROM limbas.login_tokens WHERE "UserId" IN (SELECT "Id" FROM limbas.users WHERE "NormalizedEmail" = '${email.replace(/'/g, '')}')`], { stdio: 'ignore' });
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
