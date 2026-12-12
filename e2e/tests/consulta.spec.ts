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
  await page.route('**/api/v1/search**', (r) => r.fulfill({ json: { results: [], total: 0, sayings: [] } }));   // l'elenco delle parole non tradotte: di solito vuoto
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
  await expect(page.locator('.mappa .pt[data-paese="Sassari"]')).toHaveAttribute('fill', '#1B7055');
  await expect(page.locator('main').getByText(/voce|voci/i)).toHaveCount(0);
  await vaiAllElenco(page);
  await expect(page.getByRole('heading', { name: '4 paesi' })).toBeVisible();
  await page.locator('.pl').getByRole('button', { name: /^Sassari, .*37 parole e modi di dire/ }).click();
  await expect(page).toHaveURL(/paese=Sassari/);
  await expect(page.getByRole('heading', { name: 'Sassari', level: 2 })).toBeVisible();
  // Prima parte: le 36 parole segnate a Sassari. Seconda: la parola del sassarese senza paese.
  await expect(page.getByRole('heading', { name: 'Segnate a Sassari · 36' })).toBeVisible();
  await expect(page.locator('.parole').first().locator('> li')).toHaveCount(30);
  await page.getByRole('button', { name: 'Mostra altre 6 · 30 di 36' }).click();
  await expect(page.locator('.parole').first().locator('> li')).toHaveCount(36);
  await expect(page.getByRole('link', { name: 'e2e-albero', exact: true })).toHaveAttribute('href', '/parola/?p=e2e-albero');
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
  await expect(page.getByRole('heading', { name: 'Segnate a Orosei · 0' })).toBeVisible();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima' })).toHaveAttribute('href', '/parole/');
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
  // I punti senza risultato restano, grigi e senza nome; i paesi con un risultato si accendono.
  await expect(page.locator('.mappa .pt')).toHaveCount(4);
  await expect(page.locator('.mappa .pt:not([fill="#B5A68E"])')).toHaveCount(3);
  await expect(page.locator('.mappa .pt[data-paese="Ozieri"]')).toHaveAttribute('fill', '#B5A68E');
  await expect(page.locator('.mappa .lab')).toHaveCount(3);
  await expect(cerca).toBeFocused();
  await cerca.fill('soqquadro');
  await expect(page.locator('.ris .detti li')).toHaveCount(1);
  // Il modo di dire senza paese sta nel paese di riferimento del sassarese.
  await expect(page.locator('.mappa .pt:not([fill="#B5A68E"])')).toHaveCount(1);
  await expect(page.locator('.mappa .pt[data-paese="Sassari"]')).toHaveAttribute('fill', '#1B7055');
  await expect(page.getByText(/Nessun risultato in Algherese, .* e Sardo campidanese/)).toBeVisible();
  await senzaScorrimentoLaterale(page);
});

test('atlante: il collegamento «parola» dell’Archivio apre la ricerca', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?parola=e2e-albero');
  await expect(page.locator('.ris .parole .it')).toHaveText(/e2e-albero/);
  await expect(page.locator('.ris .parole .it')).toHaveAttribute('href', '/parola/?p=e2e-albero');
});

test('atlante con parole solo senza paese: le sette zone, i paesi di riferimento e il proprio paese da trovare', async ({ page }) => {
  await finto(page, SOLO_VOLUME, DETTI);
  await page.goto('/atlante/');
  // Le parole senza paese stanno nel paese di riferimento del sassarese: un punto solo.
  await expect(page.locator('.mappa .pt')).toHaveCount(1);
  await expect(page.locator('.mappa .pt')).toHaveAttribute('data-paese', 'Sassari');
  await expect(page.locator('.mappa .zona-m')).toHaveCount(7);
  await expect(page.locator('#legenda li')).toHaveCount(7);
  await expect(page.getByText('Oggi nessuna parola ha un paese suo')).toBeAttached();
  await expect(page.getByText(/Dch, «Sardinia Language Map», Wikimedia Commons, CC BY-SA 3\.0/)).toBeAttached();
  await vaiAllElenco(page);
  await expect(page.getByRole('heading', { name: '7 lingue' })).toBeVisible();
  await expect(page.locator('.ling li')).toHaveCount(7);
  await expect(page.locator('.ling li').first()).toContainText('2 parole · 2 modi di dire');
  await expect(page.locator('.ling li').first()).toContainText('7 comuni · riferimento: Sassari');
  await expect(page.getByText('ancora niente')).toHaveCount(6);
  await expect(page.getByRole('heading', { name: '1 paese' })).toBeVisible();
  await expect(page.locator('.pl li').first()).toContainText('riferimento del sassarese');
  await page.getByRole('searchbox', { name: 'Trova un paese' }).fill('sorso');
  await page.getByRole('button', { name: /Sorso.*nessuna parola/ }).click();
  await expect(page.getByRole('heading', { name: 'Sorso', level: 2 })).toBeVisible();
  await expect(page.getByRole('link', { name: '+ Aggiungi la prima' })).toBeVisible();
  // Sorso non è il paese di riferimento: le parole senza paese non ci stanno, solo un rimando.
  await expect(page.locator('.paese .parole')).toHaveCount(0);
  await expect(page.getByText('Il sassarese ha anche 2 parole e 2 modi di dire senza paese: stanno a Sassari, il paese di riferimento.')).toBeVisible();
  await senzaScorrimentoLaterale(page);
});

test('atlante senza nessuna parola: il proprio paese da trovare', async ({ page }) => {
  await finto(page, { words: [] });
  await page.goto('/atlante/');
  await expect(page.locator('.mappa .pt')).toHaveCount(0);
  await expect(page.locator('.mappa .zona-m')).toHaveCount(7);
  await vaiAllElenco(page);
  await page.getByRole('combobox', { name: 'Trova il tuo paese' }).fill('sorso');
  await page.getByRole('option', { name: /Sorso/ }).click();
  await expect(page.getByRole('heading', { name: 'Sorso', level: 2 })).toBeVisible();
});

test('atlante: il paese di riferimento ha le due parti, e una parola con paese sta nel paese e nella lingua', async ({ page }) => {
  await finto(page, PIENO, DETTI);
  await page.goto('/atlante/?paese=Sassari');
  await expect(page.getByRole('heading', { name: 'Segnate a Sassari · 36' })).toBeVisible();
  // La parola e2e-correre non ha paese: sta a Sassari, il paese di riferimento del sassarese, con i due modi di dire.
  await expect(page.getByRole('heading', { name: 'Del sassarese, senza paese · 1 parola e 2 modi di dire' })).toBeVisible();
  await expect(page.getByText(/Stanno qui perché Sassari è il paese di riferimento del sassarese/)).toBeVisible();
  await expect(page.getByRole('link', { name: 'e2e-correre' })).toBeVisible();
  await expect(page.getByRole('button', { name: /^Modi di dire/ })).toBeVisible();
  // Sorso ha una parola sua: compare a Sorso e, sempre, nella pagina del sassarese con il paese accanto.
  await page.goto('/atlante/?paese=Sorso');
  await expect(page.getByRole('heading', { name: 'Segnate a Sorso · 1' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'e2e-albero' })).toBeVisible();
  await expect(page.getByText('Il sassarese ha anche 1 parola e 2 modi di dire senza paese: stanno a Sassari')).toBeVisible();
  await page.goto('/atlante/?lingua=sdc');
  await expect(page.locator('.zona .parole li').filter({ hasText: 'e2e-albero' }).locator('.dove')).toHaveText('Sassari, Sorso');
  await expect(page.locator('.zona .parole li').filter({ hasText: 'e2e-correre' })).toHaveCount(1);
});

test('atlante: i paesi di riferimento sono comuni della loro lingua, uno per lingua', async () => {
  const sorgente = readFileSync(join(__dirname, '../../web/src/lib/lingue.ts'), 'utf8');
  const lingue = [...sorgente.matchAll(/code: '(\w+)'.*?riferimento: '([^']+)'/g)].map((m) => ({ code: m[1], rif: m[2] }));
  expect(lingue).toHaveLength(7);
  for (const l of lingue) expect(COMUNI.find((c) => c.name === l.rif)?.language, `${l.rif} per ${l.code}`).toBe(l.code);
  expect(new Set(lingue.map((l) => l.rif)).size).toBe(7);
  // Ogni comune ha una lingua (377 su 377), e La Maddalena è gallurese.
  expect(COMUNI).toHaveLength(377);
  expect(COMUNI.every((c) => c.language)).toBe(true);
  expect(COMUNI.find((c) => c.name === 'La Maddalena')?.language).toBe('sdn');
});

test('atlante: le zone coprono tutte le sette lingue, e al passaggio si evidenzia il bordo della zona intera', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  const zone = page.locator('.mappa .zona-m');
  await expect(zone).toHaveCount(7);
  for (const lingua of ['sdc', 'algherese', 'src', 'tabarchino', 'sdn', 'nuorese', 'sro']) {
    const z = page.locator(`.zona-m[data-lingua="${lingua}"]`);
    await expect(z).toHaveAttribute('d', /^M[\d. ]+Z/);
    await expect(z).toHaveAttribute('aria-label', new RegExp(`, ${COMUNI.filter((c) => c.language === lingua).length} comun`));
  }
  await expect(page.locator('.mappa .bordo')).toHaveCount(0);
  const logudorese = page.locator('.zona-m[data-lingua="src"]');
  await logudorese.dispatchEvent('mouseenter');
  const bordo = page.locator('.mappa .bordo');
  await expect(bordo).toHaveCount(1);
  await expect(bordo).toHaveAttribute('d', (await logudorese.getAttribute('d'))!);
  await expect(bordo).toHaveAttribute('stroke', (await logudorese.getAttribute('data-bordo'))!);
  await expect(page.locator('.mappa .zone')).toHaveClass(/con-su/);
  await expect(page.locator('.zona-m.su')).toHaveCount(1);
  await logudorese.dispatchEvent('mouseleave');
  await expect(page.locator('.mappa .bordo')).toHaveCount(0);
  // Anche con il fuoco da tastiera.
  await page.locator('.zona-m[data-lingua="nuorese"]').focus();
  await expect(page.locator('.mappa .bordo')).toHaveAttribute('stroke', /^#[0-9a-f]{6}$/);
  await expect(page.locator('.zona-m.su')).toHaveAttribute('data-lingua', 'nuorese');
  await page.locator('.zona-m[data-lingua="nuorese"]').blur();
  await expect(page.locator('.mappa .bordo')).toHaveCount(0);
});

/** Una parola in ogni comune, nella lingua del comune: la mappa più affollata possibile. */
const UNA_PER_COMUNE = { words: COMUNI.map((c, i) => ({ italian: `e2e-c${i}`, category: 'nome m', forms: [f(`e2e-f${i}`, c.language ?? 'sro', c.name)] })) };

for (const [nomeScenario, scenario] of [['pochi paesi', PIENO], ['un paese per comune', UNA_PER_COMUNE]] as const) {
  test(`atlante (${nomeScenario}): il nome della zona non tocca nessun punto né nome di paese, in ogni lingua`, async ({ page }) => {
    await finto(page, scenario);
    let visti = 0;
    for (const lingua of ['sdc', 'algherese', 'src', 'tabarchino', 'sdn', 'nuorese', 'sro']) {
      if (telefono(page)) {
        // Sul telefono la pagina di una lingua sta nell'elenco: la mappa resta con la zona toccata.
        await page.goto('/atlante/');
        await page.locator(`.zona-m[data-lingua="${lingua}"]`).first().dispatchEvent('click');
      } else await page.goto(`/atlante/?lingua=${lingua}`);
      await expect(page.locator('.mappa')).toBeVisible();
      const zl = page.locator('.mappa .zl');
      if (!(await zl.count())) continue;
      visti++;
      const nome = await zl.boundingBox();
      expect(nome, lingua).not.toBeNull();
      const tocca = await page.evaluate(() => {
        const z = document.querySelector('.mappa .zl')!.getBoundingClientRect();
        const t = (a: DOMRect, b: DOMRect) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
        return [...document.querySelectorAll('.mappa .pt, .mappa .lab:not(.zl):not(.nascosto)')]
          .filter((e) => t(z, e.getBoundingClientRect())).map((e) => e.getAttribute('data-paese') ?? e.textContent);
      });
      expect(tocca, `la zona «${lingua}» tocca ${tocca.join(', ')}`).toEqual([]);
    }
    // Il nome della zona compare almeno dove c'è posto (con pochi paesi quasi ovunque).
    if (nomeScenario === 'pochi paesi') expect(visti).toBeGreaterThan(0);
  });
}

test('atlante: un paese di riferimento con parole proprie dice «· N sue», e con una sola «· 1 sua»', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/');
  await vaiAllElenco(page);
  // Sassari: e2e-currì senza paese (riferimento) più 36 parole proprie (2 + 34).
  await expect(page.locator('.pl li', { hasText: 'Sassari' }).first()).toContainText('riferimento del sassarese · 36 sue');
  // Un paese che non è di riferimento non porta il conteggio.
  await expect(page.locator('.pl li', { hasText: 'Sorso' }).first()).not.toContainText('sue');
  const una = { words: [
    { italian: 'e2e-a', category: 'nome m', forms: [f('e2e-a1', 'sdc', 'Sassari')] },
    { italian: 'e2e-b', category: 'nome m', forms: [f('e2e-b1', 'sdc', null, true)] },
  ] };
  await page.unroute('**/api/v1/archive');
  await page.route('**/api/v1/archive', (r) => r.fulfill({ json: una }));
  await page.goto('/atlante/');
  await vaiAllElenco(page);
  await expect(page.locator('.pl li', { hasText: 'Sassari' }).first()).toContainText('riferimento del sassarese · 1 sua');
  // Solo parole senza paese: nessun «sue».
  await page.unroute('**/api/v1/archive');
  await page.route('**/api/v1/archive', (r) => r.fulfill({ json: SOLO_VOLUME }));
  await page.goto('/atlante/');
  await vaiAllElenco(page);
  await expect(page.locator('.pl li').first()).not.toContainText('sue');
});

test('atlante: il filtro Provincia guarda i comuni della lingua, e i punti fuori diventano grigi', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?provincia=Sassari');
  const lingue = new Set(COMUNI.filter((c) => c.province === 'Sassari').map((c) => c.language));
  await vaiAllElenco(page);
  await expect(page.getByRole('heading', { name: `${lingue.size} lingue` })).toBeVisible();
  await expect(page.locator('.ling li')).toHaveCount(lingue.size);
  await expect(page.locator('.pl li')).toHaveCount(3);
  await expect(page.locator('.mappa .pt[data-paese="Sassari"]')).toHaveAttribute('fill', '#1B7055');
  await expect(page.locator('.mappa .pt[data-paese="Cagliari"]')).toHaveAttribute('fill', '#B5A68E');
  // Una lingua della provincia che non ha niente: la sua zona resta piena (le altre si schiariscono).
  const piena = (l: string) => page.locator(`.zona-m[data-lingua="${l}"]`).getAttribute('fill');
  expect(await piena('sro')).not.toBe('#E8D838');
  expect(await piena('sdc')).toBe('#8DD0B5');
});

test('atlante: il nome del paese aperto sulla mappa c\'è sempre, e i punti vicini non si sovrappongono', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/atlante/?paese=Sorso');
  // Sassari e Sorso sono vicini: il nome di Sorso (aperto) non si nasconde mai, quello dell'altro può farlo.
  await expect(page.locator('.mappa .lab', { hasText: 'Sorso' })).not.toHaveClass(/nascosto/);
  const nascosti = page.locator('.mappa .lab.nascosto');
  for (let i = 0; i < await nascosti.count(); i++) {
    const nome = (await nascosti.nth(i).textContent())!;
    // Un nome nascosto compare al fuoco sul suo punto.
    await expect(nascosti.nth(i)).toHaveCSS('opacity', '0');
    await page.locator(`.mappa .pt[data-paese="${nome}"]`).focus();
    await expect(nascosti.nth(i)).toHaveCSS('opacity', '1');
  }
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
  await expect(page.getByText(/Fonte di tutte: e2e-titolo del volume, e2e-autori · con il permesso/)).toBeVisible();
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
  await expect(page.locator('main').getByText(/voce|voci/i)).toHaveCount(0);
  await page.getByRole('button', { name: 'Mostra altre 7 · 30 di 37' }).click();
  await expect(page.locator('.arc li')).toHaveCount(37);
  const cerca = page.getByRole('searchbox', { name: 'Cerca una parola, in italiano o in sardo' });
  await cerca.fill('e2e-arbo');
  await expect(page.locator('.arc li')).toHaveCount(1);
  await expect(cerca).toBeFocused();
  await expect(page.getByRole('link', { name: 'e2e-albero', exact: true })).toHaveAttribute('href', '/parola/?p=e2e-albero');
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

test('archivio: una parola tradotta altrove ma nascosta dal filtro lo dice, senza «non c\'è»', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/archivio/?q=e2e-barca&lingua=tabarchino');
  await expect(page.getByRole('heading', { name: 'Nessuna parola con questi filtri' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Ci sono, ma non con questi filtri' })).toBeVisible();
  await expect(page.locator('.arc li').filter({ hasText: 'e2e-barca' })).toContainText("c'è, ma non in tabarchino");
  await expect(page.getByRole('link', { name: 'Come si dice da te?' })).toHaveAttribute('href', '/parola/?p=e2e-barca&aggiungi=1');
  await expect(page.getByText('non è ancora nell\'elenco')).toHaveCount(0);
  await expect(page.getByRole('link', { name: '+ Aggiungila in Traduci le parole' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Togli «Tabarchino»' }).click();
  await expect(page.locator('.arc li')).toHaveCount(1);
  await senzaScorrimentoLaterale(page);
});

const NON_TRADOTTE = [
  { italian: 'e2e-dispiacere', category: 'verbo', forms: [] },
  { italian: 'e2e-dispiaceri', category: 'nome m', forms: [] },
  { italian: 'e2e-barca', category: 'nome f', forms: [{ text: 'e2e-balca', language: 'sdc' }] },   // tradotta: sta fra i risultati, non fra le non tradotte
  { italian: 'e2e-spiacere', category: 'verbo', forms: [] },
];

test('archivio: una parola dell\'elenco senza forme si trova, con l\'invito a tradurla', async ({ page }) => {
  await finto(page, PIENO);
  await page.route('**/api/v1/search**', (r) => r.fulfill({ json: { results: NON_TRADOTTE, total: 4, sayings: [] } }));
  await page.goto('/archivio/?q=e2e-dispiac');
  await expect(page.getByRole('heading', { name: 'Ci sono, ma nessuno le ha ancora tradotte' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Non ancora tradotte' })).toBeVisible();
  await expect(page.getByText('Sono nell\'elenco delle parole italiane, ma ancora nessuno ha scritto come si dicono in Sardegna.')).toBeVisible();
  await expect(page.getByText('senza una forma in sardo')).toHaveCount(0);
  const righe = page.locator('.arc li');
  await expect(righe).toHaveCount(3);                                     // le tre senza forme: la barca, tradotta, non è fra loro
  await expect(righe.first()).toContainText('e2e-dispiacere');
  await expect(righe.first().getByRole('link', { name: 'Come si dice da te?' })).toHaveAttribute('href', '/parola/?p=e2e-dispiacere&aggiungi=1');
  await expect(page.getByText('Nessuna parola trovata')).toHaveCount(0);
  await expect(page.getByRole('link', { name: '+ Aggiungila in Traduci le parole' })).toHaveCount(0);
  await senzaScorrimentoLaterale(page);
});

test('archivio: con una sola parola non tradotta la frase è al singolare', async ({ page }) => {
  await finto(page, PIENO);
  await page.route('**/api/v1/search**', (r) => r.fulfill({ json: { results: [NON_TRADOTTE[0]], total: 1, sayings: [] } }));
  await page.goto('/archivio/?q=e2e-dispiacere');
  await expect(page.getByRole('heading', { name: 'C\'è, ma nessuno l\'ha ancora tradotta' })).toBeVisible();
  await expect(page.getByText('È nell\'elenco delle parole italiane, ma ancora nessuno ha scritto come si dice in Sardegna.')).toBeVisible();
  await expect(page.getByText('senza una forma in sardo')).toHaveCount(0);
});

test('archivio: con risultati tradotti le non tradotte stanno sotto, la parola esatta per prima', async ({ page }) => {
  await finto(page, PIENO);
  await page.route('**/api/v1/search**', (r) => r.fulfill({ json: { results: [
    { italian: 'e2e-alberello', category: 'nome m', forms: [] }, { italian: 'e2e-albero', category: 'nome m', forms: [] }, { italian: 'e2e-alberi', category: 'nome m', forms: [] }], total: 3, sayings: [] } }));
  await page.goto('/archivio/?q=e2e-albero');
  await expect(page.locator('.arc li').filter({ hasText: 'e2e-arburi' })).toHaveCount(1);
  const gruppo = page.locator('.arc-gruppo-box');
  await expect(gruppo.getByRole('heading', { name: 'Non ancora tradotte' })).toBeVisible();
  await expect(gruppo.locator('li')).toHaveCount(2);                      // «e2e-albero» è già tradotta (nome m): non si ripete
  await expect(gruppo.locator('li').first()).toContainText('e2e-alberello');
});

test('archivio: una parola che non è nell\'elenco lo dice e porta al modulo «Aggiungi una parola» con la parola già scritta', async ({ page }) => {
  await finto(page, PIENO);
  await page.goto('/archivio/?q=e2e-xyzzy');
  await expect(page.getByRole('heading', { name: 'Nessuna parola trovata' })).toBeVisible();
  await expect(page.getByText('«e2e-xyzzy» non è ancora nell\'elenco delle parole.')).toBeVisible();
  await expect(page.getByRole('link', { name: '+ Aggiungila in Traduci le parole' })).toHaveCount(0);
  await expect(page.getByText('Manca una parola?')).toBeVisible();
  await expect(page.getByRole('link', { name: '+ Aggiungi «e2e-xyzzy»' })).toHaveAttribute('href', '/parole/aggiungi/?forma=e2e-xyzzy');
});

test('archivio: se la ricerca delle non tradotte fallisce non dice mai «non c\'è»', async ({ page }) => {
  await finto(page, PIENO);
  await page.route('**/api/v1/search**', (r) => r.abort());
  await page.goto('/archivio/?q=e2e-xyzzy');
  await expect(page.getByRole('heading', { name: 'Nessuna parola trovata' })).toBeVisible();
  await expect(page.getByText('non è ancora nell\'elenco')).toHaveCount(0);
  await page.waitForTimeout(600);
  await expect(page.getByText('non è ancora nell\'elenco')).toHaveCount(0);
  await expect(page.getByText('Manca una parola?')).toHaveCount(0);       // con la ricerca guasta non si sa se la parola c'è: niente invito
  await expect(page.locator('.arc li')).toHaveCount(0);
});

test('archivio: digitando, vale l\'ultima ricerca e non una risposta arrivata tardi', async ({ page }) => {
  await finto(page, PIENO);
  await page.route('**/api/v1/search**', async (r) => {
    const q = new URL(r.request().url()).searchParams.get('q');
    if (q === 'e2e-ab') await new Promise((ok) => setTimeout(ok, 700));
    await r.fulfill({ json: { results: [{ italian: q === 'e2e-ab' ? 'e2e-vecchia' : 'e2e-nuova', category: 'nome f', forms: [] }], total: 1, sayings: [] } });
  });
  await page.goto('/archivio/');
  const cerca = page.getByRole('searchbox', { name: 'Cerca una parola, in italiano o in sardo' });
  await cerca.fill('e2e-ab');
  await page.waitForTimeout(300);
  await cerca.fill('e2e-abc');
  await expect(page.getByRole('link', { name: 'e2e-nuova', exact: true })).toBeVisible();
  await page.waitForTimeout(900);
  await expect(page.getByRole('link', { name: 'e2e-vecchia', exact: true })).toHaveCount(0);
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

test('menu: voci nell\'ordine Parole, Frasi, Atlante, Cultura, Contribuisci, Il progetto e «Contribuisci» con sei azioni più Macondo', async ({ page }, info) => {
  await finto(page, PIENO);
  await page.goto('/archivio/');
  const voci = await page.locator('.nav-voci > a, .nav-voci > .cu-voce > a').allTextContents();
  expect(voci.map((v) => v.trim())).toEqual(['Parole', 'Frasi e proverbi', 'Atlante', 'Cultura']);   // «Contribuisci» e «Il progetto» sono bottoni con tendina
  await expect(page.locator('.nav-voci > a', { hasText: 'Cerca' })).toHaveCount(0);
  // «Dati aperti» non è nella barra
  const nomi = ['Traduci le parole', 'Aggiungi una parola', 'Aggiungi un proverbio', 'Aggiungi una poesia', 'Aggiungi una filastrocca o un canto', 'Aggiungi un indovinello', 'Traduci Macondo', 'Diventa curatore', 'Tutti i modi di contribuire'];
  const tutte = await page.locator('#contrib-menu [role=menuitem] b, #contrib-menu a.tutti').allTextContents();
  expect(tutte.map((v) => v.trim())).toEqual(nomi);
  // le voci nuove: testo e indirizzo
  for (const [nome, href] of [['Aggiungi una poesia', '/cultura/aggiungi/poesia/'], ['Aggiungi una filastrocca o un canto', '/cultura/aggiungi/filastrocca/'], ['Aggiungi un indovinello', '/cultura/aggiungi/indovinello/']]) {
    const voce = page.locator('#contrib-menu [role=menuitem]', { hasText: nome });
    await expect(voce).toHaveAttribute('href', href);
    await expect(voce.locator('svg')).toHaveCount(1);
  }
  // l'ordine della barra: Cultura e Contribuisci uno dopo l'altro, prima di «Il progetto»
  const ordine = await page.locator('.nav-voci > a, .nav-voci > span > a, .nav-voci > span > button.nav-btn').evaluateAll((e) => e.map((x) => x.textContent!.trim()));
  expect(ordine).toEqual(['Parole', 'Frasi e proverbi', 'Atlante', 'Cultura', 'Contribuisci', 'Il progetto']);
  await expect(page.locator('.nav-voci').getByText('Dati aperti')).toHaveCount(0);
  await expect(page.locator('footer').getByRole('link', { name: 'Dati aperti' })).toHaveAttribute('href', '/dati-aperti/');
  // la voce attiva è «Parole»
  await expect(page.locator('.nav-voci a[style*="color:#1C1A17"]')).toHaveText('Parole');
  if (info.project.name !== 'telefono') return;
  // telefono: il pannello ha le voci nello stesso ordine e, sotto «Contribuisci», le azioni in due gruppi senza descrizioni
  await page.getByRole('button', { name: 'Menu' }).click();
  const pannello = page.locator('#pannello-voci');
  await expect(pannello.locator('a')).toHaveText(['Parole', 'Frasi e proverbi', 'Atlante', 'Tutta la Cultura', 'Filastrocche', 'Indovinelli', 'Poesie', 'Curiosità', 'Traduci le parole', 'Aggiungi una parola', 'Aggiungi un proverbio', 'Aggiungi una poesia', 'Aggiungi una filastrocca o un canto', 'Aggiungi un indovinello', 'Traduci Macondo', 'Diventa curatore', 'Tutti i modi di contribuire', 'Chi siamo', 'Contattaci']);
  await expect(pannello.locator('.mp-gb')).toHaveText(['Cultura', 'Contribuisci', 'Il progetto']);
  await expect(pannello.locator('.mp-sg:not(.mp-sg-vuota)')).toHaveText(['Parole e frasi', 'Cultura', 'Controlla le proposte']);
});

test('menu Contribuisci: i gruppi sono role=group con il nome dell\'etichetta e dentro hanno le loro voci', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono le azioni stanno nel pannello ☰');
  await finto(page, PIENO);
  await page.goto('/archivio/');
  await page.locator('#contrib-btn').click();
  const menu = page.locator('#contrib-menu');
  await expect(menu.locator('[role=presentation]')).toHaveCount(0);
  for (const [nome, voce] of [['Parole e frasi', 'Traduci le parole'], ['Cultura', 'Aggiungi una poesia']]) {
    const gruppo = menu.getByRole('group', { name: nome });
    await expect(gruppo).toBeVisible();
    await expect(gruppo.getByRole('menuitem', { name: new RegExp(voce) })).toBeVisible();
  }
});

test('menu Contribuisci: mouse, clic, tastiera ed Esc', async ({ page }, info) => {
  test.skip(info.project.name !== 'computer', 'sul telefono le azioni stanno nel pannello ☰');
  await finto(page, PIENO);
  await page.goto('/archivio/');
  const btn = page.locator('#contrib-btn'), menu = page.locator('#contrib-menu');
  await expect(menu).toBeHidden();
  await expect(btn).toHaveAttribute('aria-expanded', 'false');
  // mouse: si apre al passaggio, si chiude quando il mouse se ne va
  await btn.hover();
  await expect(menu).toBeVisible();
  await expect(btn).toHaveAttribute('aria-expanded', 'true');
  await page.mouse.move(300, 500);
  await expect(menu).toBeHidden();
  // clic: apre, un secondo clic chiude
  await btn.click();
  await expect(menu).toBeVisible();
  await page.mouse.move(300, 500);
  await expect(menu).toBeVisible();                       // aperto da un clic resta
  await btn.click();
  await expect(menu).toBeHidden();
  // tastiera: Invio apre sulla prima voce, frecce, Esc chiude e il fuoco torna al bottone
  await btn.focus();
  await page.keyboard.press('Enter');
  await expect(menu.getByRole('menuitem', { name: /Traduci le parole/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Aggiungi una parola/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Aggiungi un proverbio/ })).toBeFocused();
  // le frecce seguono l'ordine di lettura: prima la colonna «Parole e frasi», poi «Cultura», poi Macondo
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Aggiungi una poesia/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Aggiungi una filastrocca o un canto/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Aggiungi un indovinello/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Traduci Macondo/ })).toBeFocused();
  await page.keyboard.press('ArrowDown');
  await expect(menu.getByRole('menuitem', { name: /Diventa curatore/ })).toBeFocused();
  await page.keyboard.press('End');
  await expect(menu.getByRole('menuitem', { name: 'Tutti i modi di contribuire' })).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();
  await expect(btn).toBeFocused();
  // Tab fuori dal menu lo chiude (il mouse non è più sopra la tendina)
  await page.mouse.move(300, 500);
  await page.keyboard.press('ArrowUp');
  await expect(menu).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(menu).toBeHidden();
  // l'ultima voce porta alla pagina
  await btn.click();
  await menu.getByRole('menuitem', { name: 'Tutti i modi di contribuire' }).click();
  await expect(page).toHaveURL(/\/contribuisci\/$/);
  await expect(btn).toHaveClass(/attiva/);
});

test('sigle: ogni forma dell\'elenco porta quella della sua lingua e la parola lunga non si spezza', async ({ page }) => {
  await finto(page, { words: [{ italian: 'accompagnare', category: 'verbo', forms: [f('accumpagnare', 'src', null), f('accompagnà', 'sdc', null)] }] });
  await page.goto('/archivio/');
  await expect(page.locator('.arc li')).toHaveCount(1);
  await expect(page.locator('.arc li .sg')).toHaveText(['SAS', 'LOG']);
  await expect(page.locator('.arc li .sg').first()).toHaveAttribute('title', 'Sassarese');
  if (!telefono(page)) await expect(page.locator('#colonna .cb .sg').first()).toBeVisible();
  // «accompagnare» sta su una riga sola (170 px di colonna, mai spezzato dentro la parola)
  const lem = page.locator('.arc .lem');
  const alt = await lem.evaluate((e) => (e as HTMLElement).getBoundingClientRect().height);
  const riga = await lem.evaluate((e) => parseFloat(getComputedStyle(e).lineHeight) || 24);
  expect(alt).toBeLessThanOrEqual(riga * 1.5);
  expect(await lem.evaluate((e) => getComputedStyle(e).overflowWrap)).not.toBe('anywhere');
});
