// SPDX-License-Identifier: AGPL-3.0-or-later
import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { ADMIN, psql } from '../ambiente';
import { signIn, signUp } from '../helpers';

// Sul server vero: le segnalazioni di Cultura arrivano in revisione (anche all'amministratore che non cura quella lingua),
// il numero sulla voce «Revisione», e «Togli la parola» (motivo e conferma; un nuovo caricamento dell'elenco non la riporta).

const ARCHIVIO = '00000000-0000-0000-0000-00000000a002';

/** La voce «Revisione» del menu, da computer e da telefono. */
async function voceRevisione(page: Page, telefono: boolean) {
  if (!telefono) return page.locator('.nav-voci a[data-extra]');
  await page.locator('#menu-tel').click();
  return page.locator('#pannello-voci a[href^="/revisione/"]');
}

test('la segnalazione di una poesia compare in revisione, conta nel numero su «Revisione» e si chiude', async ({ browser }, info) => {
  test.setTimeout(150_000);
  const opt = info.project.use;
  const telefono = info.project.name === 'telefono';
  const nota = `[ESEMPIO] refuso ${Date.now().toString(36)}${info.project.name}`;

  const anna = await (await browser.newContext(opt)).newPage();
  await signUp(anna, 'seg');
  const elenco = (await (await anna.request.get('/api/v1/culture/items?section=poesie')).json()) as { items: { id: string; title: string }[] };
  const poesia = elenco.items[0];
  const lingua = ((await (await anna.request.get(`/api/v1/culture/${poesia.id}`)).json()) as { language: { code: string } }).language.code;

  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const totale = async () => ((await (await adm.request.get('/api/v1/review/count')).json()) as { total: number }).total;
  const prima = await totale();

  // il bottone c'è anche sui pezzi importati
  await anna.goto(`/cultura/pezzo/?id=${poesia.id}`);
  await anna.getByRole('button', { name: 'Segnala un problema' }).click();
  await anna.getByLabel('C\'è un errore nel testo o nella traduzione').check();
  await anna.locator('.segnala-nota textarea').fill(nota);
  await anna.getByRole('button', { name: 'Manda la segnalazione' }).click();
  await expect.poll(totale).toBe(prima + 1);
  await expect(anna.getByRole('button', { name: 'Togli dal sito' })).toHaveCount(0);   // chi non cura non toglie

  await adm.goto(`/revisione/?lingua=${lingua}&vista=segnalazioni`);
  const riga = adm.locator('#sg-cultura li', { hasText: nota });
  await expect(riga).toContainText(poesia.title);
  await expect(riga.getByRole('button', { name: 'Togli dal sito…' })).toBeVisible();
  await adm.goto('/');
  await expect(await voceRevisione(adm, telefono)).toContainText(String(prima + 1));

  await adm.goto(`/revisione/?lingua=${lingua}&vista=segnalazioni`);
  await adm.locator('#sg-cultura li', { hasText: nota }).getByRole('button', { name: 'Lascia com\'è' }).click();
  await expect(adm.locator('#sg-cultura li', { hasText: nota })).toHaveCount(0);
  await expect.poll(totale).toBe(prima);

  await anna.context().close();
  await adm.context().close();
});

test('la segnalazione di una poesia si corregge dalla revisione: il testo cambia sul sito e la segnalazione si chiude', async ({ browser }, info) => {
  test.setTimeout(150_000);
  const opt = info.project.use;
  const nota = `[ESEMPIO] traduzione ${Date.now().toString(36)}${info.project.name}`;
  const riga = `[ESEMPIO] riga corretta ${info.project.name}`;

  const anna = await (await browser.newContext(opt)).newPage();
  await signUp(anna, 'cor');
  const elenco = (await (await anna.request.get('/api/v1/culture/items?section=poesie')).json()) as { items: { id: string }[] };
  const id = elenco.items[info.project.name === 'telefono' ? 1 : 0].id;
  const pezzo = (await (await anna.request.get(`/api/v1/culture/${id}`)).json()) as { language: { code: string }; verses: { translation: string }[] };
  const cu = await (await browser.newContext(opt)).newPage();
  const { email } = await signUp(cu, 'cura');
  psql(`insert into limbas.curators ("UserId","LanguageCode") select "Id", '${pezzo.language.code}' from limbas.users where "NormalizedEmail"='${email.toLowerCase()}'`);

  await anna.goto(`/cultura/pezzo/?id=${id}`);
  await anna.getByRole('button', { name: 'Segnala un problema' }).click();
  await anna.getByLabel('C\'è un errore nel testo o nella traduzione').check();
  await anna.locator('.segnala-nota textarea').fill(nota);
  await anna.getByRole('button', { name: 'Manda la segnalazione' }).click();

  await cu.goto(`/revisione/?lingua=${pezzo.language.code}&vista=segnalazioni`);
  const scheda = cu.locator('#sg-cultura li', { hasText: nota });
  await expect(scheda).toContainText('Errore nel testo o nella traduzione');
  await scheda.getByRole('button', { name: /^Correggi…/ }).click();
  const salva = scheda.getByRole('button', { name: 'Salva le correzioni' });
  await expect(salva).toBeDisabled();
  await scheda.getByLabel('In italiano, riga 1', { exact: true }).fill(riga);
  await expect(scheda).toContainText(`Cambiato · era «${pezzo.verses[0].translation}»`);
  expect(await cu.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  await cu.screenshot({ path: info.outputPath('correggi.png'), fullPage: true });
  await salva.click();
  await expect(cu.locator('#sg-cultura li', { hasText: nota })).toHaveCount(0);
  // un visitatore nuovo: chi aveva appena letto la pagina ce l'ha ancora nella cache del browser
  const nuovo = await (await browser.newContext(opt)).newPage();
  await nuovo.goto(`/cultura/pezzo/?id=${id}`);
  await expect(nuovo.locator('main')).toContainText(riga);
  await nuovo.context().close();

  await anna.context().close();
  await cu.context().close();
});

test('chi amministra toglie una parola dalla sua pagina: serve il motivo, e ricaricando l\'elenco non torna', async ({ page }) => {
  test.setTimeout(150_000);
  // una parola dell'elenco senza proposte e con un significato solo, fra quelle che nessuna altra prova cerca; alla fine si rimette
  const [id, parola, priorita] = psql(`SELECT u."Id", u."Text", u."Priority" FROM limbas.units u
    WHERE u."ProjectId" = '${ARCHIVIO}' AND u."Active" AND NOT u."AddedByPeople" AND u."Text" ~ '^[a-z]{6,}$'
      AND NOT EXISTS (SELECT 1 FROM limbas.proposals p WHERE p."UnitId" = u."Id")
      AND (SELECT count(*) FROM limbas.units x WHERE x."ProjectId" = u."ProjectId" AND x."Text" = u."Text") = 1
    ORDER BY u."Priority", u."Text" DESC LIMIT 1`).split('|');
  const stato = () => psql(`SELECT "Active" FROM limbas.units WHERE "Id" = '${id}'`);
  try {
    await signIn(page, ADMIN, 'Admin E2E');
    await page.goto(`/parola/?p=${encodeURIComponent(parola)}`);
    await page.getByRole('button', { name: 'Togli la parola' }).click();
    const si = page.getByRole('button', { name: 'Togli', exact: true });
    await expect(si).toBeDisabled();
    await page.getByRole('button', { name: 'Annulla' }).click();
    expect(stato()).toBe('t');

    await page.getByRole('button', { name: 'Togli la parola' }).click();
    await page.getByLabel('Perché la togli (resta nel registro)').fill('[ESEMPIO] parola di prova');
    await si.click();
    await expect(page).toHaveURL(/\/archivio\/$/);
    expect(stato()).toBe('f');

    execFileSync('make', ['-C', join(__dirname, '..', '..'), 'parole', 'AMBIENTE=prove'], { stdio: 'ignore' });
    expect(stato()).toBe('f');
  } finally {
    psql(`UPDATE limbas.units SET "Active" = true, "AddedByPeople" = false, "Priority" = ${Number(priorita)} WHERE "Id" = '${id}'`);
  }
});
