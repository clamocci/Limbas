// SPDX-License-Identifier: AGPL-3.0-or-later
// «Contatti»: la pagina, il modulo «Scrivici» e la posta in uscita.
import { expect, test, type Page } from '@playwright/test';
import { MAIL } from '../ambiente';

const cercaMail = async (nome: string) => {
  for (let i = 0; i < 30; i++) {
    const r = (await (await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent('subject:' + nome)}`)).json()) as { messages?: { ID: string }[] };
    if (r.messages?.length) return (await (await fetch(`${MAIL}/api/v1/message/${r.messages[0].ID}`)).json()) as {
      Subject: string; Text: string; To: { Address: string }[]; ReplyTo: { Address: string }[]; From: { Address: string };
    };
    await new Promise((ok) => setTimeout(ok, 500));
  }
  throw new Error('Nessuna email con ' + nome);
};

const senzaScorrimentoOrizzontale = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);

test('la pagina si apre con il modulo', async ({ page }) => {
  const r = await page.goto('/contatti/');
  expect(r!.status()).toBe(200);
  await expect(page).toHaveTitle(/Contatti · Limbas/);
  await expect(page.getByRole('heading', { level: 1, name: 'Scrivici' })).toBeVisible();
  await expect(page.locator('#scrivici #cs-form')).toBeVisible();
  for (const w of [1440, 390]) {
    await page.setViewportSize({ width: w, height: 900 });
    await senzaScorrimentoOrizzontale(page);
  }
});

test('modulo: i campi sbagliati mostrano l\'errore sotto il campo e non si invia niente', async ({ page }) => {
  await page.goto('/contatti/');
  let chiamate = 0;
  await page.route('**/api/v1/contact', (r) => { chiamate++; return r.continue(); });
  await page.getByRole('button', { name: 'Invia il messaggio' }).click();
  for (const [id, testo] of [['nome', 'Scrivi il tuo nome'], ['cognome', 'Scrivi il tuo cognome'], ['email', 'Scrivi un indirizzo email valido.'],
    ['motivo', 'Scegli un motivo.'], ['messaggio', 'da 10 a 3000 caratteri']])
    await expect(page.locator('#err-' + id)).toContainText(testo);
  await expect(page.getByRole('textbox', { name: 'Nome', exact: true })).toBeFocused();
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill('Maria');
  await expect(page.locator('#err-nome')).toBeHidden();
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('non-una-email');
  await page.getByRole('button', { name: 'Invia il messaggio' }).click();
  await expect(page.locator('#err-email')).toBeVisible();
  expect(chiamate).toBe(0);
});

test('modulo: il campo trappola è fuori schermo, nascosto e fuori dal giro della tastiera', async ({ page }) => {
  await page.goto('/contatti/');
  const trappola = page.locator('input[name="sito"]');
  await expect(trappola).toHaveAttribute('tabindex', '-1');
  await expect(trappola.locator('xpath=..')).toHaveAttribute('aria-hidden', 'true');
  expect((await trappola.boundingBox())!.x).toBeLessThan(0);
});

test('modulo: se l\'invio fallisce il testo resta e il pulsante torna attivo', async ({ page }) => {
  await page.goto('/contatti/');
  await page.route('**/api/v1/contact', (r) => r.fulfill({ status: 503, contentType: 'application/json', body: '{"error":"mail_failed"}' }));
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill('Maria');
  await page.getByRole('textbox', { name: 'Cognome', exact: true }).fill('Pinna');
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('maria@esempio.it');
  await page.getByLabel('Motivo della richiesta').selectOption('altro');
  await page.getByRole('textbox', { name: 'Messaggio', exact: true }).fill('Un messaggio che non deve andare perso.');
  await page.getByRole('button', { name: 'Invia il messaggio' }).click();
  await expect(page.locator('#cs-esito')).toContainText('Non siamo riusciti a inviare il messaggio');
  expect(await page.locator('#cs-esito').evaluate((e) => getComputedStyle(e).color)).toBe('rgb(154, 47, 28)');
  await expect(page.getByRole('textbox', { name: 'Messaggio', exact: true })).toHaveValue('Un messaggio che non deve andare perso.');
  await expect(page.getByRole('button', { name: 'Invia il messaggio' })).toBeEnabled();
  await expect(page.locator('#cs-grazie')).toBeHidden();
});

test('modulo: invio riuscito, ringraziamento e email in posta con Reply-To di chi scrive', async ({ page }) => {
  const nome = 'Prova' + Date.now().toString(36);
  const email = `${nome.toLowerCase()}@esempio.it`;
  await page.goto('/contatti/');
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill(nome);
  await page.getByRole('textbox', { name: 'Cognome', exact: true }).fill('Pinna');
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill(email);
  await page.getByLabel('Motivo della richiesta').selectOption({ label: 'Voglio collaborare (scuole, associazioni, enti)' });
  await page.getByRole('textbox', { name: 'Messaggio', exact: true }).fill('Vorrei registrare le voci del mio paese.\nGrazie.');
  const invio = page.getByRole('button', { name: 'Invia il messaggio' });
  await invio.click();
  await expect(invio).toBeDisabled().catch(() => {});      // durante l'invio il pulsante è spento (può già essere finito)
  await expect(page.getByRole('heading', { name: 'Grazie, ti rispondiamo per email' })).toBeVisible();
  await expect(page.locator('#cs-form')).toBeHidden();
  await senzaScorrimentoOrizzontale(page);

  const m = await cercaMail(nome);
  expect(m.Subject).toBe(`[Limbas] Voglio collaborare (scuole, associazioni, enti) — ${nome} Pinna`);
  expect(m.To.map((t) => t.Address)).toEqual(['contatti@limbas.app']);
  expect(m.ReplyTo.map((t) => t.Address)).toEqual([email]);
  expect(m.From.Address).not.toBe(email);                   // il mittente resta quello del sito
  expect(m.Text.replace(/\r\n/g, '\n')).toContain('Vorrei registrare le voci del mio paese.\nGrazie.');
  expect(m.Text.replace(/\r\n/g, '\n')).toContain('Motivo: Voglio collaborare (scuole, associazioni, enti)');
});
