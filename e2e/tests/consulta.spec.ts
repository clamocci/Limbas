// SPDX-License-Identifier: AGPL-3.0-or-later
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';

// Atlante e Archivio. Le risposte di /api/v1/archive e /api/v1/comuni si simulano con page.route:
// parole e forme sono sintetiche (e2e-…), i comuni con province e coordinate sono quelli veri del seed.

const COMUNI = readFileSync(join(__dirname, '../../data/seed/comuni-sardegna.tsv'), 'utf8')
  .split('\n').slice(1).filter(Boolean)
  .map((r) => r.split('\t'))
  .map((r) => ({ name: r[2], province: r[3], language: r[4] || null, lat: Number(r[5]), lon: Number(r[6]) }));

const f = (text: string, language: string, place: string | null, imported = false) => ({ text, language, place, imported });
/** Una forma dello Standard ortografico, come la manda il server: di proprietà riservata. */
const volume = (text: string) => ({ ...f(text, 'sdc', null, true), credit: { license: 'riservata', sources: [], reviewed: false } });

const PIENO = {
  words: [
    { italian: 'e2e-albero', category: 'nome m', forms: [f('e2e-arburi', 'sdc', 'Sassari'), f('e2e-arburi', 'sdc', 'Sorso'), f('e2e-arbore', 'src', 'Ozieri'), f('e2e-arbure', 'sro', 'Cagliari')] },
    { italian: 'e2e-barca', category: 'nome f', forms: [f('e2e-balca', 'sdc', 'Sassari')] },
    { italian: 'e2e-correre', category: 'verbo', forms: [f('e2e-currì', 'sdc', null, true)] },
    ...Array.from({ length: 34 }, (_, i) => ({ italian: `e2e-parola${String(i).padStart(2, '0')}`, category: 'aggettivo', forms: [f(`e2e-forma${i}`, 'sdc', 'Sassari')] })),
  ],
};
const SOLO_VOLUME = {
  words: [
    { italian: 'e2e-albero', category: 'nome m', forms: [volume('e2e-arburi')] },
    { italian: 'e2e-barca', category: 'nome f', forms: [volume('e2e-balca')] },
  ],
};

async function finto(page: Page, archivio: object | number) {
  await page.route('**/api/v1/me', (r) => r.fulfill({ status: 401, json: {} }));
  await page.route('**/api/v1/comuni', (r) => r.fulfill({ json: COMUNI }));
  await page.route('**/api/v1/archive', (r) => (typeof archivio === 'number' ? r.fulfill({ status: archivio, json: {} }) : r.fulfill({ json: archivio })));
}

const telefono = (page: Page) => (page.viewportSize()?.width ?? 1280) <= 760;
const senzaScorrimentoLaterale = (page: Page) => expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0);
async function vaiAiPaesi(page: Page) {
  if (telefono(page)) await page.getByRole('button', { name: 'Paesi', exact: true }).click();
}

test('atlante: mappa, elenco dei paesi, un paese con il confronto, ritorno', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await expect(page.getByRole('group', { name: /Mappa della Sardegna/ })).toBeVisible();
  await expect(page.locator('.mappa .pt')).toHaveCount(4);
  await expect(page.locator('.mappa .pt[data-paese="Sassari"]')).toHaveAttribute('fill', '#6E7331');
  await expect(page.getByText(/voce|voci/i)).toHaveCount(0);
  await vaiAiPaesi(page);
  await expect(page.getByRole('heading', { name: '4 paesi' })).toBeVisible();
  await page.locator('.pl').getByRole('button', { name: 'Sassari, 36 parole' }).click();
  await expect(page).toHaveURL(/paese=Sassari/);
  await expect(page.getByRole('heading', { name: 'Sassari', level: 2 })).toBeVisible();
  await expect(page.locator('.parole > li')).toHaveCount(30);
  await page.getByRole('button', { name: 'Mostra altre 6 · 30 di 36' }).click();
  await expect(page.locator('.parole > li')).toHaveCount(36);
  await expect(page.getByRole('link', { name: 'e2e-albero', exact: true })).toHaveAttribute('href', '/voce/?p=e2e-albero');
  // «Confronta» solo dove un altro paese ha la parola.
  await expect(page.getByRole('button', { name: /^Confronta «/ })).toHaveCount(1);
  await page.getByRole('button', { name: 'Confronta «e2e-albero»' }).click();
  await expect(page.getByText('Confronta «e2e-albero» con un altro paese · 3 lo hanno')).toBeVisible();
  await expect(page.locator('.due-col .col')).toHaveCount(2);
  await senzaScorrimentoLaterale(page);
  await page.getByRole('button', { name: 'Tutti i paesi' }).click();
  await expect(page.getByRole('heading', { name: '4 paesi' })).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('heading', { name: 'Sassari', level: 2 })).toBeVisible();
});

test('atlante: un comune senza parole invita a mettere la prima', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await vaiAiPaesi(page);
  await page.getByRole('searchbox', { name: 'Trova un paese' }).fill('Orosei');
  await page.getByRole('button', { name: /Orosei.*nessuna parola/ }).click();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima parola' })).toHaveAttribute('href', '/parole/');
});

test('atlante: la ricerca di una parola mostra le forme e i loro paesi', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await page.getByRole('combobox', { name: 'Una parola, per vedere dove si dice' }).fill('e2e-arbu');
  await page.getByRole('option', { name: /e2e-albero/ }).click();
  await expect(page).toHaveURL(/parola=e2e-albero/);
  await expect(page.getByRole('heading', { name: 'e2e-albero', level: 2 })).toBeVisible();
  await expect(page.getByText('3 lingue · 4 paesi')).toBeVisible();
  await expect(page.locator('.gruppi li')).toHaveCount(3);
  await expect(page.locator('.gruppi li').first()).toContainText('Sassari, Sorso');
  await expect(page.getByRole('link', { name: /Apri la pagina di «e2e-albero»/ })).toHaveAttribute('href', '/voce/?p=e2e-albero');
  await senzaScorrimentoLaterale(page);
});

test('atlante: filtri senza risultato, con la via d’uscita', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?lingua=tabarchino&provincia=Sassari');
  await expect(page.getByRole('heading', { name: 'Nessun paese con questi filtri' })).toBeVisible();
  await expect(page.getByText('In provincia di Sassari non c\'è ancora nessuna parola in tabarchino.')).toBeVisible();
  await page.getByRole('button', { name: 'Togli «Tabarchino»' }).click();
  await expect(page).not.toHaveURL(/lingua=/);
  await expect(page.getByRole('heading', { name: 'Nessun paese con questi filtri' })).toHaveCount(0);
});

test('atlante: filtri sul telefono nel foglio', async ({ page }) => {
  test.skip(!telefono(page), 'il foglio esiste solo sul telefono');
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await page.getByRole('button', { name: 'Filtri', exact: true }).click();
  const foglio = page.getByRole('dialog', { name: 'Filtri' });
  await foglio.getByRole('button', { name: 'Sardo campidanese' }).click();
  await foglio.getByRole('button', { name: 'Mostra 1 paese' }).click();
  await expect(page.locator('.mappa .pt')).toHaveCount(1);
  await expect(page.getByRole('button', { name: /^Filtri\s*1$/ })).toBeVisible();
});

test('atlante: finché nessuna forma ha un paese si parte dal proprio', async ({ page }) => {
  await finto(page, SOLO_VOLUME);
  await page.goto('/atlante/');
  await expect(page.getByText(/Intanto ci sono 2 forme in\s+Sassarese prese da un volume, senza paese/)).toBeVisible();
  await expect(page.locator('.mappa .pt')).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Trova il tuo paese' }).fill('sorso');
  await page.getByRole('option', { name: /Sorso/ }).click();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima parola' })).toBeVisible();
  await senzaScorrimentoLaterale(page);
});

test('archivio: ricerca, filtri, paginazione e collegamenti', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/archivio/');
  await expect(page.getByRole('status').filter({ hasText: '37 parole' })).toBeVisible();
  await expect(page.locator('.arc li')).toHaveCount(30);
  await expect(page.getByText(/voce|voci/i)).toHaveCount(0);
  await page.getByRole('button', { name: 'Mostra altre 7 · 30 di 37' }).click();
  await expect(page.locator('.arc li')).toHaveCount(37);
  const cerca = page.getByRole('searchbox', { name: 'Cerca una parola, in italiano o in sardo' });
  await cerca.fill('e2e-arbo');
  await expect(page.locator('.arc li')).toHaveCount(1);
  await expect(cerca).toBeFocused();
  await expect(page.getByRole('link', { name: 'e2e-albero', exact: true })).toHaveAttribute('href', '/voce/?p=e2e-albero');
  await expect(page).toHaveURL(/q=e2e-arbo/);
  if (!telefono(page)) {
    await expect(page.getByRole('link', { name: '«e2e-albero» sulla mappa' })).toHaveAttribute('href', '/atlante/?parola=e2e-albero');
    await cerca.fill('');
    await page.getByRole('checkbox', { name: /Sardo campidanese/ }).check();
    await expect(page.locator('.arc li')).toHaveCount(1);
    await expect(page.locator('.arc .dove')).toHaveText('Cagliari');
  } else {
    await cerca.fill('');
    await page.getByRole('button', { name: 'Filtri', exact: true }).click();
    const foglio = page.getByRole('dialog', { name: 'Filtri' });
    await foglio.getByRole('button', { name: 'Sardo campidanese' }).click();
    await foglio.getByRole('button', { name: 'Mostra 1 parola' }).click();
    await expect(page.locator('.arc li')).toHaveCount(1);
  }
  await senzaScorrimentoLaterale(page);
});

test('archivio: nessun risultato dice cosa togliere', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/archivio/?q=e2e-barca&lingua=tabarchino');
  await expect(page.getByRole('heading', { name: 'Nessuna parola trovata' })).toBeVisible();
  await expect(page.getByText('Nessuna forma in tabarchino somiglia a «e2e-barca».')).toBeVisible();
  await page.getByRole('button', { name: 'Togli «Tabarchino»' }).click();
  await expect(page.locator('.arc li')).toHaveCount(1);
});

test('archivio quasi vuoto: la fonte, e nessun filtro inutile', async ({ page }) => {
  await finto(page, SOLO_VOLUME);
  await page.goto('/archivio/');
  // Come nel mockup, sul telefono la riga sotto il titolo non si mostra.
  const sotto = page.getByText(/Per ora ci sono le 2 forme sassaresi dello Standard ortografico/);
  await (telefono(page) ? expect(sotto).toBeHidden() : expect(sotto).toBeVisible());
  await expect(page.locator('.arc li')).toHaveCount(2);
  await expect(page.locator('.arc .map')).toHaveCount(0);
  if (!telefono(page)) {
    await expect(page.getByRole('heading', { name: 'Lingua' })).toHaveCount(0);
    await expect(page.getByText('Lingua e paese compaiono fra i filtri appena servono')).toBeVisible();
  }
});

for (const pagina of ['/atlante/', '/archivio/'])
  test(`${pagina}: un guasto si dice, non si mostra vuoto`, async ({ page }) => {
    await finto(page, 500);
    await page.goto(pagina);
    await expect(page.getByText('Non riesco a caricare l\'archivio, riprova fra poco.')).toBeVisible();
    await expect(page.locator('.mappa, .arc')).toHaveCount(0);
  });

test('atlante da tastiera: un solo punto nel Tab, frecce fra i punti, fuoco sul paese aperto', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  const punti = page.locator('.mappa .pt');
  await expect(punti).toHaveCount(4);
  await expect(page.locator('.mappa .pt[tabindex="0"]')).toHaveCount(1);
  // Da nord a sud: Sorso, Sassari, Ozieri, Cagliari.
  await page.locator('.mappa .pt[tabindex="0"]').focus();
  await expect(page.locator('.pt[data-paese="Sorso"]')).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(page.locator('.pt[data-paese="Sassari"]')).toBeFocused();
  await page.keyboard.press('End');
  await expect(page.locator('.pt[data-paese="Cagliari"]')).toBeFocused();
  await expect(page.locator('.mappa .pt[tabindex="0"]')).toHaveAttribute('data-paese', 'Cagliari');
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { name: 'Cagliari', level: 2 })).toBeFocused();
  await page.getByRole('button', { name: 'Tutti i paesi' }).click();
  await page.locator('.pl').getByRole('button', { name: /^Sorso,/ }).press('Enter');
  await expect(page.getByRole('heading', { name: 'Sorso', level: 2 })).toBeFocused();
});

test('archivio con 3000 parole: numeri col punto, ricerca, e un luogo che non è un comune', async ({ page }) => {
  const words = Array.from({ length: 3000 }, (_, i) => ({
    italian: `e2e-voce${String(i).padStart(4, '0')}`, category: 'nome m',
    forms: [f(`e2e-forma${i}`, 'sdc', i === 7 ? 'e2e-non-un-comune' : 'Sassari'), f(`e2e-altra${i}`, 'src', 'Ozieri')],
  }));
  await finto(page, { words });
  await page.goto('/archivio/');
  await expect(page.getByRole('status').filter({ hasText: '3.000 parole' })).toBeVisible();
  const cerca = page.getByRole('searchbox', { name: 'Cerca una parola, in italiano o in sardo' });
  await cerca.pressSequentially('e2e-voce0007');
  await expect(page.locator('.arc li')).toHaveCount(1);
  await expect(page).toHaveURL(/q=e2e-voce0007/);
  await page.goto('/archivio/?q=e2e-voce0007&lingua=sdc');
  await expect(page.locator('.arc .fm')).toHaveText('e2e-forma7');
  await expect(page.locator('.arc .dove')).toHaveText('');
  await expect(page.getByText('e2e-non-un-comune')).toHaveCount(0);
});

test('menu: le voci nell\'ordine, con Frasi e proverbi', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/archivio/');
  const voci = await page.locator('.nav-voci a').allTextContents();
  expect(voci.map((v) => v.trim())).toEqual(['Cerca', 'Atlante', 'Frasi e proverbi', 'Archivio', 'Traduci le parole', 'Traduci Macondo', 'Dati aperti']);
});
