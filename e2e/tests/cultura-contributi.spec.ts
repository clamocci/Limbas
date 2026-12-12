// SPDX-License-Identifier: AGPL-3.0-or-later
import { expect, test, type Page } from '@playwright/test';
import { AUTORI, installaCulturaFinta } from '../helpers/cultura-finto';
import { installaContributiFinti, type Stato } from '../helpers/cultura-contributi-finto';

// «Cultura», fase S2 (le persone inseriscono, il curatore approva). Il server è finto (helpers/cultura-contributi-finto.ts, forme del contratto, dati [ESEMPIO]):
// le pagine si provano sul contratto, e nessuna richiesta arriva al server vero. Il giro con il server vero sta in cultura-contributi-reale.spec.ts.

const ANNO = new Date().getFullYear();
let stato: Stato;

test.beforeEach(async ({ page }) => {
  await installaCulturaFinta(page);
  stato = await installaContributiFinti(page);
});
test.afterEach(() => stato.ripristina());

const scegli = (page: Page, nome: string) => page.locator('label.chip', { hasText: nome }).click();
const comune = async (page: Page, nome: string) => {
  await page.locator('#paese').fill(nome);
  await page.locator('#lista-paesi li', { hasText: nome }).first().click();
};

/** Una poesia di un autore nuovo, protetta (morto nel 1998), scritta da un erede. */
async function scriviPoesia(page: Page, opz: { nome?: string; paese?: string; nato?: string; morto?: string } = {}) {
  await page.goto('/cultura/aggiungi/poesia/');
  await expect(page.locator('#modulo')).toBeVisible();
  await page.getByLabel('Titolo').fill('[ESEMPIO] Su entu');
  await comune(page, 'Bitti');
  await expect(page.locator('input[name=lingua][value=nuorese]')).toBeChecked();      // la lingua la propone il paese
  await page.getByLabel('La poesia', { exact: true }).fill('Su entu passat\nsu entu torrat');
  await page.getByLabel('In italiano').fill('Il vento passa\nil vento torna');
  await page.getByLabel('Nome e cognome').fill(opz.nome ?? '[ESEMPIO] Peppe Nuovu');
  await page.locator('#autore-paese').fill(opz.paese ?? 'Bitti');
  await page.getByLabel('Nato nel').fill(opz.nato ?? '1921');
  await page.getByLabel('Morto nel').fill(opz.morto ?? '1998');
  await page.getByLabel('Sono un suo erede').check();
  await page.getByLabel('Chi sei per lui').fill('nipote');
  await scegli(page, 'Natura');
  await scegli(page, 'Casa e famiglia');
  await page.getByLabel('Un quaderno o un manoscritto di famiglia').check();
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await page.getByLabel('Il nome dell\'autore compare con la poesia').check();
}

test('scelta del tipo: tre strade, e gli inviti delle sezioni portano ai moduli veri', async ({ page }) => {
  await page.goto('/cultura/aggiungi/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Cosa vuoi aggiungere?');
  await expect(page.locator('.cu-scelta a')).toHaveCount(3);
  await expect(page.locator('.cu-scelta a b')).toHaveText(['Poesia', 'Filastrocca, canto o ninna nanna', 'Indovinello']);
  await page.getByRole('link', { name: /Indovinello/ }).click();
  await expect(page).toHaveURL(/\/cultura\/aggiungi\/indovinello\/$/);

  await page.goto('/cultura/');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/');
  await page.goto('/cultura/poesie/');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/poesia/');
  await page.goto('/cultura/filastrocche/');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/filastrocca/');
  await page.goto('/cultura/indovinelli/');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/indovinello/');
  await page.goto('/cultura/autori/');
  await expect(page.locator('#invito-a')).toHaveAttribute('href', '/cultura/aggiungi/poesia/');
  await page.goto(`/cultura/autore/?id=${AUTORI[0].id}`);
  await expect(page.locator('#invito-a')).toHaveAttribute('href', `/cultura/aggiungi/poesia/?autore=${AUTORI[0].id}`);
  await expect(page.locator('#invito-a')).toContainText('Aggiungi una poesia di [ESEMPIO] Giuanne Esempiu');
});

test('«Aggiungi una poesia di <autore>» parte con l\'autore già scelto', async ({ page }) => {
  await page.goto(`/cultura/aggiungi/poesia/?autore=${AUTORI[0].id}`);
  await expect(page.getByLabel('Nome e cognome')).toHaveValue('[ESEMPIO] Giuanne Esempiu');
  await expect(page.getByLabel('Nato nel')).toHaveValue('1921');
  await expect(page.getByLabel('Morto nel')).toHaveValue('1998');
  await expect(page.locator('#riga-chi-era')).toBeHidden();      // di un autore esistente «chi era» c'è già
  await expect(page.locator('#gia input[type=radio]:checked')).toHaveCount(1);
});

test('poesia: dal modulo a «I miei contributi» in revisione, con la forma del contratto', async ({ page }) => {
  await scriviPoesia(page);
  await expect(page.locator('#diritti')).toBeVisible();
  await expect(page.locator('#calcolo')).toHaveText('[ESEMPIO] Peppe Nuovu è morto nel 1998: la poesia è protetta fino al 2068.');
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/\/traduci\/contributi\/\?mandata=cultura$/);
  await expect(page.getByText('Grazie, è arrivata.')).toBeVisible();
  const riga = page.locator('#righe-cultura .riga');
  await expect(riga).toHaveCount(1);
  await expect(riga).toContainText('[ESEMPIO] Su entu');
  await expect(riga.locator('.stato')).toHaveText('In revisione');
  await expect(riga).toContainText('di [ESEMPIO] Peppe Nuovu, Bitti, nato nel 1921');

  const c = stato.invii[0].corpo;
  expect(c).toMatchObject({
    kind: 'poesia', title: '[ESEMPIO] Su entu', language: 'nuorese', place: 'Bitti', topics: ['natura', 'casa-famiglia'], relation: 'erede', relationWord: 'nipote',
    origin: { kind: 'quaderno' }, consent: true,
    verses: [{ text: 'Su entu passat', translation: 'Il vento passa' }, { text: 'su entu torrat', translation: 'il vento torna' }],
    newAuthor: { name: '[ESEMPIO] Peppe Nuovu', place: 'Bitti', born: 1921, died: 1998 },
  });
  expect(c).not.toHaveProperty('authorId');
  expect(c).not.toHaveProperty('rightsFree');
});

test('la regola dei 70 anni: libera, ancora protetta, anno di morte mancante', async ({ page }) => {
  await page.goto('/cultura/aggiungi/poesia/');
  const altra = page.getByLabel('Un\'altra persona');
  await page.getByLabel('Nome e cognome').fill('[ESEMPIO] Antoni Anticu');
  await page.getByLabel('Nato nel').fill('1800');

  // anno di morte vuoto: non libera, la dichiarazione c'è e «un'altra persona» no
  await expect(page.locator('#diritti')).toBeVisible();
  await expect(page.locator('#calcolo')).toContainText('Senza l\'anno di morte');
  await expect(altra).toBeHidden();

  // morto esattamente 70 anni fa: ancora protetta
  await page.getByLabel('Morto nel').fill(String(ANNO - 70));
  await expect(page.locator('#calcolo')).toContainText(`protetta fino al ${ANNO}`);
  await expect(altra).toBeHidden();

  // morto da più di 70 anni: libera, niente dichiarazione, «un'altra persona» ammessa
  await page.getByLabel('Morto nel').fill(String(ANNO - 71));
  await expect(page.locator('#diritti')).toBeHidden();
  await expect(altra).toBeVisible();
  await altra.check();

  // se poi l'anno cambia e la poesia torna protetta, la risposta non ammessa si toglie e lo si dice
  await page.getByLabel('Morto nel').fill('1998');
  await expect(altra).toBeHidden();
  await expect(altra).not.toBeChecked();
  await expect(page.locator('#err-relazione')).toContainText('morti da più di 70 anni');
});

test('errori accanto ai campi, leggibili dal lettore di schermo, e il focus va al primo', async ({ page }) => {
  await page.goto('/cultura/aggiungi/poesia/');
  await page.getByLabel('La poesia', { exact: true }).fill('Una riga\nDue righe');
  await page.getByLabel('In italiano').fill('Una sola');
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page.locator('#err-traduzione')).toHaveText('Il testo ha 2 righe e la traduzione 1: una riga in italiano per ogni riga.');
  await expect(page.locator('#err-traduzione')).toHaveAttribute('role', 'alert');
  await expect(page.locator('#traduzione')).toHaveAttribute('aria-invalid', 'true');
  await expect(page.locator('#traduzione')).toHaveAttribute('aria-describedby', /err-traduzione/);
  for (const id of ['err-lingua', 'err-autore-nome', 'err-autore-nato', 'err-relazione', 'err-argomenti', 'err-origine', 'err-consenso', 'err-nome-autore'])
    await expect(page.locator('#' + id)).toBeVisible();
  await expect(page.locator('#err-invio')).toContainText('Manca qualcosa');
  await expect(page.locator('#lingua, input[name=lingua]').first()).toBeFocused();
  expect(stato.invii).toHaveLength(0);                       // niente è partito
});

test('il server risponde male: la bozza non si perde, nemmeno ricaricando la pagina, e il secondo invio va', async ({ page }) => {
  stato.guasti = 1;
  await scriviPoesia(page);
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page.locator('#err-invio')).toContainText('Quello che hai scritto è ancora qui');
  await expect(page.getByLabel('La poesia', { exact: true })).toHaveValue('Su entu passat\nsu entu torrat');
  await page.waitForTimeout(450);                            // la bozza si salva dopo una breve pausa di scrittura
  await page.reload();
  await expect(page.getByLabel('La poesia', { exact: true })).toHaveValue('Su entu passat\nsu entu torrat');
  await expect(page.getByLabel('In italiano')).toHaveValue('Il vento passa\nil vento torna');
  await expect(page.getByLabel('Sono un suo erede')).toBeChecked();
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();          // il consenso si dà ogni volta
  await page.getByLabel('Il nome dell\'autore compare con la poesia').check();
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  expect(stato.invii).toHaveLength(2);
});

test('un autore con lo stesso nome: «C\'è già un autore così», scelto o «un\'altra persona»', async ({ page }) => {
  await page.goto('/cultura/aggiungi/poesia/');
  await page.getByLabel('Nome e cognome').fill('[ESEMPIO] Giuanne Esempiu');
  const gia = page.locator('#gia');
  await expect(gia).toBeVisible();
  await expect(gia.getByRole('radio')).toHaveCount(3);       // i due omonimi del finto e «un'altra persona»
  await expect(gia).toContainText('Bitti · 1921–1998 · 3 poesie');
  await expect(gia.getByRole('radio', { name: /Un'altra persona|È un'altra persona/ })).toBeChecked();   // nessun paese ancora: non è lui finché non si dice

  // stesso nome, paese e anno: è la stessa persona, «un'altra» non si può scegliere
  await page.locator('#autore-paese').fill('Bitti');
  await page.getByLabel('Nato nel').fill('1921');
  await expect(gia.getByRole('radio', { name: /1921–1998/ })).toBeChecked();
  await expect(gia.getByRole('radio', { name: /È un'altra persona/ })).toBeDisabled();
  await expect(page.locator('#riga-chi-era')).toBeHidden();

  // se si cambia l'anno, diventa un altro autore e «chi era» torna
  await page.getByLabel('Nato nel').fill('1950');
  await expect(page.locator('#riga-chi-era')).toBeVisible();
  await expect(gia.getByRole('radio', { name: /È un'altra persona/ })).toBeChecked();
});

test('autore già esistente: la richiesta porta authorId e non un autore nuovo', async ({ page }) => {
  await scriviPoesia(page, { nome: '[ESEMPIO] Giuanne Esempiu', paese: 'Bitti', nato: '1921', morto: '1998' });
  await expect(page.locator('#gia input:checked')).toHaveCount(1);
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  expect(stato.invii[0].corpo).toMatchObject({ authorId: AUTORI[0].id });
  expect(stato.invii[0].corpo).not.toHaveProperty('newAuthor');
});

test('409 author_exists: il modulo sceglie l\'autore che c\'è già e lo dice accanto al nome', async ({ page }) => {
  await scriviPoesia(page, { nome: '[ESEMPIO] Maria Prova', paese: 'Ozieri', nato: '1909', morto: '1987' });
  // finché l'elenco degli omonimi non è arrivato la persona sta mandando un autore «nuovo» con la chiave di uno visibile
  await page.route('**/api/v1/culture/authors/suggest*', (r) => r.fulfill({ json: { authors: [] } }));
  await page.reload();
  await scriviPoesia(page, { nome: '[ESEMPIO] Maria Prova', paese: 'Ozieri', nato: '1909', morto: '1987' });
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page.locator('#err-autore-nome')).toContainText('C\'è già un autore con questo nome');
  await expect(page.locator('#gia')).toBeVisible();
  await expect(page.locator('#gia input:checked')).toHaveCount(1);
});

test('filastrocca: il bottone segue il tipo scelto anche dopo un ricaricamento con la bozza', async ({ page }) => {
  await page.goto('/cultura/aggiungi/filastrocca/');
  await scegli(page, 'Canto');
  await expect(page.getByRole('button', { name: 'Aggiungi il canto' })).toBeVisible();
  await page.getByLabel('Il testo', { exact: true }).fill('Bozza di prova del canto');
  await page.waitForFunction(() => Object.keys(localStorage).some((k) => k.startsWith('limbas.cultura.bozza.')));
  await page.reload();
  await expect(page.getByRole('button', { name: 'Aggiungi il canto' })).toBeVisible();
});

test('filastrocca: traduzione e argomenti obbligatori, «stampato» chiede dove, poi parte', async ({ page }) => {
  await page.goto('/cultura/aggiungi/filastrocca/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Aggiungi una filastrocca, un canto o una ninna nanna');
  await scegli(page, 'Ninna nanna');
  await expect(page.getByRole('button', { name: 'Aggiungi la ninna nanna' })).toBeVisible();
  await scegli(page, 'Sardo nuorese');
  await page.getByLabel('Il testo', { exact: true }).fill('Anninnia, anninnia');
  await page.getByLabel('Quando si diceva').fill('Per far dormire i bambini');
  await page.getByLabel('Stampato o su un sito').check();
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await page.getByRole('button', { name: 'Aggiungi la ninna nanna' }).click();
  await expect(page.locator('#err-traduzione')).toContainText('La traduzione in italiano ci vuole');
  await expect(page.locator('#err-argomenti')).toBeVisible();
  await expect(page.locator('#err-origine-nota')).toContainText('dove è stampata');
  expect(stato.invii).toHaveLength(0);

  await page.getByLabel('In italiano').fill('Ninna nanna, ninna nanna');
  await scegli(page, 'Casa e famiglia');
  await page.getByLabel('Dove è stampata').fill('[ESEMPIO] Un libro del 1950');
  await page.getByRole('button', { name: 'Aggiungi la ninna nanna' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  expect(stato.invii[0].corpo).toMatchObject({
    kind: 'ninna-nanna', title: 'Anninnia, anninnia', language: 'nuorese', when: 'Per far dormire i bambini', topics: ['casa-famiglia'],
    verses: [{ text: 'Anninnia, anninnia', translation: 'Ninna nanna, ninna nanna' }], origin: { kind: 'stampata', note: '[ESEMPIO] Un libro del 1950' }, consent: true,
  });
  expect(stato.invii[0].corpo).not.toHaveProperty('relation');
  expect(stato.invii[0].corpo).not.toHaveProperty('newAuthor');
});

test('indovinello: la risposta è obbligatoria, in sardo e in italiano; il tipo è «indovinelli» senza argomenti', async ({ page }) => {
  await page.goto('/cultura/aggiungi/indovinello/');
  await expect(page.locator('#riga-argomenti')).toHaveCount(0);
  await scegli(page, 'Sardo nuorese');
  await page.getByLabel('La domanda', { exact: true }).fill('[ESEMPIO] Falo ridende, anzio pranghende.');
  await page.getByLabel('La domanda in italiano').fill('[ESEMPIO] Scendo ridendo, salgo piangendo.');
  await page.getByLabel('A voce, non è mai stato scritto').check();
  await page.getByLabel('Può essere pubblicato su Limbas con la licenza CC BY-SA 4.0').check();
  await page.getByRole('button', { name: 'Aggiungi l\'indovinello' }).click();
  await expect(page.locator('#err-risposta')).toBeVisible();
  await expect(page.locator('#err-risposta-traduzione')).toBeVisible();
  await page.getByLabel('La risposta', { exact: true }).fill('[ESEMPIO] Su puale');
  await page.getByLabel('La risposta in italiano').fill('[ESEMPIO] La secchia');
  await page.getByRole('button', { name: 'Aggiungi l\'indovinello' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  const c = stato.invii[0].corpo;
  expect(c).toMatchObject({ kind: 'indovinelli', riddles: [{ question: '[ESEMPIO] Falo ridende, anzio pranghende.', translation: '[ESEMPIO] Scendo ridendo, salgo piangendo.', answer: '[ESEMPIO] Su puale', answerTranslation: '[ESEMPIO] La secchia' }], origin: { kind: 'orale' } });
  expect(c).not.toHaveProperty('topics');
  expect(c).not.toHaveProperty('verses');
});

test('chi non è entrato vede il modulo spento e l\'invito a entrare', async ({ page }) => {
  stato.chi = 'nessuno';
  await page.goto('/cultura/aggiungi/poesia/');
  await expect(page.locator('#accedi')).toBeVisible();
  await expect(page.locator('#modulo')).toHaveClass(/spento/);
  await expect(page.getByLabel('La poesia', { exact: true })).toBeDisabled();
  await expect(page.locator('#entra-invio')).toBeVisible();
  await expect(page.locator('#entra')).toHaveAttribute('href', /\/entra\/\?next=%2Fcultura%2Faggiungi%2Fpoesia%2F/);
});

test('I miei contributi: modifica di uno in attesa e ritiro; uno non accettato mostra il motivo', async ({ page }) => {
  await scriviPoesia(page);
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  await page.getByRole('link', { name: 'Modifica' }).click();
  await expect(page).toHaveURL(/\/cultura\/aggiungi\/poesia\/\?modifica=c-/);
  await expect(page.getByLabel('La poesia', { exact: true })).toHaveValue('Su entu passat\nsu entu torrat');
  await expect(page.getByLabel('Sono un suo erede')).toBeChecked();
  await expect(page.getByLabel('Chi sei per lui')).toHaveValue('nipote');
  await expect(page.getByRole('button', { name: 'Salva le modifiche' })).toBeVisible();
  await page.getByLabel('Titolo').fill('[ESEMPIO] Su entu de beranu');
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await page.getByLabel('Il nome dell\'autore compare con la poesia').check();
  await page.getByRole('button', { name: 'Salva le modifiche' }).click();
  await expect(page).toHaveURL(/\/traduci\/contributi\//);
  expect(stato.invii.map((i) => i.metodo)).toEqual(['POST', 'PUT']);
  await expect(page.locator('#righe-cultura')).toContainText('[ESEMPIO] Su entu de beranu');

  await page.getByRole('button', { name: 'Ritira la proposta' }).click();
  await expect(page.locator('#righe-cultura .stato')).toHaveText('Ritirata da te');
  await expect(page.getByRole('link', { name: 'Modifica' })).toHaveCount(0);
});

test('il curatore: coda, dettaglio, unione all\'autore e approvazione; la poesia compare in Poesie con «Inserita da»', async ({ page }) => {
  await scriviPoesia(page, { nome: '[ESEMPIO] Giuanne Esempiu', paese: 'Orani', nato: '1950', morto: '' });
  await page.getByLabel('Chi sei per lui').fill('figlia');
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);

  stato.chi = 'bruno';
  await page.goto('/revisione/cultura/');
  await expect(page.locator('#coda li')).toHaveCount(1);
  await expect(page.locator('#coda li')).toContainText('[ESEMPIO] Su entu');
  await expect(page.locator('#coda li')).toContainText('Anna');
  await page.locator('#coda a').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('[ESEMPIO] Su entu');
  const dati = page.locator('.rc-dati');
  await expect(dati).toContainText('Anna');
  await expect(dati).toContainText('È un erede, figlia');
  await expect(dati).toContainText('Un quaderno o un manoscritto di famiglia');
  await expect(dati).toContainText('ancora protetta dal diritto d\'autore');
  await expect(dati).toContainText('CC BY-SA 4.0 e nome dell\'autore');
  await expect(page.getByText('Autore nuovo')).toBeVisible();
  await expect(page.getByText('Altri autori con lo stesso nome (2)')).toBeVisible();
  // è lo stesso Giuanne di Bitti? Anna non lo ha detto: il curatore sceglie l'unione, mai in automatico
  await expect(page.getByRole('radio', { name: /No, è un'altra persona/ })).toBeChecked();
  await page.getByRole('radio', { name: /Bitti · 1921–1998/ }).check();
  await expect(page.getByRole('button', { name: 'Approva e unisci' })).toBeVisible();
  await page.getByRole('button', { name: 'Approva e unisci' }).click();
  await expect(page.locator('#fatto')).toContainText('Pubblicato');
  expect(stato.invii.at(-1)).toMatchObject({ metodo: 'approve', corpo: { mergeInto: AUTORI[0].id } });
  await expect(page.locator('#coda-vuota')).toBeVisible();

  await page.goto('/cultura/poesie/');
  await expect(page.locator('#elenco .cu-el > li').first()).toContainText('[ESEMPIO] Su entu');
  await page.locator('#elenco .cu-el > li a').first().click();
  await expect(page.locator('.dati')).toContainText('Inserita da');
  await expect(page.locator('.dati')).toContainText('Anna, erede dell\'autore, figlia');
  await expect(page.locator('.dati')).toContainText('Un quaderno o un manoscritto di famiglia');
  await expect(page.locator('.dati')).toContainText('e dei suoi eredi fino al 2068');
  await expect(page.locator('.dati')).not.toContainText('Vedi la pagina originale');
  await expect(page.getByRole('button', { name: 'Segnala un problema' })).toBeVisible();
});

test('il curatore rifiuta con un motivo che serve, e Anna lo legge in «I miei contributi»; un contributo proprio non lo decide', async ({ page }) => {
  await scriviPoesia(page);
  await page.getByRole('button', { name: 'Aggiungi la poesia' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  stato.chi = 'bruno';
  await page.goto('/revisione/cultura/?lingua=nuorese');
  await page.locator('#coda a').click();
  await page.getByRole('button', { name: 'Rifiuta', exact: true }).click();
  const ok = page.locator('.pannello').getByRole('button', { name: 'Rifiuta', exact: true });
  await expect(ok).toBeDisabled();                           // il motivo è obbligatorio
  await page.getByPlaceholder('Scrivi il motivo').fill('Manca il permesso scritto degli eredi: mandacelo e riprova.');
  await ok.click();
  await expect(page.locator('#fatto')).toContainText('Non accettato');
  stato.chi = 'anna';
  await page.goto('/traduci/contributi/');
  await expect(page.locator('#righe-cultura .stato')).toHaveText('Non accettata');
  await expect(page.locator('#righe-cultura')).toContainText('Il curatore dice: Manca il permesso scritto degli eredi');
  await expect(page.getByRole('link', { name: 'Riprova' })).toHaveAttribute('href', '/cultura/aggiungi/poesia/');

  // un curatore che ha inserito il contributo lo vede, ma non lo decide
  stato.chi = 'bruno';
  await page.goto('/cultura/aggiungi/filastrocca/');
  await scegli(page, 'Sardo nuorese');
  await page.getByLabel('Il testo', { exact: true }).fill('Sole, sole');
  await page.getByLabel('In italiano').fill('Sole, sole');
  await scegli(page, 'Natura');
  await page.getByLabel('A voce, non è mai stato scritto').check();
  await page.getByLabel('Può essere pubblicata su Limbas con la licenza CC BY-SA 4.0').check();
  await page.getByRole('button', { name: 'Aggiungi la filastrocca' }).click();
  await expect(page).toHaveURL(/mandata=cultura/);
  await page.goto('/revisione/cultura/?lingua=nuorese');
  await page.locator('#coda a').click();
  await expect(page.getByText('È un tuo contributo.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Approva', exact: true })).toBeDisabled();
});

test('chi non è curatore non vede la revisione di Cultura', async ({ page }) => {
  await page.goto('/revisione/cultura/');
  await expect(page.locator('#errore')).toContainText('curatori');
});
