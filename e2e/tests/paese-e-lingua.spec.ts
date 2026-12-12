// SPDX-License-Identifier: AGPL-3.0-or-later
// Paese e lingua devono combaciare in ogni scrittura (docs/Da fare/2026-12-12-paese-e-lingua/contratto.md). Chiamate vere all'ambiente di
// prova, nessuna finta. Le forme sono [ESEMPIO] e non arrivano mai a un curatore: dove l'invio parte davvero la proposta si ritira.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type BrowserContext, type Locator, type Page } from '@playwright/test';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';
import { ADMIN, BASE, psql } from '../ambiente';

test.use({ launchOptions: { args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream'] } });

const run = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 5);

type Mine = { id: string; status: string };
async function ritiraTutto(ctx: BrowserContext) {
  const r = await ctx.request.get(`${BASE}/api/v1/me/proposals`);
  if (!r.ok()) return;
  for (const p of (await r.json()) as Mine[])
    if (p.status === 'pending') await ctx.request.post(`${BASE}/api/v1/proposals/${p.id}/withdraw`, { headers: { Origin: BASE } });
}

/** Conta le richieste di scrittura verso il server che portano il nome di una rotta di invio. */
const contaInvii = (page: Page, rotta: RegExp) => {
  const visti: string[] = [];
  page.on('request', (r) => { if (r.method() === 'POST' && rotta.test(r.url())) visti.push(r.url()); });
  return visti;
};

async function scegliComune(page: Page, scritto: string, nome = scritto) {
  const paese = page.getByRole('combobox', { name: /Paese/ });
  await paese.fill(scritto);
  await page.getByRole('option', { name: new RegExp(`^${nome}`) }).first().click();
  return paese;
}

/** Dopo il segnale della pagina (l'errore, il fuoco) si aspetta un attimo e si controlla che nessuna richiesta sia partita. */
async function nessunInvio(page: Page, segnale: Locator, invii: string[]) {
  await expect(segnale).toBeVisible();
  await page.waitForTimeout(500);
  expect(invii).toHaveLength(0);
}

/** Il server sa che Nuoro è del nuorese, la pagina no: la lista dei comuni arriva senza la sua lingua (così la POST parte e il server risponde 422). */
async function senzaLingua(page: Page, nome: string) {
  await page.route(/\/api\/v1\/comuni(\?.*)?$/, async (route) => {
    const r = await route.fetch();
    const elenco = (await r.json()) as { name: string }[];
    await route.fulfill({ response: r, json: elenco.map((c) => (c.name === nome ? { ...c, language: null, alsoSpoken: [] } : c)) });
  });
}

/** Scrive il nome e dice dove sta l'evidenziazione: l'id della voce che la tastiera sta puntando (o niente). */
const puntata = (campo: Locator) => campo.getAttribute('aria-activedescendant');

test('«Aggiungi come si dice»: il paese comanda, il disaccordo si dice subito e l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pel', { nickname: 'Pel ' + run().slice(-4) });
    await page.goto('/parola/?p=questo&aggiungi=1');
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);

    // 1. Nuoro: la lingua è il nuorese; scegliere il sassarese dà l'errore sul campo, e «Manda» non chiama il server
    const paese = await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await expect(page.locator('#nota-lingua')).toContainText('A Nuoro si parla sardo nuorese.');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] pel ${run()}`);
    await expect(page.locator('#err-invio')).toBeHidden();                       // prima del clic il segnale della pagina non c'è
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await nessunInvio(page, page.getByText('Manca qualcosa: guarda i campi segnati.'), invii);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();

    // 2. il paese comanda: Sassarese scelto prima, poi un altro paese e la lingua cambia
    await paese.fill('');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await expect(page.locator('#err-lingua')).toBeHidden();

    // paese vuoto: nessun controllo, si manda (e si ritira)
    await paese.fill('');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('«Aggiungi come si dice»: se la pagina non sa e il server risponde 422, il motivo è lo stesso, sul campo della lingua', async ({ browser }) => {
  test.setTimeout(90_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pe4', { nickname: 'Pe4 ' + run().slice(-4) });
    await senzaLingua(page, 'Nuoro');
    await page.goto('/parola/?p=questo&aggiungi=1');
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);
    await scegliComune(page, 'Nuoro');
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();                      // la pagina non sa niente
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] pe4 ${run()}`);
    const risposta = page.waitForResponse((r) => /\/units\/[^/]+\/proposals$/.test(r.url()) && r.request().method() === 'POST');
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    expect((await risposta).status()).toBe(422);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese. Cambia il paese o lascialo vuoto.');
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('un comune con più lingue ammesse (Olbia): la principale si propone, l\'altra ammessa passa, una estranea no', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pol', { nickname: 'Pol ' + run().slice(-4) });
    await page.goto('/parola/?p=questo&aggiungi=1');
    await expect(page.getByRole('heading', { name: 'Aggiungi come si dice' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);

    await scegliComune(page, 'Olbia');
    await expect(page.getByRole('radio', { name: 'Sardo logudorese' })).toBeChecked();
    await expect(page.locator('#nota-lingua')).toContainText('A Olbia si parla sardo logudorese e gallurese.');        // la nota unisce con «e»
    // l'altra lingua ammessa non dà errore e resta scelta
    await page.locator('#r-lingua').getByText('Gallurese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await expect(page.getByRole('radio', { name: 'Gallurese' })).toBeChecked();
    // una lingua non ammessa sì, con «o» fra le ammesse
    await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Olbia si parla sardo logudorese o gallurese, non sassarese.');
    // si manda in gallurese (e si ritira)
    await page.locator('#r-lingua').getByText('Gallurese', { exact: true }).click();
    await page.getByLabel('Come si dice', { exact: true }).fill(`[ESEMPIO] pol ${run()}`);
    await page.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('«Anche da me si dice così»: la lingua è fissa, i comuni di un\'altra lingua sono spenti, col motivo, e non si scelgono', async ({ browser }) => {
  test.setTimeout(150_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  ctx.setDefaultTimeout(15_000);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pea', { nickname: 'Pea ' + run().slice(-4) });
    await page.goto('/parola/?p=casa');
    const domu = page.locator('li.fr-gruppo[data-lingua=sro] li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
    await domu.locator('b').click();
    await domu.getByRole('button', { name: 'Anche da me si dice così' }).click();
    const dentro = page.locator('#modulo');
    await expect(dentro.getByRole('heading', { name: 'Anche da me si dice così' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);
    const paese = page.getByRole('combobox', { name: /Paese/ });
    const manda = dentro.getByRole('button', { name: 'Aggiungi la traduzione' });

    // tutte le voci spente: la tastiera non evidenzia una voce spenta da sola; le frecce però le raggiungono, e Invio dice il motivo
    await paese.fill('Nuoro');
    const nuoro = page.getByRole('option', { name: /^Nuoro/ });
    await expect(nuoro).toBeVisible();
    await expect(nuoro).toHaveAttribute('aria-disabled', 'true');
    expect(await puntata(paese)).toBeNull();
    await expect(page.locator('#lista-paesi [aria-selected=true]')).toHaveCount(0);
    await expect(nuoro).toHaveAccessibleDescription(/si parla sardo nuorese/);       // il motivo accompagna la voce
    await paese.press('ArrowDown');
    expect(await puntata(paese)).toBe('comune-0');
    await expect(nuoro).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('#err-paese')).toBeHidden();
    await paese.press('Enter');
    await expect(paese).toHaveValue('Nuoro');
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese, non sardo campidanese. Se da te si dice in un\'altra lingua, usa «Da me si dice in un altro modo».');

    // il clic su una voce spenta dice lo stesso motivo (prima di lasciare il campo)
    await paese.fill('Nuor');
    await expect(page.locator('#err-paese')).toBeHidden();
    await page.getByRole('option', { name: /^Nuoro/ }).click({ force: true });         // spenta: Playwright non la clicca da sé
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese, non sardo campidanese.');
    await expect(paese).toHaveValue('Nuor');
    // Invio con tutte le voci spente e nessun nome intero non sceglie niente, e lo dice
    await paese.press('Enter');
    await expect(page.locator('#err-paese')).toContainText('Nessuno di questi paesi parla sardo campidanese');
    await expect(paese).toHaveValue('Nuor');

    // «Mara» è del logudorese e Maracalagonis del campidanese: con Mara scritto per intero Invio non sceglie Maracalagonis
    await paese.fill('Mara');
    await expect(page.getByRole('option', { name: /^Maracalagonis/ })).not.toHaveAttribute('aria-disabled', 'true');
    await expect(page.getByRole('option', { name: /^Mara ·/ })).toHaveAttribute('aria-disabled', 'true');
    await expect(page.locator('#err-paese')).toBeHidden();
    await paese.press('Enter');
    await expect(paese).toHaveValue('Mara');
    await expect(page.locator('#err-paese')).toContainText('A Mara si parla sardo logudorese, non sardo campidanese.');
    // …ma se si arriva a Maracalagonis con le frecce, la scelta è esplicita
    await paese.fill('Mara');
    await paese.press('ArrowDown');                                                  // scorre anche sulle altre voci (spente comprese)…
    expect(await puntata(paese)).toBe('comune-1');
    await paese.press('ArrowUp');                                                    // …e torna a Maracalagonis
    expect(await puntata(paese)).toBe('comune-0');
    await paese.press('Enter');
    await expect(paese).toHaveValue('Maracalagonis');

    // il paese scritto per intero e spento, «Aggiungi»: l'invio non parte
    await paese.fill('Nuoro');
    await paese.blur();
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese');
    await manda.click();
    await nessunInvio(page, page.getByText('Manca qualcosa: guarda i campi segnati.'), invii);
    await expect(paese).toBeFocused();

    // Cagliari è della lingua: sceglibile, e si manda
    await paese.fill('Cagliari');
    await expect(page.getByRole('option', { name: /^Cagliari/ })).not.toHaveAttribute('aria-disabled', 'true');
    await paese.press('Enter');
    await manda.click();
    await expect(page.getByText('Grazie, la tua proposta è arrivata.')).toBeVisible();
    expect(invii).toHaveLength(1);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('«Anche da me» sulla forma nuorese: i comuni a due lingue mostrano la lingua della forma, non la principale', async ({ browser }) => {
  test.setTimeout(90_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pen', { nickname: 'Pen ' + run().slice(-4) });
    await page.goto('/parola/?p=casa');
    const domo = page.locator('li.fr-gruppo[data-lingua=nuorese] li.fr', { has: page.locator('b', { hasText: /^domo$/ }) });
    await domo.locator('b').click();
    await domo.getByRole('button', { name: 'Anche da me si dice così' }).click();
    const paese = page.getByRole('combobox', { name: /Paese/ });
    await paese.fill('Baunei');                                                      // principale campidanese, ammessa anche il nuorese
    const voce = page.getByRole('option', { name: /^Baunei/ });
    await expect(voce).not.toHaveAttribute('aria-disabled', 'true');
    await expect(voce).toContainText('Sardo campidanese');
    await expect(voce).toContainText('Sardo nuorese');                               // la lista mostra anche la seconda lingua
    await paese.press('Enter');
    await expect(paese).toHaveValue('Baunei');
    await expect(page.locator('#paese-lingua')).toContainText('Sardo nuorese');
    await expect(page.locator('#paese-lingua')).not.toContainText('campidanese');
    await expect(page.locator('#nota-paese')).toContainText('coincide con quella della forma');
  } finally {
    await ctx.close();
  }
});

test('«Registrala tu»: con la voce registrata e un paese di un\'altra lingua l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = { ...test.info().project.use, permissions: ['microphone' as const] };
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'per', { nickname: 'Per ' + run().slice(-4) });
    await page.goto('/parola/?p=casa');
    const domu = page.locator('li.fr-gruppo[data-lingua=sro] li.fr', { has: page.locator('b', { hasText: /^domu$/ }) });
    await domu.locator('b').click();
    await domu.getByRole('button', { name: /^Registrala tu/ }).click();
    const dentro = page.locator('#modulo');
    await expect(dentro.getByRole('heading', { name: 'Anche da me si dice così' })).toBeVisible();
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals(\/voice)?$/);
    await dentro.getByRole('button', { name: 'Registra', exact: true }).click();
    await page.waitForTimeout(1500);
    await dentro.getByRole('button', { name: 'Ferma' }).click();
    await expect(page.getByText('Riascolta prima di mandarla')).toBeVisible();
    await dentro.getByLabel('Ho almeno 18 anni.').check();
    const paese = page.getByRole('combobox', { name: /Paese/ });
    await paese.fill('Nuoro');
    await paese.blur();
    await expect(page.locator('#err-invio')).toBeHidden();
    await dentro.getByRole('button', { name: 'Aggiungi la traduzione' }).click();
    await nessunInvio(page, page.getByText('Manca qualcosa: guarda i campi segnati.'), invii);
    await expect(page.locator('#err-paese')).toContainText('A Nuoro si parla sardo nuorese');
    await expect(paese).toBeFocused();
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

/** Una parola nuova senza una parola italiana uguale: tipo e significato scritti, così l'unico ostacolo dell'invio è la regola del paese. */
async function riempiParola(page: Page, forma: string) {
  await page.locator('#forma').fill(forma);
  await page.getByRole('radio', { name: /Non c'è una parola uguale/ }).check();
  await page.getByRole('radio', { name: 'Nome', exact: true }).check();
  await page.locator('#significato').fill('[ESEMPIO] significato di prova');
}
async function riempiFrase(page: Page) {
  await page.getByLabel('Come si dice', { exact: true }).fill('[ESEMPIO] paese');
  await page.getByLabel('Cosa vuol dire').fill('[ESEMPIO] significato');
}

test('aggiungi una parola e aggiungi una frase: il disaccordo si blocca sul campo, l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pep', { nickname: 'Pep ' + run().slice(-4) });
    const invii = contaInvii(page, /\/v1\/(words|sayings)$/);

    await page.goto('/parole/aggiungi/');
    await expect(page.locator('#modulo')).toBeVisible();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await page.getByRole('radio', { name: 'Sassarese' }).check();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await riempiParola(page, `e2epaese${run().replace(/\d/g, 'a')}`);
    await expect(page.locator('#err-invio')).toBeHidden();
    await page.getByRole('button', { name: 'Aggiungi la parola' }).click();
    await nessunInvio(page, page.getByText('Manca qualcosa: guarda i campi segnati.'), invii);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();

    await page.goto('/frasi/aggiungi/');
    await expect(page.locator('#modulo')).toBeVisible();
    await scegliComune(page, 'Nuoro');
    await expect(page.getByRole('radio', { name: 'Sardo nuorese' })).toBeChecked();
    await page.locator('#modulo .chips').getByText('Sassarese', { exact: true }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await riempiFrase(page);
    await expect(page.locator('#err-invio')).toBeHidden();
    await page.getByRole('button', { name: /^Aggiungi il (proverbio|modo di dire)$/ }).click();
    await nessunInvio(page, page.getByText('Manca qualcosa: guarda i campi segnati.'), invii);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();
  } finally {
    await ctx.close();
  }
});

test('aggiungi una parola e aggiungi una frase: se la pagina non sa e il server risponde 422, il motivo compare sul campo della lingua', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pe5', { nickname: 'Pe5 ' + run().slice(-4) });
    await senzaLingua(page, 'Nuoro');
    for (const [indirizzo, rotta, bottone] of [['/parole/aggiungi/', /\/v1\/words$/, 'Aggiungi la parola'], ['/frasi/aggiungi/', /\/v1\/sayings$/, /^Aggiungi il (proverbio|modo di dire)$/]] as const) {
      await page.goto(indirizzo);
      await expect(page.locator('#modulo')).toBeVisible();
      await scegliComune(page, 'Nuoro');
      await page.locator('#modulo').getByText('Sassarese', { exact: true }).click();
      if (indirizzo.startsWith('/parole')) await riempiParola(page, `e2epaese${run().replace(/\d/g, 'a')}`); else await riempiFrase(page);
      await expect(page.locator('#err-lingua')).toBeHidden();
      const risposta = page.waitForResponse((r) => rotta.test(r.url()) && r.request().method() === 'POST');
      await page.getByRole('button', { name: bottone }).click();
      expect((await risposta).status()).toBe(422);
      await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese. Cambia il paese o lascialo vuoto.');
      await expect(page.getByRole('radio', { name: 'Sassarese' })).toBeFocused();
    }
  } finally {
    await ctx.close();
  }
});

/** Una filastrocca scritta per intero: così in disaccordo l'unico motivo del blocco è il paese. */
async function riempiFilastrocca(page: Page) {
  await page.getByLabel('Il testo', { exact: true }).fill('[ESEMPIO] filastrocca di prova');
  await page.getByLabel('In italiano').fill('[ESEMPIO] filastrocca di prova');
  await page.locator('label.chip', { hasText: 'Natura' }).click();
  await page.getByLabel('A voce, non è mai stato scritto').check();
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
}

test('modulo della cultura: il disaccordo si dice sul campo, l\'invio non parte, aria-invalid va e viene col testo', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pec', { nickname: 'Pec ' + run().slice(-4) });
    const invii = contaInvii(page, /\/v1\/culture\/contributions$/);
    await page.goto('/cultura/aggiungi/filastrocca/');
    await expect(page.locator('#modulo')).toBeVisible();
    await page.locator('#paese').fill('Nuoro');
    await page.locator('#lista-paesi li', { hasText: 'Nuoro' }).first().click();
    await expect(page.locator('input[name=lingua][value=nuorese]')).toBeChecked();
    await page.locator('label.chip', { hasText: 'Sassarese' }).click();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await riempiFilastrocca(page);
    await expect(page.locator('#err-invio')).toBeHidden();
    await page.getByRole('button', { name: /^Aggiungi/ }).last().click();
    await nessunInvio(page, page.locator('#err-invio'), invii);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
    await expect(page.locator('input[name=lingua][value=sdc]')).toBeFocused();
    await expect(page.locator('#riga-lingua input[aria-invalid=true]')).toHaveCount(1);
    // sistemato il campo, l'errore e aria-invalid se ne vanno insieme
    await page.locator('label.chip', { hasText: 'Sardo nuorese' }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await expect(page.locator('#riga-lingua input[aria-invalid]')).toHaveCount(0);
  } finally {
    await ctx.close();
  }
});

test('modulo della cultura: una bozza con paese e lingua in disaccordo lo dice subito; il 422 del server compare sul campo', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'peb', { nickname: 'Peb ' + run().slice(-4) });
    await page.goto('/cultura/aggiungi/filastrocca/');
    await expect(page.locator('#modulo')).toBeVisible();
    await page.evaluate(() => localStorage.setItem('limbas.cultura.bozza.filastrocca', JSON.stringify({ paese: 'Nuoro', lingua: 'sdc' })));
    await page.goto('/cultura/aggiungi/filastrocca/');
    await expect(page.locator('#paese')).toHaveValue('Nuoro');
    await expect(page.locator('input[name=lingua][value=sdc]')).toBeChecked();
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');     // senza aver toccato niente
    await expect(page.locator('#riga-lingua input[aria-invalid=true]')).toHaveCount(1);

    // il server: la pagina non sa, il server risponde 422 e il motivo è sul campo della lingua
    await page.evaluate(() => localStorage.removeItem('limbas.cultura.bozza.filastrocca'));
    await senzaLingua(page, 'Nuoro');
    await page.goto('/cultura/aggiungi/filastrocca/');
    await expect(page.locator('#modulo')).toBeVisible();
    await page.locator('#paese').fill('Nuoro');
    await page.locator('#lista-paesi li', { hasText: 'Nuoro' }).first().click();
    await page.locator('label.chip', { hasText: 'Sassarese' }).click();
    await expect(page.locator('#err-lingua')).toBeHidden();
    await riempiFilastrocca(page);
    const risposta = page.waitForResponse((r) => /\/v1\/culture\/contributions$/.test(r.url()) && r.request().method() === 'POST');
    await page.getByRole('button', { name: /^Aggiungi/ }).last().click();
    expect((await risposta).status()).toBe(422);
    await expect(page.locator('#err-lingua')).toContainText('A Nuoro si parla sardo nuorese, non sassarese.');
  } finally {
    await ctx.close();
  }
});

test('correzione del curatore di cultura: un paese in disaccordo è un 422 sotto «Paese», e Annulla e riapertura lo puliscono', async ({ browser }) => {
  test.setTimeout(180_000);
  const opt = test.info().project.use;
  const tag = run();
  const titolo = `[ESEMPIO] Paese ${tag}`;
  const anna = await (await browser.newContext(opt)).newPage();
  await signUp(anna, 'pcc', { nickname: `Anna ${tag.slice(-4)}` });
  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const curEmail = uniqueEmail('curpel');
  const cur = await (await browser.newContext(opt)).newPage();
  await signIn(cur, curEmail, `Bruno ${tag.slice(-4)}`);
  await invitaCuratore(adm, cur, curEmail, 'nuorese');
  try {
    await anna.goto('/cultura/aggiungi/filastrocca/');
    await expect(anna.locator('#modulo')).toBeVisible();
    await anna.getByLabel('Titolo').fill(titolo);
    await anna.locator('label.chip', { hasText: 'Sardo nuorese' }).click();
    await riempiFilastrocca(anna);
    await anna.getByRole('button', { name: 'Aggiungi la filastrocca' }).click();
    await expect(anna).toHaveURL(/mandata=cultura/);

    await cur.goto('/revisione/cultura/?lingua=nuorese');
    await cur.locator('#coda li', { hasText: titolo }).locator('a').click();
    const correggi = cur.getByRole('button', { name: 'Correggi e approva' });
    await correggi.click();
    await cur.getByLabel('Paese', { exact: true }).fill('Sassari');
    const errore = cur.locator('#rc-err-paese');
    await expect(errore).toBeHidden();
    await cur.getByRole('button', { name: 'Approva con le correzioni' }).click();
    await expect(errore).toContainText('A Sassari si parla sassarese, non sardo nuorese. Cambia il paese o lascialo vuoto.');
    await expect(cur.getByLabel('Paese', { exact: true })).toHaveAttribute('aria-invalid', 'true');
    // Annulla pulisce
    await cur.locator('.pannello').getByRole('button', { name: 'Annulla' }).first().click();
    await expect(errore).toBeHidden();
    // la riapertura non porta l'errore di prima
    await correggi.click();
    await expect(errore).toBeHidden();
    await expect(cur.getByLabel('Paese', { exact: true })).not.toHaveAttribute('aria-invalid', 'true');
  } finally {
    await anna.goto('/traduci/contributi/').catch(() => {});
    await anna.locator('#righe-cultura .riga', { hasText: titolo }).getByRole('button', { name: 'Ritira la proposta' }).click().catch(() => {});
  }
});

test('una parola alla volta: i comuni della lingua vengono prima, gli altri sono spenti, e l\'invio non parte', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'peu', { nickname: 'Peu ' + run().slice(-4) });
    const invii = contaInvii(page, /\/units\/[^/]+\/proposals$/);
    await page.goto('/parole/parola/?lingua=sdc');
    const luogo = page.locator('#luogo');
    await expect(luogo).toBeVisible({ timeout: 30_000 });
    await luogo.fill('S');
    const voci = page.locator('#lista-paesi li');
    await expect(voci.first()).toBeVisible();
    await expect(voci.first()).not.toHaveAttribute('aria-disabled', 'true');
    await page.locator('#testo').fill(`[ESEMPIO] ${run().replace(/\d/g, 'a')}`);
    await luogo.fill('Nuoro');
    const nuoro = page.getByRole('option', { name: /^Nuoro/ });
    await expect(nuoro).toHaveAttribute('aria-disabled', 'true');
    await expect(nuoro).toHaveAccessibleDescription(/si parla sardo nuorese/);
    await expect(page.locator('#err-luogo')).toBeHidden();
    await page.getByRole('button', { name: /Invia/ }).click();
    await nessunInvio(page, page.locator('#err-luogo'), invii);
    await expect(page.locator('#err-luogo')).toContainText('A Nuoro si parla sardo nuorese: qui stai scrivendo in sassarese.');
    await expect(luogo).toBeFocused();
    await luogo.fill('Sassari');
    await page.getByRole('option', { name: /^Sassari/ }).first().click();
    await expect(luogo).toHaveValue('Sassari');
    await expect(page.locator('#err-luogo')).toBeHidden();

    // Invio sulla voce spenta: «Mara» (logudorese) con la lingua campidanese non diventa Maracalagonis
    await page.goto('/parole/parola/?lingua=sro');
    await expect(luogo).toBeVisible({ timeout: 30_000 });
    await luogo.fill('Mara');
    await expect(page.getByRole('option', { name: /^Maracalagonis/ })).not.toHaveAttribute('aria-disabled', 'true');
    await expect(page.getByRole('option', { name: /^Mara ·/ })).toHaveAttribute('aria-disabled', 'true');
    await luogo.press('Enter');
    await expect(luogo).toHaveValue('Mara');
    await expect(page.locator('#err-luogo')).toContainText('A Mara si parla sardo logudorese: qui stai scrivendo in sardo campidanese.');
    expect(invii).toHaveLength(0);
  } finally {
    await ctx.close();
  }
});

test('una parola alla volta: se la pagina non sa e il server risponde 422, il motivo è lo stesso del blocco', async ({ browser }) => {
  test.setTimeout(120_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pe6', { nickname: 'Pe6 ' + run().slice(-4) });
    await senzaLingua(page, 'Nuoro');
    await page.goto('/parole/parola/?lingua=sdc');
    const luogo = page.locator('#luogo');
    await expect(luogo).toBeVisible({ timeout: 30_000 });
    await luogo.fill('Nuoro');
    await luogo.blur();
    await expect(page.locator('#err-luogo')).toBeHidden();
    await page.locator('#testo').fill(`[ESEMPIO] ${run().replace(/\d/g, 'a')}`);
    const risposta = page.waitForResponse((r) => /\/units\/[^/]+\/proposals$/.test(r.url()) && r.request().method() === 'POST');
    await page.getByRole('button', { name: /Invia/ }).click();
    expect((await risposta).status()).toBe(422);
    await expect(page.locator('#err-luogo')).toContainText('A Nuoro si parla sardo nuorese: qui stai scrivendo in sassarese.');
    await expect(luogo).toBeFocused();
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});

test('una scheda dei corsi: il paese di un\'altra lingua blocca l\'invio', async ({ browser }) => {
  test.setTimeout(180_000);
  const opt = test.info().project.use;
  const PREFISSO = 'zzpel';
  const LEZIONE = 97;
  const run = Array.from({ length: 6 }, () => 'abcdefghilmnopqrstuvz'[Math.floor(Math.random() * 21)]).join('');
  const nome = { it: `${PREFISSO}${run}gatto`, sg: `${PREFISSO}${run}gattu`, pl: `${PREFISSO}${run}gattos` };
  const cartella = mkdtempSync(join(tmpdir(), 'corso-pel-'));
  const lezione = join(cartella, `lezione-${LEZIONE}`);
  mkdirSync(lezione);
  writeFileSync(join(lezione, 'parole.tsv'), `tema\tparola\tcategoria\tforme_da_chiedere\nProva\t${nome.it}\tnome m\t${nome.sg} / ${nome.pl}\n`);
  writeFileSync(join(lezione, 'verbi.tsv'), ['verbo\tpersona\tpresente\tesempio', ...['io', 'tu', 'lui, lei', 'noi', 'voi', 'loro'].map((p) => `${PREFISSO}${run}mangiare\t${p}\tx\t*x* qui.`)].join('\n') + '\n');
  writeFileSync(join(lezione, 'frasi.tsv'), `n\tfrase\tsituazione\n1\t${PREFISSO[0].toUpperCase()}${PREFISSO.slice(1)} dove sei ${run}?\tA una persona sola\n`);
  const pulisci = (email: string) => {
    const unita = `SELECT "Id" FROM limbas.units WHERE "Text" ILIKE '${PREFISSO}%'`;
    const proposte = `SELECT "Id" FROM limbas.proposals WHERE "UnitId" IN (${unita})`;
    const utenti = email ? `SELECT "Id" FROM limbas.users WHERE "NormalizedEmail" = '${email.toLowerCase()}'` : 'SELECT "Id" FROM limbas.users WHERE false';
    psql([
      `UPDATE limbas.proposals SET "OriginalProposalId" = NULL WHERE "OriginalProposalId" IN (${proposte})`,
      `DELETE FROM limbas.recordings WHERE "ProposalId" IN (${proposte}) OR "SubmittedProposalId" IN (${proposte})`,
      `DELETE FROM limbas.reports WHERE "ProposalId" IN (${proposte})`,
      `DELETE FROM limbas.proposal_events WHERE "ProposalId" IN (${proposte})`,
      `DELETE FROM limbas.course_choices WHERE "UnitId" IN (${unita})`,
      `DELETE FROM limbas.proposals WHERE "UnitId" IN (${unita})`,
      `DELETE FROM limbas.course_cards WHERE "UnitId" IN (${unita}) OR "WordUnitId" IN (${unita}) OR "Lesson" = ${LEZIONE}`,
      `DELETE FROM limbas.unit_keys WHERE "UnitId" IN (${unita})`,
      `DELETE FROM limbas.units WHERE "Text" ILIKE '${PREFISSO}%'`,
      `DELETE FROM limbas.proposal_events WHERE "ActorId" IN (${utenti})`,
      `DELETE FROM limbas.users WHERE "Id" IN (${utenti})`,
    ].join('; '));
  };
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  let email = '';
  try {
    pulisci('');
    execFileSync('make', ['-C', join(__dirname, '..', '..'), 'corso', `CORSO=${lezione}`, 'AMBIENTE=prove'], { stdio: 'ignore' });
    email = (await signUp(page, 'pek')).email;
    const invii = contaInvii(page, /\/course\/cards\/[^/]+\/proposals$/);
    await page.goto(`/parole/parola/?lingua=sdc&lezione=${LEZIONE}`);
    await expect(page.locator('#frase')).toHaveText(nome.it);
    await page.locator('[data-chiave="sg"]').fill(nome.sg);
    await page.locator('[data-chiave="pl"]').fill(nome.pl);
    await page.locator('#luogo').fill('Nuoro');
    await expect(page.locator('#err-luogo')).toBeHidden();
    await page.getByRole('button', { name: /Invia/ }).click();
    await nessunInvio(page, page.locator('#err-luogo'), invii);
    await expect(page.locator('#err-luogo')).toContainText('A Nuoro si parla sardo nuorese: qui stai scrivendo in sassarese.');
    await expect(page.locator('#luogo')).toBeFocused();
  } finally {
    pulisci(email);
    await ctx.close();
  }
});

test('rete di sicurezza: una scrittura diretta in disaccordo è un 422 con il corpo del contratto', async ({ browser }) => {
  test.setTimeout(60_000);
  const opt = test.info().project.use;
  const ctx = await browser.newContext(opt);
  const page = await ctx.newPage();
  try {
    await signUp(page, 'pes', { nickname: 'Pes ' + run().slice(-4) });
    const parola = (await (await ctx.request.get(`${BASE}/api/v1/word?it=questo`)).json()) as { results: { unitId: string }[] };
    const r = await ctx.request.post(`${BASE}/api/v1/units/${parola.results[0].unitId}/proposals`, {
      headers: { Origin: BASE }, data: { language: 'sdc', text: `[ESEMPIO] ${run()}`, comune: 'Nuoro' },
    });
    expect(r.status()).toBe(422);
    const corpo = await r.json();
    expect(corpo).toMatchObject({ error: 'place_language_mismatch', place: 'Nuoro', language: 'sdc', expected: 'nuorese' });
    expect(corpo.accepted).toContain('nuorese');
    // una lingua ammessa in un comune con più lingue passa
    const ok = await ctx.request.post(`${BASE}/api/v1/units/${parola.results[0].unitId}/proposals`, {
      headers: { Origin: BASE }, data: { language: 'sdn', text: `[ESEMPIO] ${run()}`, comune: 'Olbia' },
    });
    expect(ok.status()).toBe(201);
  } finally {
    await ritiraTutto(ctx).catch(() => {});
    await ctx.close();
  }
});
