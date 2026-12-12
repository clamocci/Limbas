// SPDX-License-Identifier: AGPL-3.0-or-later
// Doppioni e voci (docs/Da fare/2026-12-12-doppioni-e-voci/): il controllo «c'è già» mentre si scrive (A1, A1b, A2, A3, A3b) e le copie nella coda del
// curatore (B1 unione con «Annulla», B2 banner, B3 «Chiudi come copia» e tasto U). Chiamate vere all'ambiente delle prove, nessuna risposta finta; il
// microfono è quello finto di Chromium. Le forme sono [ESEMPIO] in sardo logudorese (Berchidda e Ozieri) e si tolgono nel «finally».
// Dove il percorso dell'interfaccia non arriva (una copia di una forma già approvata nasce solo se la proposta era già lì prima dell'approvazione)
// la decisione del curatore passa dalla stessa rotta che usa l'interfaccia, mandata con la sua sessione.
import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';
import { ADMIN, BASE } from '../ambiente';

test.use({ launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] } });

const origin = { Origin: BASE };
const post = (c: BrowserContext, url: string, data?: object) => c.request.post(`${BASE}/api/v1${url}`, { headers: origin, data });
type Mine = { id: string; text: string; status: string; place: string | null; rejectionReason: string | null; voice: { id: string; status: string } | null };
const mie = async (c: BrowserContext) => (await (await c.request.get(`${BASE}/api/v1/me/proposals`)).json()) as Mine[];
const senzaScorrimento = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

const PAGINA = '/parola/?p=questo&aggiungi=1';

async function scegliComune(page: Page, scritto: string) {
  const paese = page.getByRole('combobox', { name: /Paese/ });
  await paese.fill(scritto);
  await page.getByRole('option', { name: new RegExp(`^${scritto}`) }).first().click();
}

/** Apre il modulo, sceglie il paese (e con lui la lingua) e scrive la forma. */
async function scrivi(page: Page, comune: string, testo: string) {
  await page.goto(PAGINA);
  await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
  await scegliComune(page, comune);
  await expect(page.getByRole('radio', { name: 'Sardo logudorese' })).toBeChecked();
  await page.getByLabel('Come si dice', { exact: true }).fill(testo);
}

async function registraVoce(page: Page) {
  await page.getByRole('button', { name: 'Registra la voce' }).click();
  await page.getByRole('button', { name: 'Registra', exact: true }).click();
  await expect(page.getByText('Sto registrando…')).toBeVisible();
  await page.waitForTimeout(1300);
  await page.getByRole('button', { name: 'Ferma' }).click();
  await expect(page.getByText('Riascolta prima di mandarla')).toBeVisible();
  await page.getByLabel('Ho almeno 18 anni.').check();
}

const riquadro = (page: Page) => page.locator('#forma-gia');
const scelta = (page: Page, nome: string | RegExp) => riquadro(page).getByRole('radio', { name: nome });

test('doppioni: forma in attesa, sostegno con voce, unione con «Annulla», forma già approvata, copie chiuse e voce aggiunta, ritiro che passa la proposta', async ({ browser }) => {
  test.setTimeout(420_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const T1 = `[ESEMPIO] bentu ${run}`;
  const T1cap = `[ESEMPIO] Bentu ${run}`;
  const T2 = `[ESEMPIO] ventu ${run}`;
  const T3 = `[ESEMPIO] bentos ${run}`;
  const opt = { ...test.info().project.use, permissions: ['microphone'] };
  const contesti: BrowserContext[] = [];
  const nuovo = async (tag: string) => {
    const c = await browser.newContext(opt);
    c.setDefaultTimeout(15_000);
    contesti.push(c);
    const p = await c.newPage();
    const nick = `E2E ${tag} ${run.slice(-4)}`;
    await signUp(p, `dop${tag}`, { nickname: nick });
    return { c, p, nick };
  };
  const adm = await (await browser.newContext(opt)).newPage();
  const cur = await (await browser.newContext(opt)).newPage();
  const curEmail = uniqueEmail('curdop');
  contesti.push(adm.context(), cur.context());
  const violazioni: string[] = [];
  for (const p of [adm, cur]) p.on('console', (m) => { if (/Content Security Policy|Permissions.policy/i.test(m.text())) violazioni.push(m.text()); });
  try {
    await signIn(adm, ADMIN, 'Admin E2E');
    await signIn(cur, curEmail, 'Curatore doppioni');
    await invitaCuratore(adm, cur, curEmail, 'src');

    // ---- A2: una forma aspetta già un curatore ------------------------------------------------------------
    const u1 = await nuovo('uno');
    await scrivi(u1.p, 'Berchidda', T1);
    await expect(riquadro(u1.p)).toBeHidden();                       // nessuno l'ha ancora proposta
    await registraVoce(u1.p);
    await u1.p.locator('#manda').click();
    await expect(u1.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();

    const u2 = await nuovo('due');
    await scrivi(u2.p, 'Berchidda', T1);
    await expect(riquadro(u2.p).getByText('Qualcuno l\'ha già proposta: la sostieni?')).toBeVisible();
    await expect(riquadro(u2.p)).toContainText('aspetta già un curatore');
    await expect(riquadro(u2.p)).not.toContainText(u1.nick);                       // chi ha proposto non si dice
    await expect(scelta(u2.p, /^Sì, la sostengo/)).toBeChecked();
    await expect(scelta(u2.p, /^È una grafia diversa: mandala lo stesso/)).toBeEnabled();     // sempre visibile (D3)
    await expect(u2.p.locator('#manda')).toHaveText('Sostieni la proposta');
    await expect(u2.p.locator('#voce-facoltativa')).toBeVisible();                          // col sostegno la voce è facoltativa
    await senzaScorrimento(u2.p);
    // «mandala lo stesso» con una voce: una copia, che il curatore vede come tale (la maiuscola non conta)
    await u2.p.getByLabel('Come si dice', { exact: true }).fill(T1cap);
    await expect(riquadro(u2.p).getByText('Qualcuno l\'ha già proposta: la sostieni?')).toBeVisible();
    await scelta(u2.p, /^È una grafia diversa/).check();
    await expect(u2.p.locator('#manda')).toHaveText('Aggiungi la traduzione');
    await registraVoce(u2.p);
    await u2.p.locator('#manda').click();
    await expect(u2.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();

    // ---- A3b: sostegno con voce -----------------------------------------------------------------------
    const u3 = await nuovo('tre');
    await scrivi(u3.p, 'Berchidda', T1);
    await expect(scelta(u3.p, /^Sì, la sostengo/)).toBeChecked();
    await registraVoce(u3.p);
    await u3.p.locator('#manda').click();
    await expect(u3.p.getByText('Grazie, hai sostenuto')).toContainText(`Grazie, hai sostenuto ${T1} per Berchidda.`);
    await expect(u3.p.locator('#grazie')).toContainText('La tua voce va con la forma se il curatore approva l\'una e l\'altra.');
    await u3.p.goto('/traduci/contributi/');
    const sostenute = u3.p.locator('#sostegni');
    await expect(sostenute.getByRole('heading', { name: 'Sostenute da te' })).toBeVisible();
    await expect(sostenute).toContainText(T1);
    await expect(sostenute.getByRole('button', { name: 'Ritira il sostegno' })).toBeVisible();
    await expect(sostenute.getByRole('button', { name: /Ascolta la voce da Berchidda/ })).toBeVisible();
    await senzaScorrimento(u3.p);
    // la stessa persona non può sostenere due volte con la voce
    await scrivi(u3.p, 'Berchidda', T1);
    await expect(riquadro(u3.p)).toContainText('L\'hai già sostenuta');
    expect((await post(u3.c, `/proposals/${(await mie(u1.c))[0].id}/support/voice`)).status()).toBeGreaterThanOrEqual(400);

    // ---- B1: la coda con le copie, l'unione e «Annulla» -----------------------------------------------------
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    const schede = cur.locator('#scelte .scelta');
    await expect(schede).toHaveCount(2);
    await expect(schede.nth(0).locator('.uguale')).toContainText('Uguale a un\'altra proposta qui sotto (2)');
    await expect(schede.nth(1).locator('.uguale')).toContainText('Uguale alla proposta 1 (cambia solo la maiuscola) · entra con l\'unione');
    await expect(schede.nth(0).locator('.voce-sostegno')).toContainText('che la sostiene');
    await expect(schede.nth(0).getByRole('button', { name: 'Tienila' })).toHaveAttribute('aria-pressed', 'true');
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (3 voci)');
    await expect(cur.locator('#spiega-gesto')).toContainText(`Con l'unione ${T1} entra per Berchidda con le voci di`);
    await expect(cur.locator('#spiega-gesto')).toContainText('Tutti e due la vedono approvata.');
    await expect(cur.locator('#b-correggi')).toBeVisible();
    // i tasti si leggono solo con la tastiera: sul telefono l'elenco è nascosto
    if (!test.info().project.use.isMobile) await expect(cur.getByText('Dalla tastiera').locator('..').locator('kbd', { hasText: 'U' })).toBeVisible();
    await senzaScorrimento(cur);
    await cur.locator('#b-approva').click();
    // B2: il banner dice cosa è entrato e di chi
    await expect(cur.locator('#fatto-testo')).toContainText(`${T1} approvata per Berchidda con 3 voci: le proposte di`);
    await expect(cur.locator('#fatto-testo')).toContainText(u1.nick);
    await expect(cur.locator('#fatto-testo')).toContainText(u2.nick);
    await expect(cur.locator('#annulla-decisione')).toBeVisible();
    // «Annulla» riapre tutte le proposte e le voci tornano dove erano
    await cur.locator('#annulla-decisione').click();
    await expect(cur.locator('#scelte .scelta')).toHaveCount(2);
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (3 voci)');
    await cur.locator('#b-approva').click();
    await expect(cur.locator('#fatto-testo')).toContainText('con 3 voci');
    // chi ha proposto la copia la legge approvata
    await expect.poll(async () => (await mie(u2.c)).find((p) => p.text === T1cap)?.status).toBe('approved');
    await u2.p.goto('/traduci/contributi/');
    await expect(u2.p.locator('#righe')).toContainText('Approvata');

    // ---- A1b: con tre voci quella della forma è spenta, e «mandala lo stesso» con la stessa grafia non passa -----
    const u4 = await nuovo('quattro');
    await scrivi(u4.p, 'Berchidda', T1);
    await expect(riquadro(u4.p).getByText('Questa forma c\'è già per Berchidda')).toBeVisible();
    await expect(riquadro(u4.p)).toContainText('con tre voci: il massimo per un paese');
    await expect(scelta(u4.p, /^Aggiungi la tua voce/)).toBeDisabled();
    await expect(riquadro(u4.p)).toContainText('Berchidda ha già tre voci per');
    await expect(scelta(u4.p, /^È una grafia diversa/)).toBeChecked();
    await expect(u4.p.locator('#manda')).toHaveText('Aggiungi la traduzione');
    await u4.p.locator('#manda').click();
    await expect(u4.p.locator('#err-invio')).toHaveText('Questa grafia c\'è già: cambiala, o aggiungi la tua voce.');
    await senzaScorrimento(u4.p);

    // ---- B3: una proposta senza voce su una forma che c'è già si chiude come copia (tasto U) ----------------------
    const u5 = await nuovo('cinque');
    await scrivi(u5.p, 'Ozieri', T2);
    await u5.p.locator('#manda').click();                              // testo solo, in attesa
    await expect(u5.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    const u6 = await nuovo('sei');
    await scrivi(u6.p, 'Ozieri', T2);
    await scelta(u6.p, /^È una grafia diversa/).check();
    await registraVoce(u6.p);
    await u6.p.locator('#manda').click();                              // una copia con la voce
    await expect(u6.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    // la scelta si approva con la stessa rotta dell'interfaccia (la scheda mostra un gruppo, e l'unione le porterebbe via tutte e due)
    const copiaConVoce = (await mie(u6.c)).find((p) => p.text === T2)!;
    expect((await post(cur.context(), `/proposals/${copiaConVoce.id}/approve`, { voice: 'approve' })).status()).toBe(200);
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur.locator('#scelte .scelta')).toHaveCount(1);
    await expect(cur.locator('#scelte .scelta .uguale')).toContainText(`Uguale a una forma già approvata: ${T2}, Ozieri`);
    await expect(cur.locator('#b-approva')).toBeHidden();
    await expect(cur.locator('#b-copia')).toHaveClass(/btn-pieno/);
    await expect(cur.locator('#spiega-gesto')).toContainText('non serve un motivo');
    await expect(cur.locator('#avvisi')).toContainText(`${T2} per Ozieri c'è già, con una voce.`);
    await senzaScorrimento(cur);
    await cur.keyboard.press('u');
    await expect(cur.locator('#fatto-testo')).toContainText('Chiusa come copia');
    await expect(cur.locator('#fatto-testo')).toContainText('c\'era già');
    await u5.p.goto('/traduci/contributi/');
    await expect(u5.p.locator('#righe')).toContainText('C\'era già');
    await expect(u5.p.locator('#righe')).toContainText('per Ozieri c\'era già');
    await senzaScorrimento(u5.p);

    // ---- A1 e A3: la voce su una forma approvata, e il curatore la aggiunge --------------------------------
    const u7 = await nuovo('sette');
    await scrivi(u7.p, 'Ozieri', T2);
    await expect(riquadro(u7.p).getByText('Questa forma c\'è già per Ozieri')).toBeVisible();
    await expect(riquadro(u7.p)).toContainText('con una voce');
    await expect(scelta(u7.p, /^Aggiungi la tua voce/)).toBeChecked();
    await expect(riquadro(u7.p)).toContainText('C\'è posto per altre 2 voci.');
    await expect(u7.p.locator('#manda')).toHaveText('Manda la tua voce');
    await expect(u7.p.locator('#voce-facoltativa')).toBeHidden();
    await expect(u7.p.locator('#v-vuota .nota')).toHaveText('Serve la voce: la parola scritta c\'è già.');
    await u7.p.locator('#manda').click();
    await expect(u7.p.locator('#err-voce')).toHaveText('Serve la voce: la parola scritta c\'è già.');
    await registraVoce(u7.p);
    await u7.p.locator('#manda').click();
    await expect(u7.p.locator('#grazie-t')).toHaveText('Grazie, la tua voce è arrivata.');
    await expect(u7.p.locator('#grazie-p')).toContainText(`Va con ${T2} per Ozieri appena un curatore l'ha ascoltata.`);
    await senzaScorrimento(u7.p);

    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur.locator('#scelte .scelta')).toHaveCount(1);
    await expect(cur.locator('#b-approva')).toContainText(`Aggiungi la voce a ${T2}`);
    await expect(cur.locator('#b-copia')).toContainText('Chiudi come copia');
    await cur.locator('#b-approva').click();
    await expect(cur.locator('#fatto-testo')).toContainText(`Aggiunta la voce di`);

    // ---- D5: chi ha proposto ritira, e la proposta passa a chi la sosteneva -------------------------------------
    const u8 = await nuovo('otto');
    await scrivi(u8.p, 'Berchidda', T3);
    await u8.p.locator('#manda').click();
    await expect(u8.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    const u9 = await nuovo('nove');
    await scrivi(u9.p, 'Berchidda', T3);
    await expect(scelta(u9.p, /^Sì, la sostengo/)).toBeChecked();
    await u9.p.locator('#manda').click();                              // sostegno senza voce
    await expect(u9.p.locator('#grazie-t')).toContainText('Grazie, hai sostenuto');
    expect((await mie(u9.c)).filter((p) => p.text === T3)).toHaveLength(0);
    await u8.p.goto('/traduci/contributi/');
    await u8.p.getByRole('button', { name: 'Ritira la proposta' }).click();
    await expect(u8.p.locator('#righe')).toContainText('Ritirata da te');
    await expect.poll(async () => (await mie(u9.c)).find((p) => p.text === T3)?.status).toBe('pending');
    await u9.p.goto('/traduci/contributi/');
    await expect(u9.p.locator('#righe')).toContainText(T3);
    await expect(u9.p.locator('#sostegni')).toBeHidden();                         // non è più un sostegno: è la sua proposta
    await senzaScorrimento(u9.p);

    expect(violazioni).toEqual([]);
  } finally {
    // niente [ESEMPIO] approvati o in attesa nell'archivio, e niente curatori di prova
    const pubbliche = await adm.context().request.get(`${BASE}/api/v1/word?it=questo`);
    if (pubbliche.ok())
      for (const f of ((await pubbliche.json()).results as { forms: { id: string; text: string }[] }[]).flatMap((r) => r.forms).filter((f) => f.text.includes(run)))
        await post(adm.context(), `/proposals/${f.id}/remove`, { recordingId: null, reason: '[ESEMPIO] fine della prova' });
    for (const c of contesti) {
      if (c === adm.context() || c === cur.context()) continue;
      const r = await c.request.get(`${BASE}/api/v1/me/proposals`);
      if (r.ok()) for (const p of (await r.json()) as Mine[]) if (p.status === 'pending') await post(c, `/proposals/${p.id}/withdraw`);
    }
    const list = await adm.context().request.get(`${BASE}/api/v1/admin/curators`);
    if (list.ok())
      for (const c of ((await list.json()) as { curators: { userId: string; email: string; language: string }[] }).curators.filter((c) => c.email === curEmail))
        await post(adm.context(), `/admin/curators/${c.userId}/${c.language}/remove`, { reason: '[ESEMPIO] fine della prova' });
    for (const c of contesti) await c.close();
  }
});
