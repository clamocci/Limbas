// SPDX-License-Identifier: AGPL-3.0-or-later
// «Diventa curatore»: la sezione in /contribuisci/, il modulo in /contribuisci/curatore/, la posta in uscita, i rimandi e il menu.
// Chiamate vere (nessun doppio): l'email si legge dalla posta di prova e le lingue senza curatori si confrontano con il database.
import { expect, test, type Page } from '@playwright/test';
import { BASE, MAIL, psql } from '../ambiente';

const LINGUE: [string, string][] = [['sdc', 'Sassarese'], ['algherese', 'Algherese'], ['src', 'Sardo logudorese'], ['tabarchino', 'Tabarchino'], ['sdn', 'Gallurese'], ['nuorese', 'Sardo nuorese'], ['sro', 'Sardo campidanese']];

const cercaMail = async (nome: string) => {
  for (let i = 0; i < 30; i++) {
    const r = (await (await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent('subject:' + nome)}`)).json()) as { messages?: { ID: string }[] };
    if (r.messages?.length) return (await (await fetch(`${MAIL}/api/v1/message/${r.messages[0].ID}`)).json()) as {
      Subject: string; Text: string; To: { Address: string }[]; ReplyTo: { Address: string }[]; From: { Address: string };
    };
    await new Promise((ok) => setTimeout(ok, 500));
  }
  throw new Error('Nessuna email con ' + nome);
};

const senzaScorrimentoOrizzontale = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);

/** Le lingue (codici) senza nessun curatore attivo, dal database: ciò che il server deve dire. */
const senzaCuratori = () => psql(`SELECT l."Code" FROM limbas.languages l WHERE NOT EXISTS (SELECT 1 FROM limbas.curators c JOIN limbas.users u ON u."Id" = c."UserId" WHERE c."LanguageCode" = l."Code" AND NOT u."IsSuspended")`)
  .split('\n').filter(Boolean).sort();
const nomeDi = (code: string) => LINGUE.find(([c]) => c === code)![1];

async function compila(page: Page, nome: string, email: string, opzioni: { lingue?: string[]; paese?: string } = {}) {
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill(nome);
  await page.getByRole('textbox', { name: 'Cognome', exact: true }).fill('Pinna');
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill(email);
  for (const l of opzioni.lingue ?? ['Gallurese', 'Sassarese']) await page.locator('.chip', { hasText: new RegExp(`^${l}$`) }).click();
  if (opzioni.paese) {
    await page.getByRole('combobox').fill(opzioni.paese);
    await page.getByRole('option', { name: new RegExp(opzioni.paese) }).first().click();
  }
  await page.getByRole('textbox', { name: 'Perché vuoi diventare curatore?' }).fill('Perché la mia lingua non si perda.\nLa parlo da sempre.');
  await page.getByRole('textbox', { name: 'La tua esperienza con la lingua' }).fill('La parlo in famiglia e la scrivo da vent\'anni.');
}

test('Contribuisci: «Controlla le proposte» con la riga, la spiegazione e il bottone Candidati', async ({ page }) => {
  await page.goto('/contribuisci/');
  await expect(page.locator('.contrib-p h2.gruppo').last()).toHaveText('Controlla le proposte');
  const riga = page.locator('.contrib-p .riga', { hasText: 'Diventa curatore' });
  await expect(riga).toHaveAttribute('href', '/contribuisci/curatore/');
  await expect(page.getByRole('heading', { name: 'Cosa fa un curatore' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'A chi lo chiediamo' })).toBeVisible();
  await expect(page.locator('.cur-col li')).toHaveCount(4);
  await expect(page.locator('.cur-fine')).toContainText('Niente curriculum');
  const candidati = page.getByRole('link', { name: 'Candidati' });
  await expect(candidati).toHaveAttribute('href', '/contribuisci/curatore/');
  for (const w of [1440, 390]) { await page.setViewportSize({ width: w, height: 900 }); await senzaScorrimentoOrizzontale(page); }
  await candidati.click();
  await expect(page).toHaveURL(/\/contribuisci\/curatore\/$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Diventa curatore' })).toBeVisible();
});

test('Contribuisci: «Cerchiamo curatori per…» mostra le lingue senza curatori che dice il database, solo con codici nel server', async ({ page, request }) => {
  const attese = senzaCuratori();
  const r = await request.get('/api/v1/public/languages-needing-curators');
  expect(r.status()).toBe(200);
  const j = await r.json();
  expect(Object.keys(j)).toEqual(['languages']);
  expect([...j.languages].sort()).toEqual(attese);
  expect(j.languages.every((c: unknown) => typeof c === 'string')).toBe(true);
  expect(JSON.stringify(j)).not.toContain('@');

  await page.goto('/contribuisci/');
  const riga = page.locator('#cur-cerca');
  if (!attese.length) { await expect(riga).toBeHidden(); return; }
  await expect(riga).toBeVisible();
  await expect(riga.locator('.cur-lng')).toHaveText(LINGUE.filter(([c]) => attese.includes(c)).map(([, n]) => n));
  // ogni lingua nel suo colore (non il solo testo)
  expect(await riga.locator('.cur-lng').first().evaluate((e) => getComputedStyle(e).color)).not.toBe('rgb(28, 26, 23)');
});

test('Contribuisci: se nessuna lingua manca di curatori la riga sparisce (curatori veri nel database, poi tolti)', async ({ page, request }) => {
  const mancanti = senzaCuratori();
  const id = 'e2e00000-0000-4000-8000-0000000c0a70';
  try {
    psql(`DELETE FROM limbas.curators WHERE "UserId" = '${id}'`);
    psql(`DELETE FROM limbas.users WHERE "Id" = '${id}'`);
    psql(`INSERT INTO limbas.users ("Id","Email","ShowName","IsAdmin","IsSuspended","CreatedAt","FailedLoginCount") VALUES ('${id}','copertura.curatori@esempio.it',false,false,false,now(),0)`);
    for (const c of mancanti) psql(`INSERT INTO limbas.curators ("UserId","LanguageCode","CreatedAt") VALUES ('${id}','${c}',now())`);
    await expect.poll(async () => (await (await request.get('/api/v1/public/languages-needing-curators')).json()).languages, { timeout: 15_000 }).toEqual([]);
    await page.goto('/contribuisci/');
    await expect(page.getByRole('link', { name: 'Candidati' })).toBeVisible();      // la pagina è arrivata in fondo
    await expect(page.locator('#cur-cerca')).toBeHidden();
    await page.goto('/contribuisci/curatore/');
    await expect(page.locator('#cur-nota-lingue')).toHaveText("Puoi sceglierne più d'una.");
  } finally {
    psql(`DELETE FROM limbas.curators WHERE "UserId" = '${id}'`);
    psql(`DELETE FROM limbas.users WHERE "Id" = '${id}'`);
    // il server non tiene l'elenco in memoria: i test dopo questo leggono lo stato vero
    await expect.poll(async () => [...(await (await request.get('/api/v1/public/languages-needing-curators')).json()).languages].sort(), { timeout: 15_000 }).toEqual(mancanti);
  }
});

test('modulo: la pagina ha chip, paese facoltativo, aiuto e nessun campo per file o curriculum', async ({ page }) => {
  const r = await page.goto('/contribuisci/curatore/');
  expect(r!.status()).toBe(200);
  await expect(page).toHaveTitle(/Diventa curatore · Limbas/);
  await expect(page.locator('input[type=file]')).toHaveCount(0);
  await expect(page.getByRole('group', { name: 'Le lingue che conosci' }).locator('.chip')).toHaveText(LINGUE.map(([, n]) => n));
  await expect(page.getByText('facoltativo')).toBeVisible();
  await expect(page.getByText(/Per esempio: se la parli in famiglia/)).toBeVisible();
  await expect(page.getByText(/Preferisci/)).toHaveCount(0);      // nessuna scelta fra chat e Macondo
  // la nota sotto i chip dice le lingue senza curatori, come le dice il server
  const attese = senzaCuratori();
  const nota = page.locator('#cur-nota-lingue');
  if (attese.length) {
    await expect(nota).toContainText('Oggi cerchiamo soprattutto curatori per');
    for (const c of attese) await expect(nota).toContainText(nomeDi(c).toLowerCase());
  } else await expect(nota).toHaveText("Puoi sceglierne più d'una.");
  for (const w of [1440, 390]) { await page.setViewportSize({ width: w, height: 900 }); await senzaScorrimentoOrizzontale(page); }
});

test('modulo: i chip si scelgono anche da tastiera, in più d\'una', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  const sas = page.getByRole('checkbox', { name: 'Sassarese' });
  await sas.focus();
  await page.keyboard.press('Space');
  await expect(sas).toBeChecked();
  await page.locator('.chip', { hasText: /^Gallurese$/ }).click();
  await expect(page.getByRole('checkbox', { name: 'Gallurese' })).toBeChecked();
  await page.keyboard.press('Shift+Tab');
  await expect(page.locator('input[name=lingue]:checked')).toHaveCount(2);
});

test('modulo: i campi sbagliati mostrano l\'errore sotto il campo e non si invia niente', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  let chiamate = 0;
  await page.route('**/api/v1/curator-applications', (r) => { chiamate++; return r.continue(); });
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  for (const [id, testo] of [['nome', 'Scrivi il tuo nome'], ['cognome', 'Scrivi il tuo cognome'], ['email', 'Scrivi un indirizzo email valido.'],
    ['lingue', 'Scegli almeno una lingua.'], ['perche', 'almeno 20 caratteri'], ['esperienza', 'almeno 20 caratteri']])
    await expect(page.locator('#err-' + id)).toContainText(testo);
  await expect(page.locator('#err-paese')).toBeHidden();                              // il paese è facoltativo
  await expect(page.locator('#cs-esito')).toHaveText('Mancano alcune risposte: le trovi segnate sopra.');
  await expect(page.getByRole('textbox', { name: 'Nome', exact: true })).toBeFocused();
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill('Maria');
  await expect(page.locator('#err-nome')).toBeHidden();
  await page.locator('.chip', { hasText: /^Gallurese$/ }).click();
  await expect(page.locator('#err-lingue')).toBeHidden();
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('giovanna.piga@');
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.locator('#err-email')).toBeVisible();
  // un paese che non è un comune dell'elenco è un errore, non un invio
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('giovanna.piga@esempio.it');
  await page.getByRole('combobox').fill('Atlantide');
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.locator('#err-paese')).toContainText("Scegli il paese dall'elenco");
  expect(chiamate).toBe(0);
  await senzaScorrimentoOrizzontale(page);
});

test('server: ogni campo sbagliato è segnalato per campo e nessuna email parte', async ({ request }) => {
  const r = await request.post('/api/v1/curator-applications', { headers: { Origin: BASE }, data: { nome: '', cognome: '', email: 'x', lingue: ['klingon'], paese: 'Atlantide', perche: 'no', esperienza: 'no' } });
  expect(r.status()).toBe(400);
  const j = await r.json();
  expect(j.error).toBe('invalid_application');
  expect(j.errors).toEqual(['nome_invalid', 'cognome_invalid', 'email_invalid', 'lingue_invalid', 'paese_invalid', 'perche_invalid', 'esperienza_invalid']);

  // con un indirizzo valido e solo i campi sbagliati: nessuna email parte, nemmeno verso la posta di prova
  const nome = 'Rifiuto' + Date.now().toString(36);
  const email = `${nome.toLowerCase()}@esempio.it`;
  const r2 = await request.post('/api/v1/curator-applications', { headers: { Origin: BASE }, data: { nome, cognome: 'Pinna', email, lingue: ['klingon'], paese: '', perche: 'no', esperienza: 'no' } });
  expect(r2.status()).toBe(400);
  await new Promise((ok) => setTimeout(ok, 1500));
  for (const q of [email, 'subject:' + nome]) {
    const m = (await (await fetch(`${MAIL}/api/v1/search?query=${encodeURIComponent(q)}`)).json()) as { messages?: unknown[]; messages_count?: number };
    expect(m.messages ?? []).toHaveLength(0);
  }
});

test('modulo: il campo trappola è fuori schermo, nascosto e fuori dal giro della tastiera', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  const trappola = page.locator('input[name="sito"]');
  await expect(trappola).toHaveAttribute('tabindex', '-1');
  await expect(trappola.locator('xpath=..')).toHaveAttribute('aria-hidden', 'true');
  expect((await trappola.boundingBox())!.x).toBeLessThan(0);
});

test('modulo: se l\'invio fallisce il testo resta e il pulsante torna attivo', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  await page.route('**/api/v1/curator-applications', (r) => r.fulfill({ status: 503, contentType: 'application/json', body: '{"error":"mail_failed"}' }));
  await compila(page, 'Maria', 'maria@esempio.it');
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.locator('#cs-esito')).toContainText('Non siamo riusciti a inviare la candidatura');
  await expect(page.getByRole('textbox', { name: 'Perché vuoi diventare curatore?' })).toHaveValue(/La parlo da sempre/);
  await expect(page.getByRole('button', { name: 'Manda la candidatura' })).toBeEnabled();
  await expect(page.locator('#cur-grazie')).toBeHidden();
});

test('modulo: un nome con un carattere di controllo dice il motivo vero, non «al massimo 80 caratteri»', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  await page.getByRole('textbox', { name: 'Nome', exact: true }).fill('Maria\tPinna');
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.locator('#err-nome')).toContainText('non possono esserci a capo o altri caratteri di controllo');
  await expect(page.locator('#err-nome')).not.toContainText('80');
});

test('modulo: se l\'elenco dei comuni non si legge durante l\'invio resta il guasto e si può riprovare', async ({ page }) => {
  await page.goto('/contribuisci/curatore/');
  await page.route('**/api/v1/comuni', (r) => r.fulfill({ status: 503, contentType: 'application/json', body: '{}' }));
  await compila(page, 'Maria', 'maria@esempio.it', { lingue: ['Gallurese'] });
  await page.getByRole('combobox').fill('Tempio Pausania');
  let invii = 0;
  await page.route('**/api/v1/curator-applications', (r) => { invii++; return r.continue(); });
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.locator('#err-paese')).toContainText('Non riesco a leggere l\'elenco dei comuni');
  await expect(page.locator('#err-paese')).not.toContainText("Scegli il paese dall'elenco");
  await expect(page.getByRole('button', { name: 'Manda la candidatura' })).toBeEnabled();
  expect(invii).toBe(0);
  // si lascia il campo vuoto e si invia: il paese è facoltativo
  await page.getByRole('combobox').fill('');
  await page.getByRole('button', { name: 'Manda la candidatura' }).click();
  await expect(page.getByRole('heading', { name: /Grazie, Maria/ })).toBeVisible();
  expect(invii).toBe(1);
});

test('modulo: invio riuscito, ringraziamento con «Cosa succede adesso» e email con tutti i campi e il Reply-To di chi si candida', async ({ page }) => {
  const nome = 'Prova' + Date.now().toString(36);
  const email = `${nome.toLowerCase()}@esempio.it`;
  await page.goto('/contribuisci/curatore/');
  await compila(page, nome, email, { lingue: ['Gallurese', 'Tabarchino'], paese: 'Tempio Pausania' });
  const invio = page.getByRole('button', { name: 'Manda la candidatura' });
  // la risposta si fa aspettare: si vede «Invio in corso…» e un secondo clic o un secondo Invio non manda una seconda richiesta
  let post = 0;
  await page.route('**/api/v1/curator-applications', async (r) => {
    post++;
    await new Promise((ok) => setTimeout(ok, 1500));
    await r.continue();
  });
  await invio.click();
  const inCorso = page.getByRole('button', { name: 'Invio in corso…' });
  await expect(inCorso).toBeDisabled();
  await inCorso.dispatchEvent('click');
  await page.getByRole('textbox', { name: 'Nome', exact: true }).press('Enter');
  await expect(page.getByRole('heading', { name: `Grazie, ${nome}: la candidatura è arrivata` })).toBeVisible();
  await expect(page.locator('#cs-form')).toBeHidden();
  await expect(page.getByRole('heading', { name: 'Cosa succede adesso' })).toBeVisible();
  await expect(page.locator('.cur-dopo li')).toHaveCount(3);
  await expect(page.locator('#cur-grazie-email')).toHaveText(email);
  await senzaScorrimentoOrizzontale(page);
  expect(post).toBe(1);

  const m = await cercaMail(nome);
  expect(m.Subject).toBe(`[Limbas] Candidatura curatore — ${nome} Pinna`);
  expect(m.To.map((t) => t.Address)).toEqual(['contatti@limbas.app']);
  expect(m.ReplyTo.map((t) => t.Address)).toEqual([email]);
  expect(m.From.Address).not.toBe(email);
  const t = m.Text.replace(/\r\n/g, '\n');
  for (const riga of [`Nome: ${nome}`, 'Cognome: Pinna', `Email: ${email}`, 'Lingue: Tabarchino, Gallurese', 'Paese: Tempio Pausania (', 'Account con questa email: no',
    'Perché la mia lingua non si perda.\nLa parlo da sempre.', "La parlo in famiglia e la scrivo da vent'anni."]) expect(t).toContain(riga);
});

test('Contatti: rimandi a Contribuisci e alla candidatura, e il motivo «Voglio collaborare (scuole, associazioni, enti)»', async ({ page }) => {
  await page.goto('/contatti/');
  const avvisi = page.locator('.cur-avvisi a');
  await expect(avvisi).toHaveCount(2);
  await expect(avvisi.nth(0)).toContainText('Vuoi aggiungere una parola o una voce?');
  await expect(avvisi.nth(0)).toHaveAttribute('href', '/contribuisci/');
  await expect(avvisi.nth(1)).toContainText('Vuoi diventare curatore?');
  await expect(avvisi.nth(1)).toHaveAttribute('href', '/contribuisci/curatore/');
  await expect(page.getByLabel('Motivo della richiesta').locator('option[value=collaborare]')).toHaveText('Voglio collaborare (scuole, associazioni, enti)');
  for (const w of [1440, 390]) { await page.setViewportSize({ width: w, height: 900 }); await senzaScorrimentoOrizzontale(page); }
  await avvisi.nth(1).click();
  await expect(page).toHaveURL(/\/contribuisci\/curatore\/$/);
});

test('menu: «Diventa curatore» nella tendina Contribuisci (computer) e sotto «Controlla le proposte» nel pannello (telefono)', async ({ page }, info) => {
  await page.goto('/contribuisci/');
  if (info.project.name === 'computer') {
    await page.locator('#contrib-btn').click();
    const voce = page.locator('#contrib-menu').getByRole('menuitem', { name: /Diventa curatore/ });
    await expect(voce).toBeVisible();
    await expect(voce).toHaveAttribute('href', '/contribuisci/curatore/');
    // accanto a «Traduci Macondo» nella fascia di fondo; «Tutti i modi» sta su una riga sua, sotto
    const [a, b, tutti] = await Promise.all([
      page.locator('#contrib-menu').getByRole('menuitem', { name: /Traduci Macondo/ }).boundingBox(),
      voce.boundingBox(),
      page.locator('#contrib-menu a.tutti').boundingBox(),
    ]);
    expect(Math.abs(a!.y - b!.y)).toBeLessThan(2);
    expect(b!.x).toBeGreaterThan(a!.x);
    expect(tutti!.y).toBeGreaterThan(a!.y + a!.height - 1);
    await senzaScorrimentoOrizzontale(page);
    await voce.click();
    await expect(page).toHaveURL(/\/contribuisci\/curatore\/$/);
    await expect(page.locator('#contrib-btn')).toHaveClass(/attiva/);
  } else {
    await page.getByRole('button', { name: 'Menu' }).click();
    const pannello = page.locator('#pannello-voci');
    await expect(pannello.locator('.mp-sg', { hasText: 'Controlla le proposte' })).toBeVisible();
    const voce = pannello.getByRole('link', { name: 'Diventa curatore' });
    await expect(voce).toHaveAttribute('href', '/contribuisci/curatore/');
    await senzaScorrimentoOrizzontale(page);
    await voce.click();
    await expect(page).toHaveURL(/\/contribuisci\/curatore\/$/);
  }
});
