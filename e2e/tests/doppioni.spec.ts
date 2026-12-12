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
type Sost = { proposalId: string; text: string; status: string; voice: { id: string; status: string } | null };
const sostenute = async (c: BrowserContext) => (await (await c.request.get(`${BASE}/api/v1/me/supports`)).json()) as Sost[];
/** Le scritture che la pagina manda per proporre o sostenere: serve a dire che un invio non è partito. */
function scritture(page: Page) {
  const viste: string[] = [];
  page.on('request', (r) => { if (r.method() === 'POST' && /\/api\/v1\/(units\/[^/]+\/proposals(\/voice)?|proposals\/[^/]+\/support(\/voice)?)$/.test(r.url())) viste.push(r.url()); });
  return () => viste;
}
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
  test.setTimeout(900_000);
  const run = Date.now().toString(36) + Math.random().toString(36).slice(2, 5);
  const T1 = `[ESEMPIO] bentu ${run}`;
  const T1cap = `[ESEMPIO] Bentu ${run}`;
  const T2 = `[ESEMPIO] ventu ${run}`;
  const T3 = `[ESEMPIO] bentos ${run}`;
  const T5 = `[ESEMPIO] bentuinu ${run}`;
  const T5a = `[ESEMPIO] Bentuinu ${run}`;
  const T5b = `[ESEMPIO] BENTUINU ${run}`;
  const T5c = `[ESEMPIO] bEntuinu ${run}`;
  const T4 = `[ESEMPIO] bentuzu ${run}`;
  const T4cap = `[ESEMPIO] Bentuzu ${run}`;
  const T6 = `[ESEMPIO] ventos ${run}`;
  const T6cap = `[ESEMPIO] Ventos ${run}`;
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
  const cur2 = await (await browser.newContext(opt)).newPage();
  const cur2Email = uniqueEmail('curdopdue');
  contesti.push(adm.context(), cur.context(), cur2.context());
  const violazioni: string[] = [];
  for (const p of [adm, cur]) p.on('console', (m) => { if (/Content Security Policy|Permissions.policy/i.test(m.text())) violazioni.push(m.text()); });
  try {
    await signIn(adm, ADMIN, 'Admin E2E');
    await signIn(cur, curEmail, 'Curatore doppioni');
    await invitaCuratore(adm, cur, curEmail, 'src');
    await signIn(cur2, cur2Email, 'Curatore doppioni due');
    await invitaCuratore(adm, cur2, cur2Email, 'src');      // due curatori: una proposta propria la decide l'altro

    const u1 = await nuovo('uno');
    const u4 = await nuovo('quattro');
    const u5 = await nuovo('cinque');
    const u2 = await nuovo('due');
    const u3 = await nuovo('tre');

    // ---- B3, la forma ha già tre voci: una copia senza voce rimasta in coda (nata prima delle altre) si chiude come copia ------------
    // (una copia senza voce di una forma che c'è già non si può più mandare: ce n'è una sola, la prima, e le altre tre portano la voce)
    await scrivi(u5.p, 'Berchidda', T5);
    await u5.p.locator('#manda').click();
    await expect(u5.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    for (const [u, testo] of [[u1, T5a], [u2, T5b], [u3, T5c]] as const) {
      await scrivi(u.p, 'Berchidda', testo);
      await scelta(u.p, /^È una grafia diversa/).check();
      await registraVoce(u.p);
      await u.p.locator('#manda').click();
      await expect(u.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    }
    // l'unione delle tre con la voce; la prima (senza voce) è una copia che il curatore non aveva fra quelle unite, e resta in coda
    const [pa, pb, pc] = await Promise.all([[u1, T5a], [u2, T5b], [u3, T5c]].map(async ([u, testo]) => (await mie((u as typeof u1).c)).find((p) => p.text === testo)!));
    const unione = await post(cur.context(), `/proposals/${pa.id}/merge`, { copies: [pb.id, pc.id], voice: 'approve', seenVoices: [pa.voice!.id, pb.voice!.id, pc.voice!.id] });
    expect(unione.status()).toBe(200);
    expect(((await unione.json()) as { voicesAdded: number }).voicesAdded).toBe(3);
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur.locator('#scelte .scelta')).toHaveCount(1);
    await expect(cur.locator('#scelte .scelta .uguale')).toContainText(`Uguale a una forma già approvata: ${T5a}, Berchidda · ha già 3 voci`);
    await expect(cur.locator('#avvisi')).toContainText(`${T5a} per Berchidda ha già tre voci, il massimo per un paese.`);
    await expect(cur.locator('#spiega-gesto')).toContainText('c\'era già, con tre voci');
    await expect(cur.locator('#b-approva')).toBeHidden();
    await expect(cur.locator('#b-senza-voce')).toBeHidden();
    await expect(cur.locator('#b-copia')).toHaveClass(/btn-pieno/);
    if (!test.info().project.use.isMobile) await expect(cur.locator('#dd-senza-voce')).toBeHidden();
    await senzaScorrimento(cur);
    // «U» mentre si scrive il motivo non chiude niente
    await cur.keyboard.press('r');
    await expect(cur.locator('#motivo')).toBeVisible();
    await cur.locator('#motivo').click();
    await cur.keyboard.type('uu');
    await expect(cur.locator('#motivo')).toHaveValue('uu');
    await expect(cur.locator('#fatto')).toBeHidden();
    await expect(cur.locator('#p-rifiuta')).toBeVisible();
    await cur.keyboard.press('Escape');
    expect((await mie(u5.c)).find((p) => p.text === T5)?.status).toBe('pending');
    await cur.locator('#frase').click();
    await cur.keyboard.press('u');
    await expect(cur.locator('#fatto-testo')).toContainText('Chiusa come copia');
    await expect(cur.locator('#fatto-testo')).toContainText('con tre voci');
    await expect.poll(async () => (await mie(u5.c)).find((p) => p.text === T5)?.status).toBe('duplicate');
    expect((await mie(u5.c)).find((p) => p.text === T5)?.rejectionReason).toContain('con tre voci');

    // ---- A2: una forma aspetta già un curatore ------------------------------------------------------------
    await scrivi(u1.p, 'Berchidda', T1);
    await expect(riquadro(u1.p)).toBeHidden();                       // nessuno l'ha ancora proposta
    await u1.p.locator('#manda').click();
    await expect(u1.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    // «mine»: chi l'ha già mandata lo legge, e non parte niente
    const scrittureU1 = scritture(u1.p);
    await scrivi(u1.p, 'Berchidda', T1);
    await expect(riquadro(u1.p)).toContainText('Questa forma c\'è già: è stata proposta per lo stesso significato e lo stesso paese.');
    await expect(riquadro(u1.p).getByRole('radio')).toHaveCount(0);
    await u1.p.locator('#manda').click();
    await expect(u1.p.locator('#err-invio')).toHaveText('Questa forma c\'è già: è stata proposta per lo stesso significato e lo stesso paese.');
    expect(scrittureU1()).toEqual([]);

    await scrivi(u2.p, 'Berchidda', T1);
    await expect(riquadro(u2.p).getByText('Qualcuno l\'ha già proposta: la sostieni?')).toBeVisible();
    await expect(riquadro(u2.p)).toContainText('aspetta già un curatore');
    await expect(riquadro(u2.p)).not.toContainText(u1.nick);                       // chi ha proposto non si dice
    await expect(scelta(u2.p, /^Sì, la sostengo/)).toBeChecked();
    await expect(scelta(u2.p, /^È una grafia diversa: mandala lo stesso/)).toBeEnabled();     // sempre visibile (D3)
    await expect(u2.p.locator('#manda')).toHaveText('Sostieni la proposta');
    await expect(u2.p.locator('#voce-facoltativa')).toBeVisible();                          // col sostegno la voce è facoltativa
    await senzaScorrimento(u2.p);
    // «mandala lo stesso»: una copia, che il curatore vede come tale (la maiuscola non conta)
    await u2.p.getByLabel('Come si dice', { exact: true }).fill(T1cap);
    await expect(riquadro(u2.p).getByText('Qualcuno l\'ha già proposta: la sostieni?')).toBeVisible();
    await scelta(u2.p, /^È una grafia diversa/).check();
    await expect(u2.p.locator('#manda')).toHaveText('Aggiungi la traduzione');          // l'etichetta voluta dal titolare, successiva al mockup
    await registraVoce(u2.p);
    await u2.p.locator('#manda').click();
    await expect(u2.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();

    // ---- A3b: sostegno con voce -----------------------------------------------------------------------
    await scrivi(u3.p, 'Berchidda', T1);
    await expect(scelta(u3.p, /^Sì, la sostengo/)).toBeChecked();
    await registraVoce(u3.p);
    await u3.p.locator('#manda').click();
    await expect(u3.p.getByText('Grazie, hai sostenuto')).toContainText(`Grazie, hai sostenuto ${T1} per Berchidda.`);
    await expect(u3.p.locator('#grazie')).toContainText('Adesso siete in due a dirla così');                // il primo sostegno: chi propone e chi sostiene
    await expect(u3.p.locator('#grazie')).toContainText('La tua voce va con la forma se il curatore approva l\'una e l\'altra.');
    await u3.p.goto('/traduci/contributi/');
    const sostenuteU3 = u3.p.locator('#sostegni');
    await expect(sostenuteU3.getByRole('heading', { name: 'Sostenute da te' })).toBeVisible();
    await expect(sostenuteU3).toContainText(T1);
    await expect(sostenuteU3.getByRole('button', { name: 'Ritira il sostegno' })).toBeVisible();
    await expect(sostenuteU3.getByRole('button', { name: /Ascolta la voce da Berchidda/ })).toBeVisible();
    await senzaScorrimento(u3.p);
    // la stessa persona non può sostenere due volte con la voce: dall'interfaccia non c'è la scelta...
    await scrivi(u3.p, 'Berchidda', T1);
    await expect(riquadro(u3.p)).toContainText('L\'hai già sostenuta');
    await expect(scelta(u3.p, /^Aggiungi la tua voce/)).toHaveCount(0);
    // ...e se arriva lo stesso invio (un multipart valido, con la sua stessa voce riascoltata) il server risponde proprio «already_supported»
    const p1 = (await mie(u1.c)).find((p) => p.text === T1)!;
    const sua = (await sostenute(u3.c)).find((s) => s.text === T1)!;
    const audio = await u3.c.request.get(`${BASE}/api/v1/voices/${sua.voice!.id}/audio`);
    expect(audio.status()).toBe(200);
    const ripetuto = await u3.c.request.post(`${BASE}/api/v1/proposals/${p1.id}/support/voice`, {
      headers: origin,
      multipart: { speaker: 'self', adult: 'true', consentVersion: 'voce-2026-12-07-bozza', audio: { name: 'voce', mimeType: 'audio/mpeg', buffer: await audio.body() } },
    });
    expect(ripetuto.status()).toBe(409);
    expect(((await ripetuto.json()) as { error: string }).error).toBe('already_supported');

    // ---- B1: la coda con le copie, le voci di chi sostiene e l'unione con «Annulla» -----------------------------
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    const schede = cur.locator('#scelte .scelta');
    await expect(schede).toHaveCount(2);
    await expect(schede.nth(0).locator('.uguale')).toContainText('Uguale a un\'altra proposta qui sotto (2)');
    await expect(schede.nth(1).locator('.uguale')).toContainText('Uguale alla proposta 1 (cambia solo la maiuscola) · entra con l\'unione');
    await expect(schede.nth(0).locator('.voce-sostegno')).toContainText('che la sostiene');
    await expect(schede.nth(0).getByRole('button', { name: /^Tienila/ })).toHaveAttribute('aria-pressed', 'true');
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (2 voci)');
    await expect(cur.locator('#spiega-gesto')).toContainText(`Con l'unione ${T1} entra per Berchidda con le voci di`);
    await expect(cur.locator('#spiega-gesto')).toContainText('Tutti e due la vedono approvata.');
    await expect(cur.locator('#b-correggi')).toBeVisible();
    // i tasti si leggono solo con la tastiera: sul telefono l'elenco è nascosto
    if (!test.info().project.use.isMobile) await expect(cur.getByText('Dalla tastiera').locator('..').locator('kbd', { hasText: 'U' })).toBeVisible();
    await senzaScorrimento(cur);
    // «Tienila» e «Non tenerla» solo sulla scheda scelta: su una copia si ascolta e basta
    await schede.nth(1).locator('.scelta-testo').click();
    await expect(schede.nth(0).getByRole('button', { name: /^Tienila/ })).toBeHidden();
    await expect(schede.nth(0).locator('.voce-sostegno-nota')).toContainText('rifiuta prima la copia');
    await schede.nth(0).locator('.scelta-testo').click();
    await expect(schede.nth(0).getByRole('button', { name: /^Tienila/ })).toBeVisible();
    await expect(schede.nth(0).getByRole('button', { name: /^Non tenerla/ })).toHaveAccessibleName(new RegExp(`voce di ${u3.nick}`));
    // «Non tenerla» toglie la voce dal conto
    await schede.nth(0).getByRole('button', { name: /^Non tenerla/ }).click();
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (1 voce)');
    // nel frattempo arriva una voce nuova (c'è ancora posto: tre in tutto): l'unione si ferma e la scheda si ricarica, le scelte restano
    await scrivi(u4.p, 'Berchidda', T1);
    await expect(scelta(u4.p, /^Sì, la sostengo/)).toBeChecked();
    await registraVoce(u4.p);
    await u4.p.locator('#manda').click();
    await expect(u4.p.locator('#grazie')).toContainText('Adesso siete di più a dirla così');                // due persone sostengono: «di più»
    await cur.locator('#b-approva').click();
    await expect(cur.locator('#errore')).toContainText('è arrivata una voce nuova');
    await expect(schede.nth(0).locator('.voce-sostegno')).toHaveCount(2);
    await expect(schede.nth(0).locator('.voce-sostegno').nth(0).getByRole('button', { name: /^Non tenerla/ })).toHaveAttribute('aria-pressed', 'true');
    await expect(schede.nth(0).locator('.voce-sostegno').nth(1).getByRole('button', { name: /^Tienila/ })).toHaveAttribute('aria-pressed', 'true');
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (2 voci)');
    await schede.nth(0).locator('.voce-sostegno').nth(0).getByRole('button', { name: /^Tienila/ }).click();
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (3 voci)');
    await cur.locator('#b-approva').click();
    // B2: il banner dice cosa è entrato e di chi
    await expect(cur.locator('#fatto-testo')).toContainText(`${T1} approvata per Berchidda con 3 voci: le proposte di`);
    await expect(cur.locator('#fatto-testo')).toContainText(u1.nick);
    await expect(cur.locator('#fatto-testo')).toContainText(u2.nick);
    await expect(cur.locator('#annulla-decisione')).toBeVisible();
    // «Annulla» riapre tutte le proposte e le voci tornano dove erano (lo dice l'API)
    await cur.locator('#annulla-decisione').click();
    await expect(cur.locator('#scelte .scelta')).toHaveCount(2);
    await expect.poll(async () => (await mie(u1.c)).find((p) => p.text === T1)).toMatchObject({ status: 'pending' });
    await expect.poll(async () => (await mie(u2.c)).find((p) => p.text === T1cap)).toMatchObject({ status: 'pending', voice: { status: 'pending' } });
    await expect.poll(async () => (await sostenute(u3.c)).find((s) => s.text === T1)?.voice?.status).toBe('pending');
    await expect.poll(async () => (await sostenute(u4.c)).find((s) => s.text === T1)?.voice?.status).toBe('pending');
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (3 voci)');

    await cur.locator('#b-approva').click();
    await expect(cur.locator('#fatto-testo')).toContainText('con 3 voci');
    // chi ha proposto la copia unita la legge approvata
    await expect.poll(async () => (await mie(u2.c)).find((p) => p.text === T1cap)?.status).toBe('approved');
    await u2.p.goto('/traduci/contributi/');
    await expect(u2.p.locator('#righe')).toContainText('Approvata');

    // ---- A1b: con tre voci quella della forma è spenta, e «mandala lo stesso» con la stessa grafia non passa -----
    await scrivi(u4.p, 'Berchidda', T1);
    await expect(riquadro(u4.p).getByText('Questa forma c\'è già per Berchidda')).toBeVisible();
    await expect(riquadro(u4.p)).toContainText('con tre voci: il massimo per un paese');
    await expect(scelta(u4.p, /^Aggiungi la tua voce/)).toBeDisabled();
    await expect(riquadro(u4.p)).toContainText('Berchidda ha già tre voci per');
    await expect(scelta(u4.p, /^È una grafia diversa/)).toBeChecked();
    await expect(u4.p.locator('#manda')).toHaveText('Aggiungi la traduzione');
    await u4.p.locator('#manda').click();
    await expect(u4.p.locator('#err-invio')).toHaveText('Questa grafia c\'è già: cambiala.');                // il posto per le voci è finito: non si suggerisce una voce che non può entrare
    await senzaScorrimento(u4.p);

    // ---- B3: una proposta senza voce su una forma che c'è già si chiude come copia (tasto U) ----------------------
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
    await expect(cur.locator('#b-senza-voce')).toBeHidden();                      // dove la forma c'è già, «rifiuta la voce» non vale
    await cur.locator('#b-approva').click();
    await expect(cur.locator('#fatto-testo')).toContainText(`Aggiunta la voce di`);

    // ---- unione con «Approva la forma, rifiuta la voce» (tasto V): la voce della scelta non entra, quella della copia sì -------
    await scrivi(u5.p, 'Berchidda', T6);
    await registraVoce(u5.p);
    await u5.p.locator('#manda').click();
    await expect(u5.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    await scrivi(u6.p, 'Berchidda', T6cap);
    await scelta(u6.p, /^È una grafia diversa/).check();
    await registraVoce(u6.p);
    await u6.p.locator('#manda').click();
    await expect(u6.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur.locator('#scelte .scelta')).toHaveCount(2);
    await expect(cur.locator('#b-approva')).toContainText('Approva e unisci le copie (2 voci)');
    await cur.keyboard.press('v');
    await expect(cur.locator('#p-voce')).toBeVisible();
    await cur.getByRole('button', { name: 'Non si sente bene' }).click();
    await cur.locator('#ok-voce').click();
    await expect(cur.locator('#fatto-testo')).toContainText(`${T6} approvata per Berchidda con una voce`);
    await expect.poll(async () => (await mie(u5.c)).find((p) => p.text === T6)).toMatchObject({ status: 'approved' });
    expect((await mie(u5.c)).find((p) => p.text === T6)?.voice?.status).not.toBe('approved');
    await expect.poll(async () => (await mie(u6.c)).find((p) => p.text === T6cap)?.voice?.status).toBe('approved');

    // ---- una copia propria nell'unione: con due curatori la decide l'altro (403 own_proposal) --------------------------
    await scrivi(u1.p, 'Berchidda', T4);
    await u1.p.locator('#manda').click();
    await expect(u1.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    await scrivi(cur, 'Berchidda', T4cap);
    await scelta(cur, /^È una grafia diversa/).check();
    await registraVoce(cur);
    await cur.locator('#manda').click();
    await expect(cur.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    await cur.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur.locator('#scelte .scelta')).toHaveCount(2);
    await cur.locator('#b-approva').click();
    await expect(cur.locator('#errore')).toContainText('È una tua proposta: la decide un altro curatore.');
    expect((await mie(u1.c)).find((p) => p.text === T4)?.status).toBe('pending');
    await cur2.goto(`/revisione/?lingua=src&q=${run}`);
    await expect(cur2.locator('#scelte .scelta')).toHaveCount(2);
    await cur2.locator('#b-approva').click();
    await expect(cur2.locator('#fatto-testo')).toContainText(`${T4} approvata per Berchidda con una voce`);

    // ---- D5: chi ha proposto ritira, e la proposta passa a chi la sosteneva -------------------------------------
    const u8 = await nuovo('otto');
    await scrivi(u8.p, 'Berchidda', T3);
    await u8.p.locator('#manda').click();
    await expect(u8.p.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    // chi preme Invio subito, prima che il controllo «c'è già» risponda, non fa nascere una copia: compare l'avviso e non parte niente
    const ux = await nuovo('veloce');
    const scrittureUx = scritture(ux.p);
    await ux.p.route('**/api/v1/units/*/same-form*', async (r) => { await new Promise((ok) => setTimeout(ok, 1500)); await r.continue(); });
    await ux.p.goto(PAGINA);
    await expect(ux.p.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    await scegliComune(ux.p, 'Berchidda');
    await expect(ux.p.getByRole('radio', { name: 'Sardo logudorese' })).toBeChecked();
    const campoForma = ux.p.getByLabel('Come si dice', { exact: true });
    await campoForma.fill(T3);
    await campoForma.press('Enter');
    await expect(riquadro(ux.p).getByText('Qualcuno l\'ha già proposta: la sostieni?')).toBeVisible();
    await expect(ux.p.locator('#err-invio')).toContainText('Guarda l\'avviso');
    expect(scrittureUx()).toEqual([]);
    expect((await mie(ux.c)).filter((p) => p.text === T3)).toHaveLength(0);
    await ux.p.unroute('**/api/v1/units/*/same-form*');
    // ...e poi sostiene, con la voce
    await registraVoce(ux.p);
    await ux.p.locator('#manda').click();
    await expect(ux.p.locator('#grazie')).toContainText('Adesso siete in due a dirla così');
    const u9 = await nuovo('nove');
    await scrivi(u9.p, 'Berchidda', T3);
    await expect(scelta(u9.p, /^Sì, la sostengo/)).toBeChecked();
    await u9.p.locator('#manda').click();                              // sostegno senza voce
    await expect(u9.p.locator('#grazie-t')).toContainText('Grazie, hai sostenuto');
    await expect(u9.p.locator('#grazie')).toContainText('Adesso siete di più a dirla così');
    expect((await mie(u9.c)).filter((p) => p.text === T3)).toHaveLength(0);
    // ritirare il sostegno chiede conferma (con la voce si cancella anche lei), e il fuoco non si perde
    await ux.p.goto('/traduci/contributi/');
    const sostenuteUx = ux.p.locator('#sostegni');
    await sostenuteUx.getByRole('button', { name: 'Ritira il sostegno', exact: true }).click();
    await expect(sostenuteUx).toContainText('si cancella anche la tua voce');
    await sostenuteUx.getByRole('button', { name: 'Lascia com\'è' }).click();
    await expect(sostenuteUx.getByRole('button', { name: 'Ritira il sostegno', exact: true })).toBeFocused();
    expect(await sostenute(ux.c)).toHaveLength(1);
    await sostenuteUx.getByRole('button', { name: 'Ritira il sostegno', exact: true }).click();
    await sostenuteUx.getByRole('button', { name: 'Sì, ritira il sostegno' }).click();
    await expect(sostenuteUx).toBeHidden();
    await expect(ux.p.locator('h1')).toBeFocused();                              // non resta altro: il fuoco va al titolo della pagina
    expect(await sostenute(ux.c)).toHaveLength(0);
    // il ritiro che risponde «riprova» (un'altra scrittura in corso) lo dice, e al secondo tentativo passa
    let primo = true;
    await u8.p.route('**/api/v1/proposals/*/withdraw', async (r) => {
      if (primo) { primo = false; await r.fulfill({ status: 409, json: { error: 'try_again' } }); } else await r.continue();
    });
    await u8.p.goto('/traduci/contributi/');
    await u8.p.getByRole('button', { name: 'Ritira la proposta' }).click();
    await expect(u8.p.locator('#errore')).toHaveText('Riprova fra un momento.');
    await expect(u8.p.locator('#righe')).not.toContainText('Ritirata da te');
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
      if (c === adm.context() || c === cur.context() || c === cur2.context()) continue;
      const r = await c.request.get(`${BASE}/api/v1/me/proposals`);
      if (r.ok()) for (const p of (await r.json()) as Mine[]) if (p.status === 'pending') await post(c, `/proposals/${p.id}/withdraw`);
    }
    const list = await adm.context().request.get(`${BASE}/api/v1/admin/curators`);
    if (list.ok())
      for (const c of ((await list.json()) as { curators: { userId: string; email: string; language: string }[] }).curators.filter((c) => c.email === curEmail || c.email === cur2Email))
        await post(adm.context(), `/admin/curators/${c.userId}/${c.language}/remove`, { reason: '[ESEMPIO] fine della prova' });
    for (const c of contesti) await c.close();
  }
});
