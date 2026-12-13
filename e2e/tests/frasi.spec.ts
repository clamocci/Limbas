// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { signIn, signUp, uniqueEmail, invitaCuratore } from '../helpers';
import { ADMIN, BASE } from '../ambiente';


// «Frasi e proverbi»: dal modulo alla pagina pubblica. I testi sono [ESEMPIO] e vengono tolti nel «finally».
// Il microfono è quello finto di Chromium; serve Voices__Publish=true, com'è nel compose locale.
test.use({ launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] } });

const senzaScorrimento = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

/** Le pagine pubbliche hanno una copia di un minuto: si riapre finché non c'è la novità. */
const prestoOTardi = (page: Page, indirizzo: string, prova: () => Promise<void>) =>
  expect(async () => { await page.goto(indirizzo); await prova(); }).toPass({ timeout: 90_000, intervals: [1000, 5000, 10_000] });

async function compila(page: Page, testo: string, significato: string, indirizzo = '/frasi/aggiungi/') {
  await page.goto(indirizzo);
  const paese = page.getByRole('combobox', { name: /Paese/ });
  await paese.fill('Alghero');
  await page.getByRole('option', { name: /^Alghero/ }).first().click();
  await page.locator('#modulo .chips').getByText('Algherese', { exact: true }).click();
  await page.getByLabel('Come si dice', { exact: true }).fill(testo);
  await page.getByLabel('Cosa vuol dire').fill(significato);
}

test('il bottone di «Aggiungi una frase» dice il tipo scelto: proverbio o modo di dire', async ({ page }) => {
  await signUp(page, 'frb', { nickname: 'Frb ' + Date.now().toString(36).slice(-4) });
  await page.goto('/frasi/aggiungi/');
  await expect(page.getByRole('button', { name: 'Aggiungi il proverbio' })).toBeVisible();
  await page.locator('#modulo label.chip', { hasText: 'Modo di dire' }).click();
  await expect(page.getByRole('button', { name: 'Aggiungi il modo di dire' })).toBeVisible();
});

async function manda(page: Page) {
  await page.getByRole('button', { name: /^Aggiungi il (proverbio|modo di dire)$/ }).click();
  await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
  return new URL(page.url()).searchParams.get('id')!;
}

test('frasi e proverbi: si aggiunge, il curatore decide, si legge e si ascolta', async ({ browser }) => {
  test.setTimeout(420_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const opt = { ...test.info().project.use, permissions: ['microphone'] };
  const nuovo = async () => {
    const ctx = await browser.newContext(opt);
    ctx.setDefaultTimeout(15_000);      // se qualcosa si pianta, resta il tempo di ripulire l'archivio
    return ctx.newPage();
  };
  const page = await nuovo();
  const adm = await nuovo();
  const cur = await nuovo();
  const curEmail = uniqueEmail('curfrasi');
  const detto = `[ESEMPIO] detto ${run}`;
  const significato = `[ESEMPIO] significato ${run}`;
  const libro = `[ESEMPIO] libro ${run}`;
  const frase = `[ESEMPIO] come va ${run}?`;
  const mandate: string[] = [];
  const violazioni: string[] = [];
  for (const p of [page, cur, adm]) p.on('console', (m) => { if (/Content Security Policy|Permissions.policy/i.test(m.text())) violazioni.push(m.text()); });
  try {
    await signIn(page, uniqueEmail('frasi'), `E2E frasi ${run.slice(-4)}`);

    // ---- il menu e il modulo -------------------------------------------------------------------------
    await page.goto('/');
    await expect(page.getByRole('link', { name: /Aggiungi un proverbio/ }).first()).toBeVisible();
    await compila(page, detto, significato);
    await page.getByText('L\'ho letto in un libro, un giornale o un sito').click();
    const bottone = page.getByRole('button', { name: /^Aggiungi il (proverbio|modo di dire)$/ });
    await expect(bottone).toBeDisabled();
    await expect(page.getByText('Per mandarlo serve sapere se si può copiare.')).toBeVisible();
    await page.getByText('Non lo so', { exact: true }).click();
    await expect(page.getByText(/Allora per ora non possiamo metterlo/)).toBeVisible();
    await expect(bottone).toBeDisabled();
    await senzaScorrimento(page);
    await page.getByText('L\'ho sentito in famiglia o in paese').click();
    await expect(bottone).toBeEnabled();
    await page.getByRole('button', { name: 'Registra la voce' }).click();
    await page.getByRole('button', { name: 'Registra', exact: true }).click();
    await page.waitForTimeout(1500);
    await page.getByRole('button', { name: 'Ferma' }).click();
    await page.getByLabel('Ho almeno 18 anni.').check();
    const primo = await manda(page);
    mandate.push(primo);
    await expect(page.locator('#testo')).toHaveText(detto);
    await expect(page.getByRole('button', { name: 'Ritira' })).toBeVisible();
    await senzaScorrimento(page);

    // in attesa non lo vede nessun altro
    const ospite = await nuovo();
    await ospite.goto(`/frasi/modo/?id=${primo}`);
    await expect(ospite.locator('#pagina')).toBeHidden();

    // ---- il curatore approva testo e voce --------------------------------------------------------------
    await signIn(adm, ADMIN, 'Admin E2E');
    await signIn(cur, curEmail, 'Curatore frasi');
    await invitaCuratore(adm, cur, curEmail, 'algherese');
    await cur.goto(`/revisione/?lingua=algherese&q=${run}`);
    await expect(cur.locator('#sezione')).toContainText('proverbio');
    await expect(cur.locator('#frase')).toHaveText(significato);
    await expect(cur.locator('#detto-righe')).toContainText('Sentito in famiglia o in paese, a Alghero.');
    await senzaScorrimento(cur);
    await cur.getByRole('button', { name: /^Approva testo e voce/ }).click();
    await expect(cur.locator('#fatto')).toContainText('con la voce');

    // ---- chiunque lo legge e lo ascolta, e la ricerca della home lo trova ------------------------------
    const riga = ospite.locator('#elenco li', { hasText: detto });
    await prestoOTardi(ospite, `/frasi/?q=${run}`, () => expect(riga).toBeVisible({ timeout: 3000 }));
    await expect(riga.getByRole('button', { name: 'Ascolta la voce da Alghero' })).toBeVisible();
    await senzaScorrimento(ospite);
    await ospite.goto(`/frasi/modo/?id=${primo}`);
    await expect(ospite.locator('#dati')).toContainText(significato);
    await expect(ospite.getByRole('link', { name: '+ Aggiungi come si dice da te' })).toBeVisible();
    await senzaScorrimento(ospite);
    await ospite.goto('/');
    await ospite.getByRole('searchbox').first().fill(run);
    await ospite.getByRole('searchbox').first().press('Enter');
    await expect(ospite.locator('#detti')).toContainText(detto);

    // ---- «come si dice da te»: lo stesso, altrove ------------------------------------------------------
    await compila(page, `[ESEMPIO] altrove ${run}`, significato, `/frasi/aggiungi/?come=${primo}`);
    mandate.push(await manda(page));
    await cur.goto(`/revisione/?lingua=algherese&q=${run}`);
    await expect(cur.locator('#lo-stesso')).toBeChecked();
    await cur.getByRole('button', { name: /^Approva/ }).first().click();
    await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();
    await prestoOTardi(page, `/frasi/modo/?id=${primo}`, () => expect(page.locator('#forme')).toContainText(`altrove ${run}`, { timeout: 3000 }));

    // ---- da un libro col permesso: si approva solo dopo che l'amministratore lo ha registrato ----------
    await compila(page, `[ESEMPIO] stampato ${run}`, `[ESEMPIO] da libro ${run}`);
    await page.getByText('L\'ho letto in un libro, un giornale o un sito').click();
    await page.getByLabel('Titolo').fill(libro);
    await page.getByText('Sì, ho il permesso scritto').click();
    mandate.push(await manda(page));
    await cur.goto(`/revisione/?lingua=algherese&q=${run}`);
    await expect(cur.locator('#avvisi')).toContainText('registrato il permesso scritto');
    await cur.getByRole('button', { name: /^Approva/ }).first().click();
    await expect(cur.locator('#errore')).toContainText('Manca la registrazione del permesso');
    await adm.goto('/amministrazione/?scheda=permessi');
    await adm.getByRole('button', { name: `Compila il permesso per ${libro}` }).click();
    await adm.getByLabel('Chi lo dà, quando, dove sta la copia').fill('[ESEMPIO] prova automatica');
    await adm.getByRole('button', { name: 'Registra', exact: true }).click();
    await expect(adm.locator('#permessi')).toContainText(libro);
    await senzaScorrimento(adm);
    await cur.reload();
    await cur.getByRole('button', { name: /^Approva/ }).first().click();
    await expect(cur.getByRole('heading', { name: 'Hai deciso tutto.' })).toBeVisible();
    await adm.getByRole('button', { name: `Togli il permesso per ${libro}` }).click();
    await adm.getByRole('button', { name: 'Togli', exact: true }).click();
    await expect(adm.locator('#permessi')).not.toContainText(libro);

    // ---- le frasi di tutti i giorni: l'elenco è solo di chi amministra; il curatore non vede i pulsanti ------
    await cur.goto('/frasi/?tipo=frasi');
    await expect(cur.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(cur.getByRole('button', { name: '+ Aggiungi una frase' })).toBeHidden();
    await adm.goto('/frasi/?tipo=frasi');
    await adm.getByRole('button', { name: '+ Aggiungi una frase' }).click();
    await adm.getByLabel('La frase in italiano').fill(frase);
    await adm.getByLabel('Situazione').fill('Salutare');
    await adm.getByRole('button', { name: 'Aggiungi', exact: true }).click();
    const nuova = adm.locator('#elenco li', { hasText: run });
    await expect(nuova).toBeVisible();
    await senzaScorrimento(adm);
    await nuova.getByRole('button', { name: /Togli/ }).click();
    await expect(nuova.getByRole('button', { name: 'Togli', exact: true })).toBeDisabled();   // senza motivo non si toglie
    await nuova.getByLabel('Perché la togli (resta nel registro)').fill('[ESEMPIO] frase di prova');
    await nuova.getByRole('button', { name: 'Togli', exact: true }).click();
    await expect(nuova).toHaveCount(0);

    expect(violazioni).toEqual([]);
  } finally {
    // niente [ESEMPIO] nell'archivio e niente curatori di prova
    const post = (c: BrowserContext, url: string, data?: object) => c.request.post(`${BASE}/api/v1${url}`, { headers: { Origin: BASE }, data });
    for (const id of mandate) {
      await post(adm.context(), `/proposals/${id}/remove`, { reason: '[ESEMPIO] fine della prova' });
      await post(page.context(), `/proposals/${id}/withdraw`);
    }
    const tutto = (await (await adm.context().request.get(`${BASE}/api/v1/phrases`)).json()) as { daily: { id: string; italian: string }[] };
    for (const f of tutto.daily.filter((f) => f.italian.includes(run))) await post(adm.context(), `/phrases/daily/${f.id}/remove`, { reason: '[ESEMPIO] fine della prova' });
    const staff = await (await adm.context().request.get(`${BASE}/api/v1/admin/curators`)).json();
    for (const c of (staff.curators ?? []).filter((c: { email: string }) => c.email === curEmail))
      await post(adm.context(), `/admin/curators/${c.userId}/${c.language}/remove`, { reason: '[ESEMPIO] fine della prova' });
  }
});

// Il materiale di un volume riservato dice la fonte e che non è CC BY-SA. Risposta del server finta, testi inventati.
test('un modo di dire da un volume riservato lo dice in elenco e nella sua pagina', async ({ page }) => {
  const fonte = 'standard ortografico del sassarese, pagina 72';
  const credit = { license: 'riservata', sources: [{ name: fonte, url: null }], reviewed: false };
  const forma = { text: '[ESEMPIO] riservato', language: 'sdc', languageName: 'Sassarese', place: null, id: '1', voices: [], credit };
  const saying = {
    id: '1', unitId: 'u', kind: 'idiom', text: forma.text, language: 'sdc', languageName: 'Sassarese', meaning: '[ESEMPIO] significato', literal: null, usage: null,
    approvedAt: '2026-01-01T00:00:00Z', forms: [forma], sources: [{ kind: 'book', place: null, bookTitle: '[ESEMPIO] libro', bookAuthor: null, bookPage: '72' }],
  };
  await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings: [saying], daily: [] } }));
  await page.route('**/api/v1/phrases/saying/1', (r) => r.fulfill({ json: { status: 'approved', saying, elsewhere: [] } }));
  await page.goto('/frasi/');
  await expect(page.locator('.fonte-una')).toContainText(`${fonte} · con il permesso dell’Istituto Bellieni, non CC BY-SA`);   // detto una volta
  await expect(page.locator('.el .fonte-breve')).toHaveText('Bellieni, p. 72');                                              // sulla riga, la forma breve
  expect(await page.evaluate(() => document.body.innerText.split('con il permesso').length - 1)).toBe(1);        // il resto sta nella «i», chiusa
  await senzaScorrimento(page);
  await page.goto('/frasi/modo/?id=1');
  await expect(page.getByText('Letto in «[ESEMPIO] libro», pagina 72.')).toBeVisible();
  await expect(page.locator('.fonte-nota')).toHaveText('con il permesso dell’Istituto Bellieni, non CC BY-SA');
  await senzaScorrimento(page);
});
