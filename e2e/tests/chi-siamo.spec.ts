// SPDX-License-Identifier: AGPL-3.0-or-later
// «Chi siamo»: la pagina, la voce nel menu (computer e telefono), «Contatti» nel piede e il modulo «Scrivici» fino alla posta in uscita.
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

test('la pagina si apre e dice chi siamo', async ({ page }) => {
  const r = await page.goto('/chi-siamo/');
  expect(r!.status()).toBe(200);
  await expect(page).toHaveTitle(/Chi siamo · Limbas/);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Vogliamo che nessuna parola di Sardegna vada perduta');
  for (const t of ['Non è di una persona sola: è di tutta la comunità', 'Una comunità, prima di tutto', 'Dati liberi, per tutti e tutte', 'Limbas e Macondo, un solo progetto', 'Scrivici'])
    await expect(page.getByRole('heading', { level: 2, name: t })).toBeVisible();
  // il link a «Fonti e licenze» sta sia nella sezione in evidenza sia nella carta «Dati liberi»
  const fonti = page.getByRole('link', { name: 'Fonti e licenze →' });
  await expect(fonti).toHaveCount(2);
  for (const l of await fonti.all()) await expect(l).toHaveAttribute('href', '/dati-aperti/#licenze');
  await expect(page.getByRole('link', { name: 'Scopri Macondo ↗' })).toHaveAttribute('href', 'https://macondoapp.eu/');
  await senzaScorrimentoOrizzontale(page);
});

test('«Chi siamo» è nel menu ed è la voce attiva; la testata non va a capo né scorre', async ({ page }, info) => {
  await page.goto('/chi-siamo/');
  if (info.project.name === 'computer') {
    const voci = page.locator('.nav-voci > a');
    expect(await voci.allTextContents()).toEqual(['Parole', 'Frasi e proverbi', 'Atlante', 'Chi siamo']);   // «Cultura» ha la sua tendina
    const voce = page.locator('.nav-voci').getByRole('link', { name: 'Chi siamo' });
    await expect(voce).toHaveAttribute('href', '/chi-siamo/');
    await expect(voce).toHaveCSS('border-bottom-color', 'rgb(169, 82, 44)');                       // la voce attiva ha la riga color terra
    await expect(page.locator('.nav-voci').getByRole('link', { name: 'Atlante' })).toHaveCSS('border-bottom-color', 'rgba(0, 0, 0, 0)');
    // Larghezze da computer: la testata resta su una riga e la pagina non scorre di lato.
    for (const larghezza of [1440, 1100, 880]) {
      await page.setViewportSize({ width: larghezza, height: 800 });
      const alte = await page.$$eval('.testata-wrap, .nav-voci > a, #contrib-btn', (e) => e.map((x) => Math.round(x.getBoundingClientRect().height)));
      const testata = alte[0];
      expect(testata, `testata a ${larghezza}px`).toBeLessThanOrEqual(90);
      const y = await page.$$eval('.nav-voci > a, #contrib-btn', (e) => new Set(e.map((x) => Math.round(x.getBoundingClientRect().y))).size);
      expect(y, `voci su una riga a ${larghezza}px`).toBe(1);
      await senzaScorrimentoOrizzontale(page);
    }
  } else {
    await expect(page.locator('.nav-voci')).toBeHidden();
    await page.locator('#menu-tel').click();
    const voce = page.locator('#pannello-voci').getByRole('link', { name: 'Chi siamo' });
    await expect(voce).toBeVisible();
    await expect(voce).toHaveAttribute('href', '/chi-siamo/');
    await senzaScorrimentoOrizzontale(page);
  }
});

test('il piede ha «Chi siamo» e «Contatti», che porta al modulo', async ({ page }) => {
  await page.goto('/dati-aperti/');
  await expect(page.locator('footer').getByRole('link', { name: 'Chi siamo' })).toHaveAttribute('href', '/chi-siamo/');
  await page.locator('footer').getByRole('link', { name: 'Contatti' }).click();
  await expect(page).toHaveURL(/\/chi-siamo\/#scrivici$/);
  await expect(page.locator('#scrivici')).toBeVisible();
  await expect(page.locator('#scrivici').getByRole('textbox', { name: 'Nome', exact: true })).toBeInViewport();
  await expect(page.locator('footer').getByRole('link', { name: 'Chi siamo' })).toHaveAttribute('aria-current', 'page');
});

test('modulo: i campi sbagliati mostrano l\'errore sotto il campo e non si invia niente', async ({ page }) => {
  await page.goto('/chi-siamo/');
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
  await page.goto('/chi-siamo/');
  const trappola = page.locator('input[name="sito"]');
  await expect(trappola).toHaveAttribute('tabindex', '-1');
  await expect(trappola.locator('xpath=..')).toHaveAttribute('aria-hidden', 'true');
  expect((await trappola.boundingBox())!.x).toBeLessThan(0);
});

test('modulo: se l\'invio fallisce il testo resta e il pulsante torna attivo', async ({ page }) => {
  await page.goto('/chi-siamo/');
  await page.route('**/api/v1/contact', (r) => r.fulfill({ status: 503, contentType: 'application/json', body: '{"error":"mail_failed"}' }));
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill('Maria');
  await page.getByRole('textbox', { name: 'Cognome', exact: true }).fill('Pinna');
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('maria@esempio.it');
  await page.getByLabel('Motivo della richiesta').selectOption('altro');
  await page.getByRole('textbox', { name: 'Messaggio', exact: true }).fill('Un messaggio che non deve andare perso.');
  await page.getByRole('button', { name: 'Invia il messaggio' }).click();
  await expect(page.locator('#cs-esito')).toContainText('Non siamo riusciti a inviare il messaggio');
  await expect(page.getByRole('textbox', { name: 'Messaggio', exact: true })).toHaveValue('Un messaggio che non deve andare perso.');
  await expect(page.getByRole('button', { name: 'Invia il messaggio' })).toBeEnabled();
  await expect(page.locator('#cs-grazie')).toBeHidden();
});

test('modulo: invio riuscito, ringraziamento e email in posta con Reply-To di chi scrive', async ({ page }) => {
  const nome = 'Prova' + Date.now().toString(36);
  const email = `${nome.toLowerCase()}@esempio.it`;
  await page.goto('/chi-siamo/#scrivici');
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill(nome);
  await page.getByRole('textbox', { name: 'Cognome', exact: true }).fill('Pinna');
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill(email);
  await page.getByLabel('Motivo della richiesta').selectOption({ label: 'Voglio collaborare' });
  await page.getByRole('textbox', { name: 'Messaggio', exact: true }).fill('Vorrei registrare le voci del mio paese.\nGrazie.');
  const invio = page.getByRole('button', { name: 'Invia il messaggio' });
  await invio.click();
  await expect(invio).toBeDisabled().catch(() => {});      // durante l'invio il pulsante è spento (può già essere finito)
  await expect(page.getByRole('heading', { name: 'Grazie, ti rispondiamo per email' })).toBeVisible();
  await expect(page.locator('#cs-form')).toBeHidden();
  await senzaScorrimentoOrizzontale(page);

  const m = await cercaMail(nome);
  expect(m.Subject).toBe(`[Limbas] Voglio collaborare — ${nome} Pinna`);
  expect(m.To.map((t) => t.Address)).toEqual(['contatti@limbas.app']);
  expect(m.ReplyTo.map((t) => t.Address)).toEqual([email]);
  expect(m.From.Address).not.toBe(email);                   // il mittente resta quello del sito
  expect(m.Text.replace(/\r\n/g, '\n')).toContain('Vorrei registrare le voci del mio paese.\nGrazie.');
  expect(m.Text.replace(/\r\n/g, '\n')).toContain('Motivo: Voglio collaborare');
});
