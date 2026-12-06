// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, type Page } from '@playwright/test';

const MAIL = process.env.LIMBAS_MAIL ?? 'http://mail.limbas.localhost';

export const uniqueEmail = (tag: string) => `${tag}.${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}@esempio.it`;

/** Legge dalla posta in uscita (mailpit) il link di accesso mandato a `email`. */
export async function linkFromMail(email: string): Promise<string> {
  for (let i = 0; i < 30; i++) {
    const res = await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent('to:' + email)}`);
    const list = (await res.json()) as { messages?: { ID: string }[] };
    if (list.messages?.length) {
      const msg = (await (await fetch(`${MAIL}/api/v1/message/${list.messages[0].ID}`)).json()) as { Text: string };
      const m = msg.Text.match(/https?:\/\/\S+\/entra\/\?token=\S+/);
      if (m) return m[0];
    }
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error('Nessuna email arrivata a ' + email);
}

/** Entra come un volontario nuovo: email → link dalla posta → «Entra» → soprannome e consenso. */
export async function signUp(page: Page, tag: string, opts: { nickname?: string; showName?: boolean } = {}) {
  const email = uniqueEmail(tag);
  await page.goto('/traduci/');
  await page.getByRole('link', { name: /Inizia/ }).click();
  await expect(page).toHaveURL(/\/entra\//);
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
  await page.getByRole('button', { name: /Comincia a tradurre/ }).click();
  await expect(page).toHaveURL(/\/traduci\/frase\//);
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
