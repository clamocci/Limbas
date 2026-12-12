// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type Page } from '@playwright/test';
import { ADMIN, BASE } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';

// «Cultura» S2 sul SERVER VERO (ambiente delle prove): una persona inserisce, il curatore della lingua decide, e cosa vedono gli altri.
// Il giro con risposte finte sta in cultura-contributi.spec.ts: qui nessuna richiesta è finta. Dati inventati, segnati [ESEMPIO].
// Il contributo approvato si toglie alla fine (il curatore lo toglie con un motivo), così le pagine pubbliche tornano com'erano.

const ANNO = new Date().getFullYear();
const scegli = (page: Page, nome: string) => page.locator('label.chip', { hasText: nome }).click();
const comune = async (page: Page, nome: string) => {
  await page.locator('#paese').fill(nome);
  await page.locator('#lista-paesi li', { hasText: nome }).first().click();
};
const conOrigine = { Origin: BASE };

type Mio = { id: string; status: string; title: string };
const mieiContributi = async (page: Page) => ((await (await page.request.get('/api/v1/me/culture')).json()) as { items: Mio[] }).items;
const pubblici = async (page: Page, q: string) => ((await (await page.request.get(`/api/v1/culture/items?section=poesie&q=${encodeURIComponent(q)}`)).json()) as { total: number }).total;

test('dal modulo al pubblico: in revisione non si vede, il curatore decide (non il proprio), motivo del rifiuto, ritiro, regola dei 70 anni', async ({ browser }) => {
  test.setTimeout(240_000);
  const opt = test.info().project.use;
  const tag = Date.now().toString(36).slice(-5) + Math.random().toString(36).slice(2, 5);
  const titolo = `[ESEMPIO] Su entu ${tag}`;
  const autoreNome = `[ESEMPIO] Giuanne Esempiu`;                 // lo stesso nome delle poesie caricate: omonimo, ma di Orani e nato nel 1950

  // ---- chi inserisce (registrato col flusso nuovo), il curatore della lingua e l'amministratore --------------------------------------
  const anna = await (await browser.newContext(opt)).newPage();
  const nick = `Anna ${tag}`;
  await signUp(anna, 'cu', { nickname: nick });
  const adm = await (await browser.newContext(opt)).newPage();
  await signIn(adm, ADMIN, 'Admin E2E');
  const curEmail = uniqueEmail('curcu');
  const cur = await (await browser.newContext(opt)).newPage();
  await signIn(cur, curEmail, `Bruno ${tag}`);
  await invitaCuratore(adm, cur, curEmail, 'nuorese');

  const prima = { poesie: await pubblici(anna, ''), autori: ((await (await anna.request.get('/api/v1/culture/authors')).json()) as { total: number }).total };

  // ---- 1. la poesia: un autore nuovo con lo stesso nome di un altro, protetta (morto da poco) -------------------------------------
  await anna.goto('/cultura/aggiungi/poesia/');
  await expect(anna.locator('#modulo')).toBeVisible();
  await anna.getByLabel('Titolo').fill(titolo);
  await comune(anna, 'Bitti');
  await expect(anna.locator('input[name=lingua][value=nuorese]')).toBeChecked();      // la lingua la propone il paese
  await anna.getByLabel('La poesia', { exact: true }).fill('Su entu passat\nsu entu torrat');
  await anna.getByLabel('In italiano').fill('Il vento passa\nil vento torna');
  await anna.getByLabel('Nome e cognome').fill(autoreNome);
  await expect(anna.locator('#gia')).toBeVisible();                                    // «c'è già un autore così»: i due omonimi del file di prova
  await anna.locator('#autore-paese').fill('Orani');
  await anna.getByLabel('Nato nel').fill('1950');
  await anna.getByLabel('Morto nel').fill('2001');
  await expect(anna.locator('#gia').getByRole('radio', { name: /È un'altra persona/ })).toBeChecked();   // paese e nascita diversi: un altro autore
  await anna.getByLabel('Sono un suo erede').check();
  await anna.getByLabel('Chi sei per lui').fill('figlia');
  await expect(anna.locator('#calcolo')).toHaveText(`${autoreNome} è morto nel 2001: la poesia è protetta fino al 2071.`);
  await scegli(anna, 'Natura');
  await anna.getByLabel('Un quaderno o un manoscritto di famiglia').check();
  await anna.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await anna.getByLabel('Il nome dell\'autore compare con la poesia').check();
  await anna.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(anna).toHaveURL(/\/traduci\/contributi\/\?mandata=cultura$/);
  const riga = anna.locator('#righe-cultura .riga', { hasText: titolo });
  await expect(riga.locator('.stato')).toHaveText('In revisione');
  await expect(riga).toContainText('di [ESEMPIO] Giuanne Esempiu, Orani, nato nel 1950');
  const id = (await mieiContributi(anna)).find((c) => c.title === titolo)!.id;

  // ---- 2. in revisione non esce da nessuna pagina pubblica, né per chi lo ha scritto, né da anonimi ---------------------------------
  expect(await pubblici(anna, tag)).toBe(0);
  expect((await anna.request.get(`/api/v1/culture/${id}`)).status()).toBe(404);
  const anonimo = await (await browser.newContext({ ...opt, storageState: opt.storageState })).newPage();   // solo l'accesso riservato, nessun account
  expect((await anonimo.request.get(`/api/v1/culture/${id}`)).status()).toBe(404);
  expect(await pubblici(anonimo, '')).toBe(prima.poesie);
  await anonimo.goto('/cultura/poesie/');
  await expect(anonimo.locator('#conta')).toHaveText(`${prima.poesie} poesie · le ultime inserite prima`);
  await anonimo.goto('/cultura/poesie/?q=' + tag);
  await expect(anonimo.locator('#stato')).toHaveText('Niente con queste parole o con questi filtri.');
  await anonimo.goto('/cultura/pezzo/?id=' + id);
  await expect(anonimo.locator('#stato')).toContainText('non c\'è');
  expect(((await (await anonimo.request.get('/api/v1/culture/authors')).json()) as { total: number }).total).toBe(prima.autori);
  const sezioni = ((await (await anonimo.request.get('/api/v1/culture')).json()) as { sections: { poesie: number } }).sections;
  expect(sezioni.poesie).toBe(prima.poesie);
  await anonimo.context().close();

  // ---- 3. il curatore: coda, dettaglio, e un contributo che l'ha scritto lui non lo decide -----------------------------------------
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await expect(cur.locator('#coda li', { hasText: titolo })).toHaveCount(1);
  await expect(cur.locator('#coda li', { hasText: titolo })).toContainText(nick);
  await cur.locator('#coda li', { hasText: titolo }).locator('a').click();
  const dati = cur.locator('.rc-dati');
  await expect(dati).toContainText(nick);
  await expect(dati).toContainText('È un erede, figlia');
  await expect(dati).toContainText('e dei suoi eredi fino al 2071');
  await expect(dati).toContainText('CC BY-SA 4.0 e nome dell\'autore');
  await expect(cur.getByText('Autore nuovo')).toBeVisible();
  await expect(cur.getByText('Altri autori con lo stesso nome (2)')).toBeVisible();
  await expect(cur.getByRole('radio', { name: /No, è un'altra persona/ })).toBeChecked();   // mai un'unione in automatico

  // un'altra proposta, scritta dal curatore stesso: la vede, non la decide (né dalla pagina né saltando la pagina)
  await cur.goto('/cultura/aggiungi/filastrocca/');
  await scegli(cur, 'Sardo nuorese');
  await cur.getByLabel('Il testo', { exact: true }).fill(`[ESEMPIO] Sole ${tag}`);
  await cur.getByLabel('In italiano').fill(`[ESEMPIO] Sole ${tag}`);
  await scegli(cur, 'Natura');
  await cur.getByLabel('A voce, non è mai stato scritto').check();
  await cur.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await cur.getByRole('button', { name: 'Aggiungi la filastrocca' }).click();
  await expect(cur).toHaveURL(/mandata=cultura/);
  const sua = (await mieiContributi(cur)).find((c) => c.title.includes(`Sole ${tag}`))!;
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await cur.locator('#coda li', { hasText: `Sole ${tag}` }).locator('a').click();
  await expect(cur.getByText('È un tuo contributo.')).toBeVisible();
  await expect(cur.getByRole('button', { name: 'Approva', exact: true })).toBeDisabled();
  const diNascosto = await cur.request.post(`/api/v1/review/culture/${sua.id}/approve`, { data: {}, headers: conOrigine });
  expect(diNascosto.status()).toBe(403);
  expect(await diNascosto.json()).toMatchObject({ error: 'own_contribution' });
  // il ritiro: chi l'ha inserito la toglie dalla coda
  await cur.goto('/traduci/contributi/');
  await cur.locator('#righe-cultura .riga', { hasText: `Sole ${tag}` }).getByRole('button', { name: 'Ritira la proposta' }).click();
  await expect(cur.locator('#righe-cultura .riga', { hasText: `Sole ${tag}` }).locator('.stato')).toHaveText('Ritirata da te');
  await expect(cur.locator('#righe-cultura .riga', { hasText: `Sole ${tag}` }).getByRole('link', { name: 'Modifica' })).toHaveCount(0);
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await expect(cur.locator('#coda li', { hasText: `Sole ${tag}` })).toHaveCount(0);

  // ---- 4. un rifiuto con motivo: lo legge chi ha inserito, parola per parola ---------------------------------------------------------
  await anna.goto('/cultura/aggiungi/filastrocca/');
  await scegli(anna, 'Sardo nuorese');
  await anna.getByLabel('Il testo', { exact: true }).fill(`[ESEMPIO] Luna ${tag}`);
  await anna.getByLabel('In italiano').fill(`[ESEMPIO] Luna ${tag}`);
  await scegli(anna, 'Natura');
  await anna.getByLabel('A voce, non è mai stato scritto').check();
  await anna.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await anna.getByRole('button', { name: 'Aggiungi la filastrocca' }).click();
  await expect(anna).toHaveURL(/mandata=cultura/);
  const motivo = 'Manca il permesso scritto degli eredi: mandacelo e riprova.';
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await cur.locator('#coda li', { hasText: `Luna ${tag}` }).locator('a').click();
  await cur.getByRole('button', { name: 'Rifiuta', exact: true }).click();
  const ok = cur.locator('.pannello').getByRole('button', { name: 'Rifiuta', exact: true });
  await expect(ok).toBeDisabled();                           // il motivo è obbligatorio
  await cur.getByPlaceholder('Scrivi il motivo').fill(motivo);
  await ok.click();
  await expect(cur.locator('#fatto')).toContainText('Non accettato');
  await anna.goto('/traduci/contributi/');
  const rifiutata = anna.locator('#righe-cultura .riga', { hasText: `Luna ${tag}` });
  await expect(rifiutata.locator('.stato')).toHaveText('Non accettata');
  await expect(rifiutata).toContainText('Il curatore dice: ' + motivo);

  // ---- 5. la regola dei 70 anni sul server: protetta chiede la dichiarazione, libera ammette «un'altra persona» ---------------------
  const corpo = (died: number | null, relation: string) => ({
    kind: 'poesia', title: `[ESEMPIO] Antica ${tag}`, language: 'nuorese', place: 'Bitti', topics: ['natura'], relation, origin: { kind: 'stampata', note: '[ESEMPIO] Un libro del 1900' }, consent: true,
    verses: [{ text: 'Una riga', translation: 'Una riga' }], newAuthor: { name: `[ESEMPIO] Antoni Anticu ${tag}`, place: 'Bitti', born: 1800, ...(died ? { died } : {}) },
  });
  for (const [died, chi] of [[ANNO - 70, 'protetta da 70 anni esatti'], [null, 'senza anno di morte']] as const) {
    const r = await anna.request.post('/api/v1/culture/contributions', { data: corpo(died, 'altro'), headers: conOrigine });
    expect(r.status(), chi).toBe(422);
    expect((await r.json()).error, chi).toBe('rights_required');
  }
  // dal modulo: morto da più di 70 anni, nessuna dichiarazione e «Un'altra persona» proposta; poi ritira
  await anna.goto('/cultura/aggiungi/poesia/');
  await anna.getByLabel('Titolo').fill(`[ESEMPIO] Antica ${tag}`);
  await comune(anna, 'Bitti');
  await anna.getByLabel('La poesia', { exact: true }).fill('Una riga');
  await anna.getByLabel('In italiano').fill('Una riga');
  await anna.getByLabel('Nome e cognome').fill(`[ESEMPIO] Antoni Anticu ${tag}`);
  await anna.locator('#autore-paese').fill('Bitti');
  await anna.getByLabel('Nato nel').fill('1800');
  await anna.getByLabel('Morto nel').fill(String(ANNO - 71));
  await expect(anna.locator('#diritti')).toBeHidden();
  await anna.getByLabel('Un\'altra persona').check();
  await scegli(anna, 'Natura');
  await anna.getByLabel('Stampato o su un sito').check();
  await anna.getByLabel('Dove è stampata').fill('[ESEMPIO] Un libro del 1900');
  await anna.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await anna.getByLabel('Il nome dell\'autore compare con la poesia').check();
  await anna.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(anna).toHaveURL(/mandata=cultura/);
  const libera = anna.locator('#righe-cultura .riga', { hasText: `Antica ${tag}` });
  await expect(libera.locator('.stato')).toHaveText('In revisione');
  await libera.getByRole('button', { name: 'Ritira la proposta' }).click();
  await expect(libera.locator('.stato')).toHaveText('Ritirata da te');
  expect(await pubblici(anna, `Antica ${tag}`)).toBe(0);

  // ---- 6. l'approvazione: la poesia è pubblica, con chi l'ha inserita, e l'autore nuovo è un terzo Giuanne ----------------------------
  await cur.goto('/revisione/cultura/?lingua=nuorese');
  await cur.locator('#coda li', { hasText: titolo }).locator('a').click();
  await cur.getByRole('button', { name: 'Approva', exact: true }).click();
  await expect(cur.locator('#fatto')).toContainText('Pubblicato');
  try {
    await anna.goto('/cultura/poesie/');
    await expect(anna.locator('#conta')).toHaveText(`${prima.poesie + 1} poesie · le ultime inserite prima`);
    await expect(anna.locator('#elenco .cu-el > li').first()).toContainText(titolo);
    await anna.locator('#elenco .cu-el > li a').first().click();
    await expect(anna).toHaveURL(new RegExp(`/cultura/pezzo/\\?id=${id}$`));
    await expect(anna.locator('.dati')).toContainText('Inserita da');
    await expect(anna.locator('.dati')).toContainText(`${nick}, erede dell'autore, figlia`);
    await expect(anna.locator('.dati')).toContainText('Un quaderno o un manoscritto di famiglia');
    await expect(anna.locator('.dati')).toContainText('e dei suoi eredi fino al 2071');
    await expect(anna.locator('.dati')).not.toContainText('Vedi la pagina originale');
    await expect(anna.getByRole('button', { name: 'Segnala un problema' })).toBeVisible();
    // nella pagina del suo autore: una sola poesia, e due omonimi che le altre pagine ci mostrano
    await anna.locator('#autore-nome').click();
    await expect(anna.locator('#meta')).toContainText('Orani');
    await expect(anna.locator('#conta')).toHaveText('1 poesia');
    await expect(anna.locator('#omonimi a')).toHaveCount(2);
    await anna.goto('/cultura/autori/');
    await expect(anna.locator('#conta')).toHaveText(`${prima.autori + 1} autori · in ordine alfabetico`);
    // il contributo approvato non si modifica più dal suo autore, e nell'elenco di chi l'ha scritto è «Pubblicata»
    await anna.goto('/traduci/contributi/');
    await expect(anna.locator('#righe-cultura .riga', { hasText: titolo }).locator('.stato')).toHaveText('Pubblicata');
  } finally {
    // si toglie, con un motivo: le pagine pubbliche tornano a come erano
    const t = await cur.request.post(`/api/v1/review/culture/${id}/remove`, { data: { reason: 'Prova finita: si toglie il contributo inventato.' }, headers: conOrigine });
    expect(t.status()).toBe(204);
  }
  expect(await pubblici(anna, '')).toBe(prima.poesie);
  expect((await anna.request.get(`/api/v1/culture/${id}`)).status()).toBe(404);
});
