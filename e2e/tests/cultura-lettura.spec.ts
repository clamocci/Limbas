// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type Page } from '@playwright/test';
import { ADMIN, BASE } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';

// Una poesia con il paese dell'autore cercato fra i comuni, le «Note» e la registrazione di chi la legge, sul SERVER VERO.
// Il microfono è quello finto di Chromium; dati inventati [ESEMPIO]; la poesia si toglie alla fine. Serve Voices__Publish=true.
test.use({ launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] }, permissions: ['microphone'] });

const scegli = (page: Page, nome: string) => page.locator('label.chip', { hasText: nome }).click();
const senzaScorrimento = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

test('poesia con paese dell\'autore, note e lettura: modulo, modifica, revisione, pagina pubblica, rimozione', async ({ browser }) => {
  test.setTimeout(240_000);
  const opt = test.info().project.use;
  const tag = Date.now().toString(36).slice(-5) + Math.random().toString(36).slice(2, 5);
  const titolo = `[ESEMPIO] Sa boghe ${tag}`;
  const note = `[ESEMPIO] «Boghe» è la voce.\nLa diceva una nonna ${tag}.`;

  const anna = await (await browser.newContext(opt)).newPage();
  await signUp(anna, 'lt', { nickname: `Anna ${tag}` });
  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const curEmail = uniqueEmail('curlt');
  const cur = await (await browser.newContext(opt)).newPage();
  await signIn(cur, curEmail, `Bruno ${tag}`);
  await invitaCuratore(adm, cur, curEmail, 'nuorese');

  // ---- 1. il modulo ----------------------------------------------------------------------------------------------------------------
  await anna.goto('/cultura/aggiungi/poesia/');
  await expect(anna.locator('#modulo')).toBeVisible();
  await anna.getByLabel('Titolo').fill(titolo);
  await scegli(anna, 'Sardo nuorese');
  await anna.getByLabel('La poesia', { exact: true }).fill('Sa boghe de domo');
  await anna.getByLabel('In italiano').fill('La voce di casa');
  await anna.getByLabel('Note').fill(note);
  await anna.getByLabel('Nome e cognome').fill(`[ESEMPIO] Autore ${tag}`);
  // il paese dell'autore: fuori dalla Sardegna si scrive e resta com'è…
  const paese = anna.getByRole('combobox', { name: 'Paese', exact: true }).last();
  await expect(paese).toHaveAttribute('id', 'autore-paese');
  await paese.fill('Genova');
  await anna.getByLabel('Nato nel').fill('1921');
  await expect(paese).toHaveValue('Genova');
  // …e un comune si cerca e si sceglie dall'elenco, con la tastiera
  await paese.fill('Oran');
  await expect(anna.locator('#lista-paese-autore')).toBeVisible();
  await paese.press('ArrowDown');
  await paese.press('Enter');
  await expect(paese).toHaveValue('Orani');
  await expect(anna.locator('#lista-paese-autore')).toBeHidden();
  await anna.getByLabel('Morto nel').fill('1990');
  await anna.getByLabel('Sono un suo erede').check();
  await scegli(anna, 'Natura');
  await anna.getByLabel('Un quaderno o un manoscritto di famiglia').check();
  await anna.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await anna.getByLabel('Il nome dell\'autore compare con la poesia').check();

  await anna.getByRole('button', { name: 'Registra la lettura' }).click();
  await anna.getByRole('button', { name: 'Registra', exact: true }).click();
  await expect(anna.getByText('Sto registrando…')).toBeVisible();
  await anna.waitForTimeout(1500);
  await anna.getByRole('button', { name: 'Ferma' }).click();
  await expect(anna.getByText('Riascolta prima di mandarla')).toBeVisible();
  await senzaScorrimento(anna);
  // senza la spunta non si manda
  await anna.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(anna.getByText('Senza questa spunta la registrazione non si può mandare.')).toBeVisible();
  await anna.getByLabel('Ho almeno 18 anni.').check();
  await anna.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(anna).toHaveURL(/\/traduci\/contributi\/\?mandata=cultura$/);
  const id = (((await (await anna.request.get('/api/v1/me/culture')).json()) as { items: { id: string; title: string }[] }).items).find((c) => c.title === titolo)!.id;

  // ---- 2. in modifica si ritrovano note e registrazione --------------------------------------------------------------------------------
  await anna.locator('#righe-cultura .riga', { hasText: titolo }).getByRole('link', { name: 'Modifica' }).click();
  await expect(anna.getByLabel('Note')).toHaveValue(note);
  await expect(anna.locator('#lettura-mia').getByRole('button', { name: /Ascolta la lettura/ })).toBeVisible();

  // ---- 3. il curatore legge le note, ascolta e decide -----------------------------------------------------------------------------------
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await cur.locator('#coda li', { hasText: titolo }).locator('a').click();
  await expect(cur.locator('.rc-dati')).toContainText('La diceva una nonna');
  const lettura = cur.getByRole('group', { name: 'La registrazione' });
  const audio = cur.waitForResponse((r) => /\/api\/v1\/culture\/readings\/.+\/audio$/.test(r.url()));
  await lettura.getByRole('button', { name: /Ascolta la lettura/ }).click();
  expect([200, 206]).toContain((await audio).status());
  await cur.getByRole('button', { name: 'Approva', exact: true }).click();
  await expect(cur.getByText('Ascolta la registrazione e scegli se pubblicarla.')).toBeVisible();
  await cur.getByLabel('Va bene: pubblicala con la poesia').check();
  await senzaScorrimento(cur);
  await cur.getByRole('button', { name: 'Approva', exact: true }).click();
  await expect(cur.locator('#fatto')).toContainText('Pubblicato');

  try {
    // ---- 4. la pagina pubblica: note e lettura, anche per chi non ha un account --------------------------------------------------------
    const anonimo = await (await browser.newContext(opt)).newPage();
    await anonimo.goto('/cultura/pezzo/?id=' + id);
    await expect(anonimo.locator('.dati')).toContainText('La diceva una nonna');
    await expect(anonimo.locator('.cu-autore')).toContainText('Orani');
    const pubblico = anonimo.waitForResponse((r) => /\/api\/v1\/culture\/readings\/.+\/audio$/.test(r.url()));
    await anonimo.getByRole('button', { name: /Ascolta la lettura/ }).click();
    expect([200, 206]).toContain((await pubblico).status());
    await senzaScorrimento(anonimo);
    await anonimo.context().close();

    // ---- 5. chi amministra la trova fra le voci e la toglie, con un motivo ----------------------------------------------------------------
    await adm.goto('/amministrazione/?scheda=voci');
    await adm.getByLabel('Cerca fra le voci').fill(tag);
    await adm.getByRole('button', { name: 'Cerca' }).click();
    await adm.getByRole('button', { name: `Togli la lettura di «${titolo}»` }).click();
    await adm.locator('#voci').getByLabel('Motivo (resta nel registro)').fill('[ESEMPIO] Lo chiede chi legge.');
    await adm.locator('#voci').getByRole('button', { name: 'Togli', exact: true }).click();
    await expect(adm.locator('#voci')).not.toContainText(titolo);
    await anna.goto('/cultura/pezzo/?id=' + id);
    await expect(anna.locator('#titolo')).toHaveText(titolo);
    await expect(anna.getByRole('button', { name: /Ascolta la lettura/ })).toHaveCount(0);
  } finally {
    const t = await cur.request.post(`/api/v1/review/culture/${id}/remove`, { data: { reason: 'Prova finita: si toglie il contributo inventato.' }, headers: { Origin: BASE } });
    expect(t.status()).toBe(204);
  }
});
