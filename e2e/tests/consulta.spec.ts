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

/** Un modo di dire come lo manda il server, dal volume riservato. */
const detto = (text: string, meaning: string, pagina = '73') => ({
  id: `00000000-0000-0000-0000-0000000000${pagina}`, text, language: 'sdc', meaning,
  forms: [{ ...volume(text), credit: { license: 'riservata', sources: [{ name: `e2e-volume, pagina ${pagina}`, url: null }], reviewed: false } }],
  sources: [{ bookTitle: 'e2e-titolo del volume', bookAuthor: 'e2e-autori' }],
});
const DETTI = [detto('e2e-fà la casa', 'e2e Mettere la casa a soqquadro', '73'), detto('e2e-dà l\'intradda', 'e2e Concedere l\'ingresso', '74')];

async function finto(page: Page, archivio: object | number, sayings: object[] = []) {
  await page.route('**/api/v1/phrases', (r) => r.fulfill({ json: { sayings, daily: [] } }));
  await page.route('**/api/v1/me', (r) => r.fulfill({ status: 401, json: {} }));
  await page.route('**/api/v1/comuni', (r) => r.fulfill({ json: COMUNI }));
  await page.route('**/api/v1/archive', (r) => (typeof archivio === 'number' ? r.fulfill({ status: archivio, json: {} }) : r.fulfill({ json: archivio })));
}

const telefono = (page: Page) => (page.viewportSize()?.width ?? 1280) <= 760;
const senzaScorrimentoLaterale = (page: Page) => expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0);
async function vaiAllElenco(page: Page) {
  if (telefono(page)) await page.getByRole('button', { name: 'Lingue', exact: true }).click();
}

test('atlante: mappa, elenco dei paesi, un paese con il confronto, ritorno', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await expect(page.getByRole('group', { name: /Mappa della Sardegna/ })).toBeVisible();
  await expect(page.locator('.mappa .pt')).toHaveCount(4);
  await expect(page.locator('.mappa .pt[data-paese="Sassari"]')).toHaveAttribute('fill', '#6E7331');
  await expect(page.getByText(/voce|voci/i)).toHaveCount(0);
  await vaiAllElenco(page);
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
  await vaiAllElenco(page);
  await page.getByRole('searchbox', { name: 'Trova un paese' }).fill('Orosei');
  await page.getByRole('button', { name: /Orosei.*nessuna parola/ }).click();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima parola' })).toHaveAttribute('href', '/parole/');
});

test('atlante: una ricerca sola fra parole e modi di dire, anche nel significato', async ({ page }) => {
  await finto(page, PIENO, DETTI);
  await page.goto('/atlante/');
  const cerca = page.getByRole('searchbox', { name: 'Cerca una parola o un modo di dire' });
  await cerca.fill('e2e-arbu');
  await expect(page).toHaveURL(/q=e2e-arbu/);
  await expect(page.getByRole('status').filter({ hasText: '1 risultato per «e2e-arbu»: 1 parola' })).toBeVisible();
  await expect(page.locator('.ris .fr-r')).toHaveCount(2);
  await expect(page.locator('.ris').getByRole('button', { name: 'Sorso' })).toBeVisible();
  await expect(page.locator('.mappa .pt')).toHaveCount(3);
  await expect(cerca).toBeFocused();
  await cerca.fill('soqquadro');
  await expect(page.locator('.ris .detti li')).toHaveCount(1);
  await expect(page.locator('.mappa .pt')).toHaveCount(0);
  await expect(page.getByText(/Nessun risultato in Algherese, .* e Sardo campidanese/)).toBeVisible();
  await senzaScorrimentoLaterale(page);
});

test('atlante: il collegamento «parola» dell’Archivio apre la ricerca', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?parola=e2e-albero');
  await expect(page.locator('.ris .parole .it')).toHaveText(/e2e-albero/);
  await expect(page.locator('.ris .parole .it')).toHaveAttribute('href', '/voce/?p=e2e-albero');
});

test('atlante senza paesi: le sette lingue, le zone e il proprio paese da trovare', async ({ page }) => {
  await finto(page, SOLO_VOLUME, DETTI);
  await page.goto('/atlante/');
  await expect(page.locator('.mappa .pt')).toHaveCount(0);
  await expect(page.locator('.mappa .zona-m')).toHaveCount(COMUNI.filter((c) => c.language).length);
  await expect(page.getByText('Zone indicative.')).toBeAttached();
  await vaiAllElenco(page);
  await expect(page.getByRole('heading', { name: '7 lingue' })).toBeVisible();
  await expect(page.locator('.ling li')).toHaveCount(7);
  await expect(page.locator('.ling li').first()).toContainText('2 parole · 2 modi di dire');
  await expect(page.getByText('ancora niente')).toHaveCount(6);
  await expect(page.getByText(/le 2 forme e i 2 modi di dire vengono da fonti scritte/)).toBeVisible();
  await page.getByRole('combobox', { name: 'Trova il tuo paese' }).fill('sorso');
  await page.getByRole('option', { name: /Sorso/ }).click();
  await expect(page.getByRole('heading', { name: 'Sorso', level: 2 })).toBeVisible();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima parola' })).toBeVisible();
  // Le parole senza paese non finiscono nel paese: solo un rimando alla sua lingua.
  await expect(page.locator('.paese .parole')).toHaveCount(0);
  await expect(page.getByText('Il sassarese ha anche 2 parole e 2 modi di dire senza paese.')).toBeVisible();
  await senzaScorrimentoLaterale(page);
});

test('atlante: la zona di una lingua, con parole, modi di dire e fonte detta una volta', async ({ page }) => {
  await finto(page, SOLO_VOLUME, DETTI);
  await page.goto('/atlante/');
  await vaiAllElenco(page);
  await page.locator('.ling').getByRole('button', { name: /Sassarese/ }).click();
  await expect(page).toHaveURL(/lingua=sdc/);
  await expect(page.getByRole('heading', { name: 'Sassarese', level: 2 })).toBeFocused();
  await expect(page.getByText(/non di un paese: la fonte dice la lingua/)).toBeVisible();
  await expect(page.locator('.zona .parole li')).toHaveCount(2);
  await expect(page.getByText(/Fonte di tutte: e2e-titolo del volume, e2e-autori · proprietà riservata/)).toBeVisible();
  await page.getByRole('button', { name: /^Modi di dire/ }).click();
  await expect(page.locator('.detti li')).toHaveCount(2);
  await expect(page.locator('.detti .az').first()).toHaveText(/p\. 7[34]/);
  await expect(page.locator('.detti a').first()).toHaveAttribute('href', /\/frasi\/modo\/\?id=/);
  await page.getByRole('searchbox', { name: /Cerca fra i 2 modi di dire/ }).fill('ingresso');
  await expect(page.locator('.detti li')).toHaveCount(1);
  await senzaScorrimentoLaterale(page);
  await page.getByRole('button', { name: 'Tutte le lingue' }).click();
  await expect(page.getByRole('heading', { name: '7 lingue' })).toBeVisible();
});

test('atlante: una lingua senza niente lo dice e invita ad aggiungere', async ({ page }) => {
  await finto(page, SOLO_VOLUME);
  await page.goto('/atlante/?lingua=sdn');
  await expect(page.getByText('Del gallurese non c\'è ancora nessuna parola né nessun modo di dire.')).toBeVisible();
  await expect(page.getByRole('link', { name: /Aggiungi la prima parola/ })).toHaveAttribute('href', '/parole/');
  await expect(page.locator('.tab, .zona .parole, .detti')).toHaveCount(0);
});

test('atlante: toccare una zona sul telefono lascia sulla mappa, con la riga della lingua', async ({ page }) => {
  test.skip(!telefono(page), 'la riga sotto la mappa esiste solo sul telefono');
  await finto(page, SOLO_VOLUME, DETTI);
  await page.goto('/atlante/');
  await page.locator('.zona-m[data-lingua="sdc"]').first().dispatchEvent('click');
  await expect(page.locator('.striscia')).toContainText('2 parole · 2 modi di dire');
  await page.getByRole('button', { name: 'Vedi le parole del sassarese' }).click();
  await expect(page.getByRole('heading', { name: 'Sassarese', level: 2 })).toBeVisible();
});

test('atlante: il filtro «Cosa» non dice «ancora niente» di una lingua che ha parole', async ({ page }) => {
  await finto(page, PIENO, DETTI);
  await page.goto('/atlante/?cosa=detti');
  await vaiAllElenco(page);
  await expect(page.locator('.ling li').filter({ hasText: 'Sardo logudorese' })).toContainText('nessun modo di dire');
  await expect(page.locator('.ling li').filter({ hasText: 'Gallurese' })).toContainText('ancora niente');
  await page.goto('/atlante/?cosa=detti&lingua=src');
  await expect(page.getByRole('heading', { name: 'Niente con questi filtri' })).toBeVisible();
  await expect(page.getByText('In Sardegna non c\'è ancora nessun modo di dire in sardo logudorese.')).toBeVisible();
  await page.getByRole('button', { name: 'Togli «Modi di dire»' }).click();
  await expect(page.getByRole('heading', { name: 'Sardo logudorese', level: 2 })).toBeVisible();
});

test('atlante: sul telefono «indietro» dalla mappa torna alla mappa', async ({ page }) => {
  test.skip(!telefono(page), 'mappa ed elenco sono due viste solo sul telefono');
  await finto(page, SOLO_VOLUME, DETTI);
  await page.goto('/atlante/');
  await page.locator('.zona-m[data-lingua="sdc"]').first().dispatchEvent('click');
  await page.locator('.zona-m[data-lingua="sdn"]').first().dispatchEvent('click');
  await page.goBack();
  await expect(page).toHaveURL(/lingua=sdc/);
  await expect(page.locator('.striscia')).toContainText('2 parole');
});

test('atlante: filtri senza risultato, con la via d’uscita', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?lingua=tabarchino&provincia=Sassari');
  await expect(page.getByRole('heading', { name: 'Niente con questi filtri' })).toBeVisible();
  await expect(page.getByText('In provincia di Sassari non c\'è ancora nessuna parola in tabarchino.')).toBeVisible();
  await page.getByRole('button', { name: 'Togli «Tabarchino»' }).click();
  await expect(page).not.toHaveURL(/lingua=/);
  await expect(page.getByRole('heading', { name: 'Niente con questi filtri' })).toHaveCount(0);
});

test('atlante: filtri sul telefono nel foglio', async ({ page }) => {
  test.skip(!telefono(page), 'il foglio esiste solo sul telefono');
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await page.getByRole('button', { name: 'Filtri', exact: true }).click();
  const foglio = page.getByRole('dialog', { name: 'Filtri' });
  await foglio.getByRole('button', { name: 'Sardo campidanese' }).click();
  await foglio.getByRole('button', { name: 'Mostra il sardo campidanese' }).click();
  await expect(page.getByRole('heading', { name: 'Sardo campidanese', level: 2 })).toBeVisible();
  await expect(page.getByRole('button', { name: /^Filtri\s*1$/ })).toBeVisible();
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
