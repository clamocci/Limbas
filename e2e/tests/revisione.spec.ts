// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';
import { goToPhraseWithPlaceholder, signIn, signUp, uniqueEmail, invitaCuratore } from '../helpers';
import { ADMIN, BASE as API } from '../ambiente';


async function propose(page: import('@playwright/test').Page, tag: string) {
  await goToPhraseWithPlaceholder(page);
  const chips = await page.locator('#frase .sp').allInnerTexts();
  const text = `[ESEMPIO] ${chips.join(' ')} ${tag}`;
  await page.getByLabel(/Come lo diresti/).fill(text);
  await page.getByRole('button', { name: /Invia/ }).click();
  await expect(page.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();
  return text;
}

// Il catalogo si confronta come testo JSON: virgolette e barre della frase vanno scritte come ci stanno dentro.
const nelJson = (t: string) => JSON.stringify(t).slice(1, -1);

test('giro completo: carica, propone, il curatore approva e la frase è nel catalogo; rifiuto con motivo; annulla', async ({ browser }) => {
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);   // diverso a ogni prova e in ogni progetto
  const opt = test.info().project.use;
  // ---- un volontario propone due frasi ------------------------------------------------------
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'v');
  const prima = await propose(v, `${run}-ok`);
  await v.getByRole('button', { name: /Prossima frase/ }).click();
  const seconda = await propose(v, `${run}-no`);

  // ---- l'amministratore nomina un curatore --------------------------------------------------
  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const curEmail = uniqueEmail('cur');
  const cur = await (await browser.newContext(opt)).newPage();
  await signIn(cur, curEmail, 'Curatore E2E');
  await invitaCuratore(adm, cur, curEmail, 'sdc');
  await adm.reload();
  await expect(adm.locator('#curatori')).toContainText('Curatore E2E');

  // ---- il curatore approva la prima ---------------------------------------------------------
  await cur.goto(`/revisione/?lingua=sdc&q=${run}-ok`);
  // la frase può avere anche proposte vecchie di prove precedenti: si sceglie quella di questa prova
  await cur.locator('.scelta', { hasText: `${run}-ok` }).click();
  await cur.getByRole('button', { name: /^Approva/ }).first().click();
  await expect(cur.locator('#fatto')).toBeVisible();
  await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();

  // la frase è nel catalogo che scarica Macondo
  const cat = await (await fetch(`${API}/api/v1/catalogs/macondo/sdc/latest`)).json();
  expect(Object.values(cat.entries).map((e: any) => Object.values(e)).flat()).toContain(prima);

  // «Annulla»: la frase torna in coda e esce dal catalogo
  await cur.getByRole('button', { name: 'Annulla', exact: true }).click();
  await expect(cur.locator('.scelta', { hasText: `${run}-ok` })).toHaveCount(1);
  await expect.poll(async () => JSON.stringify(await (await fetch(`${API}/api/v1/catalogs/macondo/sdc/latest`)).json())).not.toContain(nelJson(prima));

  // correzione + «Annulla»: toglie la correzione dal catalogo (si annulla la proposta nuova, non l'originale)
  await cur.goto(`/revisione/?lingua=sdc&q=${run}-ok`);
  await cur.locator('.scelta', { hasText: `${run}-ok` }).click();
  await cur.getByRole('button', { name: /^Correggi/ }).first().click();
  await cur.locator('#correzione').fill(`${prima} corretta`);
  await cur.locator('#ok-corr').click();
  await expect(cur.locator('#fatto')).toBeVisible();
  await expect.poll(async () => JSON.stringify(await (await fetch(`${API}/api/v1/catalogs/macondo/sdc/latest`)).json())).toContain(nelJson(`${prima} corretta`));
  await cur.getByRole('button', { name: 'Annulla', exact: true }).click();
  await expect.poll(async () => JSON.stringify(await (await fetch(`${API}/api/v1/catalogs/macondo/sdc/latest`)).json())).not.toContain(nelJson(`${prima} corretta`));

  // ---- rifiuta la seconda con un motivo, che il volontario poi legge ------------------------
  await cur.goto(`/revisione/?lingua=sdc&q=${run}-no`);
  await cur.locator('.scelta', { hasText: `${run}-no` }).click();
  await cur.getByRole('button', { name: /^Rifiuta/ }).first().click();
  await expect(cur.locator('#ok-rif')).toBeDisabled();
  await cur.getByRole('button', { name: 'Grafia' }).click();
  await cur.locator('#ok-rif').click();
  await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();

  // ---- il curatore lascia il ruolo dal profilo, e lo staff lo legge nel registro -------------
  await cur.goto('/profilo/');
  await cur.getByRole('button', { name: 'Lascia il ruolo di curatore del sassarese' }).click();
  await cur.getByRole('button', { name: 'Lascia', exact: true }).click();
  await expect(cur.getByRole('button', { name: /Lascia il ruolo/ })).toHaveCount(0);
  await adm.goto('/amministrazione/?scheda=registro');
  await adm.getByRole('button', { name: 'Curatori', exact: true }).click();
  await expect(adm.locator('#registro')).toContainText('Ha lasciato il ruolo di curatore del Sassarese');
  await expect(adm.locator('#registro')).toContainText("Ha accettato l'invito: curatore del Sassarese");

  await v.goto('/traduci/contributi/');
  await expect(v.getByText(seconda)).toBeVisible();
  await expect(v.getByText('Non accettata')).toBeVisible();
  await expect(v.getByText(/Il curatore dice/)).toBeVisible();
});

test('chi non è curatore non vede la revisione', async ({ browser }) => {
  const v = await (await browser.newContext(test.info().project.use)).newPage();
  await signUp(v, 'nc');
  await v.goto('/revisione/?lingua=sdc');
  await expect(v.locator('#errore')).toContainText('curatori');
  await expect(v.locator('.scelta')).toHaveCount(0);
});
