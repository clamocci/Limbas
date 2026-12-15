// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type Page } from '@playwright/test';

// «Cultura» S1 sul SERVER VERO (ambiente delle prove): sezioni, poesie con filtri nell'indirizzo, autori omonimi, schede delle curiosità.
// Dati: i testi veri di Deledda (data/cultura) e poesie/autori inventati [ESEMPIO] (e2e/fixtures/cultura-prove), caricati dal global-setup.
// Qui nessuna richiesta è finta: le attese vengono dal server stesso o dai file, non da numeri indovinati.

type Conti = { sections: { filastrocche: number; indovinelli: number; poesie: number; curiosita: number } };
const api = async <T,>(page: Page, path: string) => {
  const r = await page.request.get('/api/v1/' + path);
  expect(r.ok(), path).toBeTruthy();
  return (await r.json()) as T;
};

test('menu e sezioni: le quattro voci, le linguette coi conteggi del server, la sezione aperta segnata', async ({ page }, info) => {
  const { sections: n } = await api<Conti>(page, 'culture');
  await page.goto('/cultura/');
  const nav = page.getByRole('navigation', { name: 'Sezioni di Cultura' });
  await expect(nav.locator('a')).toHaveText(['Tutto', `Filastrocche${n.filastrocche}`, `Indovinelli${n.indovinelli}`, `Poesie${n.poesie}`, `Curiosità${n.curiosita}`]);
  expect(n.poesie).toBe(10);                                             // quattro di prova + l'ode di Pintor Sirigu + le cinque di Wikisource (data/cultura)
  expect(n.filastrocche).toBe(6);
  const nomi = ['Filastrocche', 'Indovinelli', 'Poesie', 'Curiosità'];
  if (info.project.name === 'telefono') {
    await page.getByRole('button', { name: 'Menu' }).click();
    await expect(page.locator('#mp-b-cultura')).toHaveAttribute('aria-expanded', 'true');   // sulle pagine di Cultura il gruppo parte aperto
    await expect(page.locator('#pannello-voci a.mp-cu')).toHaveText(nomi);
    await page.locator('#pannello-voci a.mp-cu', { hasText: 'Poesie' }).click();
  } else {
    await page.locator('#cu-box').hover();
    await expect(page.locator('#cu-menu [role=menuitem] b')).toHaveText(nomi);
    await page.locator('#cu-menu').getByRole('menuitem', { name: /Poesie/ }).click();
  }
  await expect(page).toHaveURL(/\/cultura\/poesie\/$/);
  await expect(nav.locator('a[aria-current=page]')).toContainText('Poesie');
});

test('filastrocche: le cinque nuove di Deledda ci sono tutte, e il filtro piccolo cambia l\'elenco e l\'indirizzo', async ({ page }) => {
  await page.goto('/cultura/filastrocche/');
  await expect(page.locator('#conta')).toHaveText('6 pezzi');
  const elenco = page.locator('#elenco .cu-el');
  for (const t of ['Su candelarju', 'Isperta, isperta, pilu', 'Proghe, proghe', 'Sole, sole', 'Coro, anninnò, anninnò'])
    await expect(elenco.getByText(t, { exact: false }).first()).toBeVisible();
  await expect(page.locator('#sit a')).toHaveText(['Tutte', 'Filastrocche', 'Canti', 'Ninne nanne']);
  await page.getByRole('link', { name: 'Canti' }).click();
  await expect(page).toHaveURL(/\?tipo=canto$/);
  await expect(page.locator('#conta')).toHaveText('1 pezzo');
  await expect(elenco.locator('> li')).toHaveCount(1);
  await page.reload();
  await expect(page.locator('#sit a[aria-current]')).toHaveText('Canti');
  await expect(elenco.locator('> li')).toHaveCount(1);
  // una filastrocca di Deledda si apre, riga per riga, e ha la sua fonte
  await page.goto('/cultura/pezzo/?id=sole-sole');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sole, sole');
  await expect(page.locator('#canto p')).toHaveCount(13);
  await expect(page.locator('#dati')).toContainText('Grazia Deledda');
});

test('poesie: ricerca e filtri lingua, paese e argomento stanno nell\'indirizzo e tornano ricaricando', async ({ page }) => {
  await page.goto('/cultura/poesie/');
  await expect(page.locator('#conta')).toHaveText('10 poesie · le ultime inserite prima');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(10);
  // l'ordine delle lingue lo decide il server: si controlla l'insieme (il sito accorcia «Sardo nuorese» in «Nuorese»)
  const lingue = await page.locator('#f-lingua option').allTextContents();
  expect(lingue[0]).toBe('Tutte');
  expect(lingue.slice(1).sort()).toEqual(['Campidanese', 'Logudorese', 'Nuorese']);
  await page.locator('#f-lingua').selectOption('nuorese');
  await expect(page).toHaveURL(/\?lingua=nuorese$/);
  await expect(page.locator('#conta')).toHaveText('2 poesie · le ultime inserite prima');
  // il menu della lingua non si svuota da solo
  await expect(page.locator('#f-lingua option')).toHaveCount(4);
  await page.locator('#f-argomento').selectOption('natura');
  await expect(page).toHaveURL(/\?lingua=nuorese&argomento=natura$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  await expect(page.locator('#elenco .cu-el b')).toContainText('Su entu');
  await page.reload();
  await expect(page.locator('#f-lingua')).toHaveValue('nuorese');
  await expect(page.locator('#f-argomento')).toHaveValue('natura');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  // il paese
  await page.goto('/cultura/poesie/');
  await page.locator('#f-paese').selectOption('Sanluri');
  await expect(page).toHaveURL(/\?paese=Sanluri$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(1);
  await expect(page.locator('#elenco .cu-el b')).toContainText('Su trigu');
  // testo libero, senza maiuscole né accenti, nei versi e nel nome dell'autore
  await page.goto('/cultura/poesie/');
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('LUNA');
  await expect(page).toHaveURL(/\?q=LUNA$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(3);      // «cun sa luna in tzima», «a sa luna de argiolas» e «Nascit sa luna» dell'ode vera
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('maria');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(3);      // l'autrice di prova, «Sa natividadi de sa V. Maria» e «Deus ti salvet Maria» di Licheri
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('zzzz');
  await expect(page.locator('#stato')).toHaveText('Niente con queste parole o con questi filtri.');
  await page.getByRole('button', { name: 'Togli ricerca e filtri' }).click();
  await expect(page).toHaveURL(/\/cultura\/poesie\/$/);
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(10);
});

test('autori: stesso nome con paese o nascita diversi sono due autori, stessa chiave scritta in un altro modo è lo stesso', async ({ page }) => {
  // nel file «Giuanne Esempiu / Bitti / 1921» è scritto due volte, con maiuscole e spazi diversi: un autore con due poesie; quello di Sanluri è un altro
  await page.goto('/cultura/autori/');
  await expect(page.locator('#conta')).toHaveText('9 autori · in ordine alfabetico');
  await page.getByRole('searchbox', { name: 'Cerca' }).fill('giuanne');
  await expect(page.locator('#elenco .cu-el > li')).toHaveCount(2);
  await page.locator('#elenco .cu-el > li', { hasText: 'Bitti' }).locator('a').first().click();
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Giuanne Esempiu');
  await expect(page.locator('#meta')).toContainText('1921–1998');
  await expect(page.locator('#bio-t')).toContainText('Faceva il pastore');
  await expect(page.locator('#conta')).toHaveText('2 poesie');
  const omonimo = page.locator('#omonimi a');
  await expect(omonimo).toHaveCount(1);
  await expect(omonimo).toContainText('Sanluri · 1950–2015');
  await omonimo.click();
  await expect(page.locator('#meta')).toContainText('Sanluri');
  await expect(page.locator('#conta')).toHaveText('1 poesia');
  await expect(page.locator('#bio')).toBeHidden();                      // niente «Chi era» se la fonte non lo ha
  await expect(page.locator('#omonimi a')).toContainText('Bitti · 1921–1998');
  // dalla poesia all'autore (collegamento vero) e un autore che non c'è
  await page.goto('/cultura/pezzo/?id=esempio-su-trigu');
  await page.locator('#autore-nome').click();
  await expect(page).toHaveURL(/\/cultura\/autore\/\?id=/);
  await page.goto('/cultura/autore/?id=00000000-0000-4000-8000-000000000999');
  await expect(page.locator('#stato')).toHaveText('Questa pagina non c\'è, o non è pubblicata.');
});

test('curiosità: «Gli spauracchi dei bambini» ha dieci schede che si aprono, e dove la fonte tace lo scrive', async ({ page }) => {
  type Fig = { name: string; whenWhere: string | null; looks: string | null; threatens: string | null; quote: unknown };
  const d = await api<{ figures: Fig[] }>(page, 'culture/spauracchi-dei-bambini');
  expect(d.figures).toHaveLength(10);
  const muta = d.figures.findIndex((f) => !f.whenWhere);
  expect(muta, 'almeno una scheda con un campo che la fonte non dice').toBeGreaterThanOrEqual(0);
  await page.goto('/cultura/curiosita/');
  await page.getByRole('link', { name: /Gli spauracchi/ }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Gli spauracchi dei bambini');
  const schede = page.locator('.cu-figs > li');
  await expect(schede).toHaveCount(10);
  await expect(schede.locator('details[open]')).toHaveCount(0);
  const sc = schede.nth(muta);
  await sc.locator('summary').focus();
  await page.keyboard.press('Enter');
  await expect(sc.locator('details')).toHaveAttribute('open', '');
  await expect(sc.locator('dt', { hasText: 'Quando, dove' }).locator('xpath=following-sibling::dd')).toHaveText('La fonte non lo dice.');
  // un'altra scheda con tutto si apre col clic
  const piena = d.figures.findIndex((f) => f.whenWhere && f.looks && f.threatens);
  if (piena >= 0) {
    await schede.nth(piena).locator('summary').click();
    await expect(schede.nth(piena).locator('dd.manca')).toHaveCount(0);
  }
  // senza JavaScript la scheda è un <details>: l'ancora la apre
  await page.goto(page.url().split('#')[0] + `#fig-${muta + 1}`);
  await page.reload();
  await expect(page.locator(`#fig-${muta + 1} details`)).toHaveAttribute('open', '');
});
