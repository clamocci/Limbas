// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type Browser, type BrowserContext, type Page } from '@playwright/test';
import { ADMIN, BASE, gateNuovoUtente, psql } from '../ambiente';
import { signIn } from '../helpers';

// Visite e ricerche sul SERVER VERO dell'ambiente delle prove (le metriche sono accese nel compose, con scrittura ogni secondo):
// chi visita senza account cerca, apre, sceglie; chi amministra lo ritrova in «Numeri», solo come totale. Il server non conta chi
// ha nel nome del browser «headless», «bot» e simili: i contesti usano il nome di un browser comune, quello del progetto.
const ARCHIVIO = '00000000-0000-0000-0000-00000000a002';
const lettere = (n: number) => Array.from({ length: n }, () => 'abcdefghilmnoprstuv'[Math.floor(Math.random() * 19)]).join('');
/** Una parola che non c'è: solo lettere (il server non tiene testi che somigliano a dati personali). */
const INVENTATA = 'zzprova' + lettere(8);

let contesti: BrowserContext[] = [];
let adm: Page;

test.describe.configure({ mode: 'serial' });

/** Un visitatore senza account. Con un numero diverso il browser è un altro, e per il server lo è anche la persona. */
async function visitatore(browser: Browser, numero: number): Promise<{ ctx: BrowserContext; page: Page }> {
  const uso = test.info().project.use;
  const ctx = await browser.newContext({ ...uso, userAgent: `${uso.userAgent} Prova/${numero}` });
  contesti.push(ctx);
  return { ctx, page: await ctx.newPage() };
}

/** Aspetta il segnale `e` mandato dalla pagina e ne ritorna i parametri. */
// `p`: la pagina attesa, quando il segnale della pagina precedente può arrivare in ritardo.
const segnale = (page: Page, e: string, p?: string) => page.waitForResponse((r) => r.url().includes('/api/v1/m?') && new URL(r.url()).searchParams.get('e') === e && (!p || new URL(r.url()).searchParams.get('p') === p))
  .then((r) => { expect(r.status()).toBe(204); return Object.fromEntries(new URL(r.url()).searchParams); });

async function cercaNellaHome(page: Page, testo: string) {
  await page.goto('/');
  const mandato = segnale(page, 'ricerca');
  await page.locator('#q').fill(testo);
  await page.locator('#q').press('Enter');
  expect(await mandato).toMatchObject({ dove: 'home', q: testo });
}

const ricercheNonTrovate = async () => ((await (await adm.request.get('/api/v1/admin/metrics/searches')).json()) as { notFoundTerms: { term: string; visitors: number }[] }).notFoundTerms;

test.beforeAll(async ({ browser }) => {
  test.setTimeout(180_000);
  const c = await browser.newContext(test.info().project.use);
  contesti.push(c);
  adm = await c.newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
});

test.afterAll(async () => { for (const c of contesti) await c.close(); contesti = []; });

test('ciò che si cerca, si apre e si sceglie arriva in «Numeri»; niente cookie, niente memoria nel browser, niente altri siti', async ({ browser }) => {
  test.setTimeout(150_000);
  const parola = psql(`SELECT "Text" FROM limbas.units WHERE "ProjectId" = '${ARCHIVIO}' AND "Active" AND "Text" ~ '^[a-z]{4,}$' ORDER BY "Text" DESC LIMIT 1`);
  expect(parola, 'serve una parola in archivio').not.toBe('');

  const fuori: string[] = [];
  const persone = [await visitatore(browser, 1), await visitatore(browser, 2), await visitatore(browser, 3)];
  const { ctx, page } = persone[0]!;
  ctx.on('request', (r) => { const u = r.url(); if (!u.startsWith(BASE + '/') && !u.startsWith('data:') && !u.startsWith('blob:')) fuori.push(u); });

  // home: la visita con la campagna, che poi sparisce dall'indirizzo
  const visita = segnale(page, 'visita');
  await page.goto('/?da=volantino');
  expect(await visita).toMatchObject({ p: 'home', da: 'volantino' });
  await expect(page).toHaveURL(BASE + '/');

  // una ricerca senza risultato, poi una scheda, poi una lingua nell'Atlante
  await cercaNellaHome(page, INVENTATA);
  await page.goto('/parola/?p=' + parola);
  await expect(page.getByRole('heading', { level: 1, name: parola })).toBeVisible();
  const filtro = segnale(page, 'filtro');
  await page.goto('/atlante/');
  if (test.info().project.name === 'telefono') await page.getByRole('button', { name: 'Lingue', exact: true }).click();
  await page.locator('.ling button', { hasText: 'Sassarese' }).first().click();
  expect(await filtro).toMatchObject({ dove: 'atlante', tipo: 'lingua', v: 'sdc' });

  // la promessa dell'informativa
  expect(await page.evaluate(() => document.cookie)).toBe('');
  expect((await ctx.cookies()).filter((c) => !/limbas_accesso$/.test(c.name))).toEqual([]);
  expect(await page.evaluate(() => [...Object.keys(localStorage), ...Object.keys(sessionStorage)].filter((k) => k !== 'limbas.testata'))).toEqual([]);
  expect(fuori).toEqual([]);

  // con due persone la parola cercata non si vede, con la terza sì
  await cercaNellaHome(persone[1]!.page, INVENTATA);
  await adm.waitForTimeout(2500);   // il server scrive ogni secondo
  expect((await ricercheNonTrovate()).map((t) => t.term)).not.toContain(INVENTATA);
  await cercaNellaHome(persone[2]!.page, INVENTATA);
  await expect.poll(async () => (await ricercheNonTrovate()).find((t) => t.term === INVENTATA)?.visitors, { timeout: 15_000 }).toBe(3);

  // perché la scheda stia fra le più aperte anche dopo le altre prove
  for (let i = 0; i < 40; i++) expect((await ctx.request.get('/api/v1/word?it=' + parola)).status()).toBe(200);
  // una campagna si vede col suo nome da cinque visite in su (sotto sta in «altre»)
  for (let i = 0; i < 5; i++) expect((await ctx.request.get('/api/v1/m?e=visita&p=home&da=volantino')).status()).toBe(204);
  await adm.waitForTimeout(2500);

  // l'ambiente delle prove conta da oggi (sarebbe il «primo giorno», senza ricerche né consultazione): si anticipa l'inizio del conteggio, il resto è vero
  await adm.route('**/api/v1/admin/metrics/visits*', async (r) => { const v = await (await r.fetch()).json(); await r.fulfill({ json: { ...v, countingSince: '2026-09-01' } }); });
  await adm.goto('/amministrazione/?scheda=numeri&periodo=30g');
  const riga = adm.locator('#cercano .nz-az li', { hasText: INVENTATA });
  await expect(riga).toContainText('3 persone');
  await expect(riga.getByRole('link', { name: 'Aggiungi alle parole' })).toHaveAttribute('href', `/parole/aggiungi/?it=${INVENTATA}`);
  await expect(adm.locator('#guardano .nz-tipo', { hasText: 'Parole' }).first()).toContainText(parola);
  await expect(adm.locator('#guardano .nz-tipo', { hasText: 'Lingue scelte' })).toContainText('Sassarese');
  await expect(adm.locator('#arrivano')).toContainText('Volantino');
  const csv = await adm.request.get((await adm.getByRole('link', { name: 'Scarica i numeri (CSV)' }).getAttribute('href'))!);
  expect(csv.status()).toBe(200);
  expect(csv.headers()['content-type']).toContain('text/csv');
  expect(await adm.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1)).toBe(true);
});

test('il segnale passa anche per chi è dentro l\'accesso riservato in sola lettura', async ({ browser }) => {
  const password = gateNuovoUtente('prova-metriche', true);
  const uso = test.info().project.use;
  const ctx = await browser.newContext({ ...uso, storageState: { cookies: [], origins: [] } });
  contesti.push(ctx);
  const page = await ctx.newPage();
  await page.goto('/_accesso/entra?next=/parole/');
  await page.getByLabel('Nome utente').fill('prova-metriche');
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: /Entra/ }).click();
  await expect(page).toHaveURL(/\/parole\/$/);
  const visita = segnale(page, 'visita', 'cultura');   // controlla il 204: un 403 read_only qui farebbe fallire
  await page.goto('/cultura/');
  expect(await visita).toMatchObject({ p: 'cultura' });
});
