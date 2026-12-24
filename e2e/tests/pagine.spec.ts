// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test } from '@playwright/test';

// Pagine senza dati dimostrativi: «Dati aperti», informativa sulla privacy, vecchi indirizzi.

test('dati aperti: fonti e licenze vere, nessun file dimostrativo', async ({ page }) => {
  await page.goto('/dati-aperti/');
  await expect(page.getByRole('heading', { level: 1, name: 'Da dove vengono i dati, e con quale licenza.' })).toBeVisible();
  const main = page.locator('main');
  for (const testo of ['CC BY-SA 4.0', 'AGPL-3.0-or-later', 'Camillo Bellieni', 'Località puntuali', 'openpolis/geojson-italy'])
    await expect(main).toContainText(testo);
  await expect(main.locator('a[href*="demo"]')).toHaveCount(0);
  // niente indirizzi dell'API in pagina: sono quelli che il sito usa per sé
  await expect(main.locator('a[href^="/api/"]')).toHaveCount(0);
  await expect(main).not.toContainText('Leggere i dati in JSON');
  for (const f of ['OFL-Archivo', 'OFL-BodoniModa', 'OFL-IBMPlexMono'])
    expect((await page.request.get(`/fonts/${f}.txt`)).ok()).toBeTruthy();
});

test('privacy: informativa definitiva, raggiungibile dal piè di pagina, con titolare, tempi e le due età', async ({ page }) => {
  await page.goto('/dati-aperti/');
  await page.locator('footer').getByRole('link', { name: 'Privacy', exact: true }).click();
  const main = page.locator('main');
  await expect(main.locator('time')).toHaveAttribute('datetime', '2026-12-24');
  for (const testo of ['Claudio Mocci', 'supporto@limbas.app', 'almeno 14 anni', 'almeno 18 anni', '24 mesi', '30 giorni', '14 giorni', '5 file da 10 MB', 'Scarica i tuoi dati', 'Garante'])
    await expect(main).toContainText(testo);
  for (const bozza of ['BOZZA', 'DA COMPLETARE', 'DA CONFERMARE'])
    await expect(main).not.toContainText(bozza);
});

test('/contribuisci/ è una pagina vera, non un rinvio con la pagina bianca', async ({ page }) => {
  const risposta = await page.goto('/contribuisci/');
  expect(risposta!.status()).toBe(200);
  await expect(page).toHaveURL(/\/contribuisci\/$/);
  await expect(page.getByRole('heading', { name: 'Come puoi aiutare' })).toBeVisible();
  await expect(page.locator('main')).not.toContainText('Redirecting');
  const righe = page.locator('.contrib-p .riga');
  await expect(page.locator('.contrib-p h2.gruppo')).toHaveText(['Parole e frasi', 'Cultura', "Un'app da tradurre", 'Controlla le proposte']);
  await expect(righe).toHaveText([/Traduci le parole/, /Aggiungi una parola/, /Aggiungi un proverbio/, /Aggiungi una poesia/, /Aggiungi una filastrocca o un canto/, /Aggiungi un indovinello/, /Traduci Macondo/, /Diventa curatore/]);
  await expect(righe.locator('.ic svg, .ic img')).toHaveCount(8);
  await expect(righe.nth(0)).toHaveAttribute('href', '/parole/');
  await expect(righe.nth(1)).toHaveAttribute('href', '/parole/aggiungi/');
  await expect(righe.nth(2)).toHaveAttribute('href', '/frasi/aggiungi/');
  await expect(righe.nth(3)).toHaveAttribute('href', '/cultura/aggiungi/poesia/');
  await expect(righe.nth(4)).toHaveAttribute('href', '/cultura/aggiungi/filastrocca/');
  await expect(righe.nth(5)).toHaveAttribute('href', '/cultura/aggiungi/indovinello/');
  await expect(righe.nth(6)).toHaveAttribute('href', '/traduci/');
  await expect(righe.nth(7)).toHaveAttribute('href', '/contribuisci/curatore/');
});

test('vecchi indirizzi: rinvii del server (301, con la query), mai una pagina «Redirecting»', async ({ request }) => {
  const rinvio = async (da: string) => {
    const r = await request.get(da, { maxRedirects: 0 });
    expect(r.status()).toBe(301);
    return r.headers()['location'];
  };
  expect(await rinvio('/voce/')).toBe('/parola/');                                  // senza query niente punto interrogativo
  expect(await rinvio('/voce/?p=casa')).toBe('/parola/?p=casa');
  expect(await rinvio('/voce/?p=casa&aggiungi=1&forma=abc&modo=anche')).toBe('/parola/?p=casa&aggiungi=1&forma=abc&modo=anche');
  expect(await rinvio('/voce/?frase=abc-123')).toBe('/frase/?id=abc-123');
  expect(await rinvio('/voce/?frase=abc-123&aggiungi=1')).toMatch(/^\/frase\/\?(id=abc-123&aggiungi=1|aggiungi=1&id=abc-123)$/);
  for (const slug of ['pane', 'nonna', 'maestrale', 'lucertola', 'buonasera']) {
    expect(await rinvio(`/parola/${slug}/`)).toBe(`/parola/?p=${slug}`);
  }
});

test('vecchi indirizzi: si arriva alla pagina vera, senza pagina bianca', async ({ page }) => {
  await page.goto('/parola/pane/');
  await expect(page).toHaveURL(/\/parola\/\?p=pane$/);
  await expect(page.locator('body')).not.toContainText('Redirecting');
  await page.goto('/voce/?frase=non-esiste');
  await expect(page).toHaveURL(/\/frase\/\?id=non-esiste$/);
});

test('caratteri: serviti da noi, con i pesi veri', async ({ page, baseURL }) => {
  const fuori: string[] = [];
  page.on('request', (r) => { if (/fonts\.(googleapis|gstatic)\.com/.test(r.url())) fuori.push(r.url()); });
  await page.goto('/dati-aperti/');
  const pesi = await page.evaluate(async () => {
    await document.fonts.ready;
    return [...document.fonts].filter((f) => f.family.includes('Archivo')).map((f) => f.weight);
  });
  expect(pesi.length).toBeGreaterThan(0);
  expect(new Set(pesi)).toEqual(new Set(['400 700']));
  expect(fuori, `richieste fuori da ${baseURL}`).toEqual([]);
});
