// SPDX-License-Identifier: AGPL-3.0-or-later
// «Aggiungi una parola», fino alla pagina pubblica: la parola italiana c'è già, è nuova, in italiano non c'è una parola uguale.
// Più il rifiuto, l'unione a una parola che c'è già e l'invito dalla ricerca che non trova niente.
// Le forme inventate hanno il prefisso «e2e» e il run: nessuna è una parola sarda vera.
import { expect, test, type Browser, type Page } from '@playwright/test';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';
import { ADMIN, psql } from '../ambiente';

const lettere = () => Array.from({ length: 6 }, () => 'abcdefghilmnopqrstuvz'[Math.floor(Math.random() * 21)]).join('');

async function curatore(browser: Browser, opt: object) {
  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const email = uniqueEmail('cur');
  const cur = await (await browser.newContext(opt)).newPage();
  await signIn(cur, email, 'Curatore E2E');
  await invitaCuratore(adm, cur, email, 'sdc');
  return cur;
}

async function compila(page: Page, forma: string, opts: { italiano?: string; senza?: boolean; tipo?: string; cosa?: string } = {}) {
  await page.goto('/parole/aggiungi/');
  await expect(page.locator('#modulo')).toBeVisible();
  await page.getByRole('radio', { name: 'Sassarese' }).check();
  await page.locator('#forma').fill(forma);
  if (opts.senza) await page.getByRole('radio', { name: /Non c'è una parola uguale/ }).check();
  else await page.locator('#italiano').fill(opts.italiano ?? '');
  if (opts.tipo) await page.getByRole('radio', { name: opts.tipo, exact: true }).check();
  if (opts.cosa) await page.locator('#significato').fill(opts.cosa);
}

async function approva(cur: Page, forma: string) {
  await cur.goto(`/revisione/?lingua=sdc&q=${encodeURIComponent(forma)}`);
  await cur.locator('.scelta', { hasText: forma }).click();
  await cur.getByRole('button', { name: /^Approva/ }).first().click();
  await expect(cur.locator('#fatto')).toBeVisible();
}

test('la parola italiana c\'è già: il modulo lo dice e la forma finisce su quella parola, dopo l\'approvazione', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const forma = `e2e${lettere()}dolce`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { italiano: 'zucchero' });
  await expect(v.locator('#ap-nota')).toContainText(/zucchero, .*c'è già: la tua parola si aggiunge lì/);
  await expect(v.locator('#r-tipo')).toBeHidden();      // la parola c'è: non si chiede che parola è
  await expect(v.locator('#r-cosa')).toBeHidden();
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();

  // in attesa: la vede solo chi l'ha mandata
  await v.goto('/parola/?p=zucchero');
  await expect(v.locator('#categorie')).not.toContainText(forma);
  await expect(v.getByText('In attesa di un curatore')).toBeVisible();

  const cur = await curatore(browser, opt);
  await approva(cur, forma);
  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto('/parola/?p=zucchero');
  await expect(anon.locator('#categorie')).toContainText(forma);
});

test('la parola italiana è nuova: in attesa non si trova da nessuna parte, approvata ha la sua pagina', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const forma = `e2e${run}fiore`;
  const italiana = `e2e${run}asfodelo`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { italiano: italiana });
  await expect(v.locator('#ap-nota')).toContainText('Su Limbas non c\'è ancora: la aggiungi tu.');
  await expect(v.locator('#r-tipo')).toBeVisible();
  await expect(v.locator('#cosa-facoltativo')).toBeVisible();     // qui cosa vuol dire è facoltativo
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.getByText('Scegli che parola è.')).toBeVisible();
  await v.getByRole('radio', { name: 'Nome', exact: true }).check();
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();

  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto(`/parola/?p=${italiana}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');
  await anon.goto(`/archivio/?q=${italiana}`);
  await expect(anon.locator('.arc li')).toHaveCount(0);
  expect(JSON.stringify(await (await anon.request.get(`/api/v1/archive`)).json())).not.toContain(italiana);
  expect(JSON.stringify(await (await anon.request.get(`/api/v1/search?q=${italiana}`)).json())).not.toContain(italiana);

  const cur = await curatore(browser, opt);
  await cur.goto(`/revisione/?lingua=sdc&q=${forma}`);
  await cur.locator('.scelta', { hasText: forma }).click();
  await expect(cur.locator('#sezione')).toHaveText('Parola italiana nuova');
  await expect(cur.locator('#b-sposta')).toHaveText('C\'è già: uniscila a un\'altra parola');
  await cur.getByRole('button', { name: /^Approva/ }).first().click();
  await expect(cur.locator('#fatto')).toBeVisible();

  await anon.goto(`/parola/?p=${italiana}`);
  await expect(anon.locator('#lemma')).toHaveText(italiana);
  await expect(anon.locator('#categorie')).toContainText(forma);
});

test('in italiano non c\'è una parola uguale: il significato è obbligatorio e la pagina ha la parola come titolo', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const forma = `e2e${run}cesto`;
  const cosa = `Un cesto per il ${run}pane.`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { senza: true, tipo: 'Nome' });
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.getByText(/Scrivi cosa vuol dire/)).toBeVisible();
  await expect(v.locator('#cosa-facoltativo')).toBeHidden();
  await v.locator('#significato').fill(cosa);
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();

  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto(`/parola/?s=${forma}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');

  const cur = await curatore(browser, opt);
  await cur.goto(`/revisione/?lingua=sdc&q=${forma}`);
  await cur.locator('.scelta', { hasText: forma }).click();
  await expect(cur.locator('#sezione')).toHaveText('Parola nuova · senza italiano');
  await expect(cur.locator('#detto-righe')).toContainText(cosa);
  await expect(cur.locator('#b-sposta')).toHaveText('In italiano c\'è: scegli la parola');
  await cur.getByRole('button', { name: /^Approva/ }).first().click();
  await expect(cur.locator('#fatto')).toBeVisible();

  // la pagina: la parola sarda è il titolo e sotto c'è cosa vuol dire; l'indirizzo italiano non è lo stesso
  await anon.goto(`/parola/?s=${forma}`);
  await expect(anon.locator('#lemma')).toHaveText(forma);
  await expect(anon.locator('.ap-vuol')).toHaveText(cosa);
  await expect(anon.locator('.fr-cat')).toContainText('in italiano non c\'è una parola uguale');
  await anon.goto(`/parola/?p=${forma}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');
  // si trova dalla forma e da cosa vuol dire
  await anon.goto('/');
  await anon.locator('#q').fill(`${run}pane`);
  await expect(anon.locator('#trovate')).toContainText(forma);
  await anon.goto(`/archivio/?q=${forma}`);
  await expect(anon.locator('.arc .lem', { hasText: forma })).toHaveAttribute('href', `/parola/?s=${forma}`);
});

test('rifiutata non esce: chi l\'ha mandata legge il motivo e la parola non è in nessuna pagina', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const forma = `e2e${run}no`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { senza: true, tipo: 'Altro', cosa: `Una cosa ${run}.` });
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();

  const cur = await curatore(browser, opt);
  await cur.goto(`/revisione/?lingua=sdc&q=${forma}`);
  await cur.locator('.scelta', { hasText: forma }).click();
  await cur.getByRole('button', { name: /^Rifiuta/ }).first().click();
  await cur.getByRole('button', { name: 'Grafia' }).click();
  await cur.locator('#ok-rif').click();
  await expect(cur.locator('#fatto')).toBeVisible();

  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto(`/parola/?s=${forma}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');
  expect(JSON.stringify(await (await anon.request.get('/api/v1/archive')).json())).not.toContain(forma);
  await v.goto('/traduci/contributi/');
  await expect(v.getByText(forma)).toBeVisible();
  await expect(v.getByText('Non accettata')).toBeVisible();
  await expect(v.getByText(/In italiano non c'è una parola uguale/)).toBeVisible();
});

test('il curatore unisce una parola nuova a una che c\'è già: la nuova resta spenta', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const forma = `e2e${run}unita`;
  const sbagliata = `e2e${run}abbaiaree`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { italiano: sbagliata, tipo: 'Nome' });
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();

  const cur = await curatore(browser, opt);
  await cur.goto(`/revisione/?lingua=sdc&q=${forma}`);
  await cur.locator('.scelta', { hasText: forma }).click();
  await cur.locator('#b-sposta').click();
  await cur.getByRole('searchbox').fill('abbaiare');
  await cur.locator('#p-sposta label', { hasText: 'abbaiare' }).first().click();       // il pallino è un segno: si tocca la riga
  await cur.locator('#p-sposta').getByRole('button', { name: 'Unisci' }).click();
  await expect(cur.locator('.scelta', { hasText: forma })).toHaveCount(1);
  await expect(cur.locator('#sezione')).not.toHaveText('Parola italiana nuova');       // ora è sulla parola che c'era
  await cur.getByRole('button', { name: /^Approva/ }).first().click();
  await expect(cur.locator('#fatto')).toBeVisible();

  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto('/parola/?p=abbaiare');
  await expect(anon.locator('#categorie')).toContainText(forma);
  await anon.goto(`/parola/?p=${sbagliata}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');
});

test('una ricerca che non trova niente porta al modulo con la parola già scritta, anche passando dall\'accesso', async ({ page, browser }) => {
  const opt = test.info().project.use;
  const forma = `e2e${lettere()}nulla`;
  await page.goto(`/archivio/?q=${forma}`);
  await page.getByRole('link', { name: new RegExp(`Aggiungi «${forma}»`) }).click();
  await expect(page).toHaveURL(new RegExp(`/parole/aggiungi/\\?forma=${forma}$`));
  await expect(page.locator('#forma')).toHaveValue(forma);
  // non entrato: il modulo è spento e «Entra» riporta qui con la parola
  await expect(page.locator('#accedi')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Entra per aggiungere →' })).toHaveAttribute('href', '/entra/?next=' + encodeURIComponent(`/parole/aggiungi/?forma=${forma}`));

  await page.goto('/');
  await page.locator('#q').fill(forma);
  await page.getByRole('link', { name: 'Aggiungila tu' }).click();
  await expect(page).toHaveURL(new RegExp(`/parole/aggiungi/\\?forma=${forma}$`));

  // dopo l'accesso ritrova quello che aveva scritto
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await v.goto(`/parole/aggiungi/?forma=${forma}`);
  await expect(v.locator('#forma')).toHaveValue(forma);
  await expect(v.locator('#modulo')).toBeVisible();
});

test('da tastiera: le righe si percorrono con Tab e le frecce, e gli errori li legge il lettore di schermo', async ({ browser }) => {
  const opt = test.info().project.use;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await v.goto('/parole/aggiungi/');
  await expect(v.locator('#modulo')).toBeVisible();
  await expect(v.getByRole('radiogroup', { name: 'Lingua' })).toBeVisible();
  await expect(v.getByRole('radiogroup', { name: 'In italiano' })).toBeVisible();
  await v.getByRole('radio', { name: /Non c'è una parola uguale/ }).focus();
  await v.keyboard.press('ArrowUp');
  await expect(v.getByRole('radio', { name: /C'è la parola italiana/ })).toBeChecked();
  await v.getByRole('button', { name: 'Aggiungi la parola' }).press('Enter');
  for (const id of ['err-lingua', 'err-forma', 'err-italiano']) await expect(v.locator('#' + id)).toHaveAttribute('role', 'alert');
  await expect(v.locator('#err-invio')).toBeVisible();
  await expect(v.locator('#forma')).toHaveAttribute('aria-describedby', /err-forma/);
});

test('«Intendo un altro significato»: con un significato solo e con più significati, serve cosa vuol dire e nasce un\'altra parola', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  for (const [parola, tipo] of [['inviare', 'Nome'], ['questo', 'Verbo']] as const) {       // «inviare» ha un significato, «questo» due
    const forma = `e2e${run}${parola}`;
    await compila(v, forma, { italiano: parola });
    if (parola === 'inviare') await v.getByRole('button', { name: 'Intendo un altro significato' }).click();
    else await v.locator('#significati label', { hasText: 'Un altro significato' }).click();
    await expect(v.locator('#ap-nota')).toContainText(`Aggiungi un altro significato di «${parola}».`);
    await expect(v.locator('#cosa-facoltativo')).toBeHidden();
    await v.getByRole('radio', { name: tipo, exact: true }).check();
    await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
    await expect(v.getByText(/Scrivi cosa vuol dire/)).toBeVisible();      // senza, non passa
    await v.locator('#significato').fill(`Un altro senso ${run} [ESEMPIO].`);
    await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
    await expect(v.locator('#grazie')).toBeVisible();
    // la forma è su una parola nuova in attesa (categoria scelta), non su quella che c'era
    expect(psql(`SELECT count(*) FROM limbas.units u JOIN limbas.proposals p ON p."UnitId" = u."Id" WHERE p."Text" = '${forma}' AND u."AddedByPeople" AND NOT u."Active" AND u."Context" = '${tipo.toLowerCase()}'`)).toBe('1');
  }
});

test('una parola dell\'elenco spenta si può aggiungere: passa dal curatore e poi è pubblica', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const run = lettere();
  const parola = `e2e${run}oliare`;
  const forma = `e2e${run}oliata`;
  psql(`INSERT INTO limbas.units ("Id","ProjectId","Text","Context","Section","Priority","Active","Core","AddedByPeople") VALUES (gen_random_uuid(),'00000000-0000-0000-0000-00000000a002','${parola}','verbo','Verbi',0,false,false,false)`);
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { italiano: parola });
  await expect(v.locator('#ap-nota')).toContainText('Su Limbas non c\'è ancora: la aggiungi tu.');
  await v.getByRole('radio', { name: 'Verbo', exact: true }).check();
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
  await expect(v.locator('#grazie')).toBeVisible();
  expect(psql(`SELECT "AddedByPeople"::text || count(*) OVER () FROM limbas.units WHERE "Text" = '${parola}'`)).toBe('true1');
  const anon = await (await browser.newContext(opt)).newPage();
  await anon.goto(`/parola/?p=${parola}`);
  await expect(anon.locator('#stato')).toContainText('Questa parola non è nell\'archivio.');
  const cur = await curatore(browser, opt);
  await approva(cur, forma);
  await anon.goto(`/parola/?p=${parola}`);
  await expect(anon.locator('#categorie')).toContainText(forma);
});

test('una parola scritta senza accento è riconosciuta: «eta» è «età» e la forma va lì', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const forma = `e2e${lettere()}etta`;
  const v = await (await browser.newContext(opt)).newPage();
  await signUp(v, 'agg');
  await compila(v, forma, { italiano: 'eta' });
  await expect(v.locator('#ap-nota')).toContainText(/età, .*c'è già: la tua parola si aggiunge lì/);
  await expect(v.locator('#r-tipo')).toBeHidden();
  await v.getByRole('button', { name: 'Aggiungi la parola' }).click();       // subito: la pagina aspetta i suggerimenti, non decide sui dati di prima
  await expect(v.locator('#grazie')).toBeVisible();
  expect(psql(`SELECT u."Text" FROM limbas.units u JOIN limbas.proposals p ON p."UnitId" = u."Id" WHERE p."Text" = '${forma}'`)).toBe('età');
});
