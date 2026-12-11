// SPDX-License-Identifier: AGPL-3.0-or-later
// Traduci Macondo per categorie, «Dove compare in Macondo», l'obiettivo di dieci parole e la presentazione di Macondo.
import { expect, test } from '@playwright/test';
import { goToPhraseWithPlaceholder, senzaLezioni, signUp } from '../helpers';

const run = Date.now().toString(36);

type Sez = { name: string; displayName: string; total: number; approved: number; missing: number; upcoming: boolean; expected: number | null; priority: number };
const sezioni = async (request: any, progetto = 'macondo', lingua = 'sdc'): Promise<Sez[]> => {
  const j = await (await request.get(`/api/v1/projects/${progetto}/progress`)).json();
  return j.languages.find((l: any) => l.code === lingua).sections;
};

test('Traduci Macondo: lingua scelta, categorie nell\'ordine del server e «in arrivo» non cliccabili', async ({ page, request }) => {
  const s = await sezioni(request);
  const pronte = s.filter((x) => !x.upcoming);
  const arrivo = s.filter((x) => x.upcoming);
  // l'ordine lo decide il server: mancanti crescenti, a parità la priorità suggerita
  const chiave = (x: Sez) => [x.missing === 0 ? 1 : 0, x.missing];      // le finite in coda, poi le mancanti crescenti
  for (let i = 1; i < pronte.length; i++) expect(JSON.stringify(chiave(pronte[i - 1])) <= JSON.stringify(chiave(pronte[i])) || chiave(pronte[i - 1])[0] < chiave(pronte[i])[0] || (chiave(pronte[i - 1])[0] === chiave(pronte[i])[0] && pronte[i - 1].missing <= pronte[i].missing), 'ordine per mancanti').toBeTruthy();
  expect(pronte.map((x) => x.name)).toEqual(expect.arrayContaining(['Accesso', 'Home', 'Chat', 'Menu']));
  expect(arrivo.length).toBeGreaterThan(8);
  expect(arrivo.every((x) => x.total === 0 && (x.expected ?? 0) > 0)).toBeTruthy();
  expect(s.map((x) => x.name).join()).not.toMatch(/Business/);          // l'area dei professionisti non si propone ancora

  await page.goto('/traduci/');
  await expect(page.locator('.lingua-sc')).toContainText('Sassarese');
  await expect(page.locator('.lingua-sc')).toContainText('SAS');
  await expect(page.getByRole('button', { name: 'Cambia lingua' })).toBeVisible();
  const righe = page.locator('#cats > .cat');
  await expect(righe).toHaveCount(pronte.length);
  expect(await righe.locator('b').allInnerTexts()).toEqual(pronte.map((x) => x.displayName));
  await expect(righe.first()).toContainText(`${pronte[0].approved} su ${pronte[0].total} frasi`);
  await expect(page.getByText('Chat: i messaggi', { exact: true }).first()).toBeVisible();
  await expect(righe.filter({ hasText: 'Chat: i messaggi' }).first()).toHaveAttribute('href', /\/entra\/\?next=.*sezione%3DChat/);

  // in arrivo: otto in vista, il resto in una riga; né link né bottoni
  const vista = page.locator('#arrivo li');
  await expect(vista).toHaveCount(8);
  await expect(vista.first()).toContainText(`${(arrivo[0].expected ?? 0).toLocaleString('it-IT')} frasi`);
  await expect(page.locator('#arrivo a, #arrivo button')).toHaveCount(0);
  await expect(page.locator('#altre')).toContainText(`e altre ${arrivo.length - 8}`);
  await page.getByRole('button', { name: 'Vedi tutte' }).click();
  await expect(vista).toHaveCount(arrivo.length);
  await expect(page.locator('#altre')).toBeHidden();
  await expect(page.getByText('Pagina business')).toHaveCount(0);

  // «In che ordine arrivano» al posto di «Come va»; senza nessuno, «Grazie a chi ha tradotto» non c'è
  await expect(page.getByText('In che ordine arrivano')).toBeVisible();
  await expect(page.getByText('Come va')).toHaveCount(0);
  if (!(await page.locator('#grazie li').count())) await expect(page.locator('#grazie-box')).toBeHidden();

  // «Limbas e Macondo, un solo progetto» e «Cosa c'è dentro Macondo»: l'obiettivo, i moduli e il link al sito in una nuova scheda
  await expect(page.locator('.mc-progetto')).toContainText('stessa persona');
  await expect(page.locator('.mc-progetto')).toContainText('Macondo in tutte le lingue e i dialetti sardi');
  const dentro = page.locator('.mc-app');
  for (const m of ['Chat e gruppi', 'Spesa', 'Promemoria e calendario']) await expect(dentro.locator('.mc-moduli b', { hasText: new RegExp(`^${m}$`) })).toBeVisible();
  const scopri = dentro.getByRole('link', { name: /Scopri Macondo e scaricala/ });
  await expect(scopri).toHaveAttribute('href', 'https://macondoapp.eu/');
  await expect(scopri).toHaveAttribute('target', '_blank');

  // «Cambia lingua» riporta all'elenco, e scegliere una lingua torna alle categorie
  await page.getByRole('button', { name: 'Cambia lingua' }).click();
  await expect(page.getByRole('radio', { name: /Sassarese/ })).toHaveAttribute('aria-checked', 'true');
  await expect(page.locator('#categorie')).toBeHidden();
  await page.getByRole('radio', { name: /Sassarese/ }).click();
  await expect(page.locator('#categorie')).toBeVisible();
});

test('il giro di una categoria conta quella categoria e dice dove compare la frase e quanto spazio c\'è', async ({ page, request }) => {
  await signUp(page, 'cat');
  const chat = (await sezioni(request)).find((x) => x.name === 'Chat')!;
  await page.goto('/traduci/frase/?lingua=sdc&sezione=Chat');
  await expect(page.locator('#sezione')).toHaveText('Chat: i messaggi');
  await expect(page.locator('#giro-testo')).toHaveText(`Chat: i messaggi · ${chat.approved} di ${chat.total}`);

  // «Invia» ha schermata e limite (dati di prova del caricamento): si arriva lì saltando le altre
  for (let i = 0; i < 12 && (await page.locator('#frase').innerText()).trim() !== 'Invia'; i++) {
    await page.getByRole('button', { name: 'Salta' }).click();
    await page.waitForTimeout(300);
  }
  await expect(page.locator('#frase')).toHaveText('Invia');
  const dove = page.locator('#nota-box');
  await expect(dove).toContainText('Dove compare in Macondo');
  await expect(dove.locator('.dove-dove')).toContainText('Chat');
  await expect(dove.locator('.dove-dove')).toContainText('una conversazione, in basso a destra');
  await expect(dove).toContainText('Pulsante per inviare il messaggio.');
  await expect(dove.locator('.dove-spazio')).toContainText('circa 10 lettere');
  await expect(dove.locator('.dove-spazio b')).toHaveText('Bottone corto:');
  await expect(page.getByLabel(/Come lo diresti/)).toHaveAttribute('aria-describedby', /conta/);
  await expect(dove.getByRole('link', { name: /Guarda l'app/ })).toHaveAttribute('href', 'https://macondoapp.eu/');
  await expect(page.locator('#nota-box')).not.toContainText('CHAT.');       // mai la chiave

  // il conto delle lettere è un'indicazione: non blocca
  const conta = page.locator('#conta');
  await expect(conta).toHaveText('0 lettere · ne stanno circa 10');
  await page.getByLabel(/Come lo diresti/).fill('[ESEMPIO] Manda adesso');
  await expect(conta).toContainText('ne stanno circa 10');
  await expect(conta).toHaveClass(/oltre/);
  await expect(page.getByRole('button', { name: /Invia/ })).toBeEnabled();

  // un'altra categoria: tutta un'altra barra
  const home = (await sezioni(request)).find((x) => x.name === 'Home')!;
  await page.goto('/traduci/frase/?lingua=sdc&sezione=Home');
  await expect(page.locator('#giro-testo')).toHaveText(`Home · ${home.approved} di ${home.total}`);
  await expect(page.locator('#sezione')).toHaveText('Home');
});

test('senza schermata né limite il riquadro mostra solo ciò che c\'è', async ({ page }) => {
  await signUp(page, 'sen');
  await page.route('**/api/v1/projects/macondo/next*', async (route) => {
    const j = await (await route.fetch()).json();
    j.unit.screen = null; j.unit.maxLength = null; j.unit.note = 'Solo la nota.';
    await route.fulfill({ json: j });
  });
  await page.goto('/traduci/frase/?lingua=sdc&sezione=Chat');
  await expect(page.locator('#nota-box')).toContainText('Solo la nota.');
  await expect(page.locator('.dove-dove')).toBeHidden();
  await expect(page.locator('#dove-spazio')).toBeHidden();
  await expect(page.locator('#conta')).toBeHidden();
});

test('Traduci le parole: lingue in riga, obiettivo di oggi e «Come va»', async ({ page }) => {
  await senzaLezioni(page);                    // la pagina com'era prima dei corsi: il giro di dieci parole
  await page.goto('/parole/');
  const sas = page.getByRole('radio', { name: /Sassarese/ });
  await expect(sas).toHaveAttribute('aria-checked', 'true');
  await expect(sas).toContainText('SAS');
  await expect(sas).toContainText(/\d+ parole nell'archivio|ancora nessuna parola/);
  await expect(page.getByRole('radio', { name: /Algherese/ })).toHaveAttribute('aria-checked', 'false');
  await expect(page.locator('#lingue .barra')).toHaveCount(0);                  // niente barre su 3000
  await expect(page.locator('#oggi-t')).toHaveText('10 parole in sassarese');
  await expect(page.locator('#oggi-tacche i')).toHaveCount(10);
  await expect(page.locator('#oggi-nota')).toContainText('Circa cinque minuti');
  await expect(page.getByRole('link', { name: 'Inizia le 10 parole →' })).toBeVisible();
  // il 3000 sta in «Come va»: aperto sul computer, chiuso sul telefono
  const comeva = page.locator('#comeva');
  if (test.info().project.name === 'computer') await expect(comeva).toHaveJSProperty('open', true);
  else await expect(comeva).toHaveJSProperty('open', false);
  await page.locator('#comeva summary').click();
  await page.locator('#comeva summary').click();
  await expect(page.locator('#comeva-l li').first()).toContainText(/di 3000/);
  await expect(page.getByText('Le 3000 parole italiane più usate')).toBeAttached();
  await page.getByRole('radio', { name: /Algherese/ }).click();
  await expect(page.locator('#oggi-t')).toHaveText('10 parole in algherese');
});

test('l\'obiettivo di dieci parole: le saltate non contano, alla decima «Hai fatto le tue 10 parole»', async ({ page }) => {
  await signUp(page, 'ob');
  await senzaLezioni(page);
  const oggi = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
  await page.evaluate((g) => localStorage.setItem('limbas.oggi.archivio.sdc', JSON.stringify({ giorno: g, fatte: 3, meta: 10 })), oggi());
  await page.goto('/parole/');
  await expect(page.locator('#oggi-et')).toHaveText('Oggi · 3 di 10');
  await expect(page.getByRole('link', { name: /Continua: ancora 7 parole/ })).toBeVisible();
  await page.goto('/parole/parola/?lingua=sdc');
  await expect(page.locator('#giro-testo')).toHaveText('Oggi · 3 di 10');
  await expect(page.locator('#giro-tacche i.f')).toHaveCount(3);
  await page.getByRole('button', { name: 'Salta' }).click();
  await expect(page.locator('#frase')).toBeVisible();
  await expect(page.locator('#giro-testo')).toHaveText('Oggi · 3 di 10');                // saltare non conta

  await page.evaluate((g) => localStorage.setItem('limbas.oggi.archivio.sdc', JSON.stringify({ giorno: g, fatte: 9, meta: 10 })), oggi());
  await page.goto('/parole/parola/?lingua=sdc');
  await expect(page.locator('#giro-testo')).toHaveText('Oggi · 9 di 10');
  await page.getByLabel(/Come lo diresti/).fill(`ob${run}`);
  await page.getByRole('button', { name: /Invia/ }).click();
  await expect(page.getByRole('heading', { name: 'Hai fatto le tue 10 parole' })).toBeVisible();
  await page.getByRole('button', { name: 'Altre 10 →' }).click();
  await expect(page.locator('#giro-testo')).toHaveText('Oggi · 10 di 20');
  await expect(page.locator('#giro-tacche i.f')).toHaveCount(0);                           // un blocco nuovo di dieci tacche

  // domani si riparte da zero
  await page.evaluate(() => localStorage.setItem('limbas.oggi.archivio.sdc', JSON.stringify({ giorno: '2000-01-01', fatte: 8, meta: 10 })));
  await page.goto('/parole/');
  await expect(page.locator('#oggi-t')).toHaveText('10 parole in sassarese');
  await expect(page.getByRole('link', { name: 'Inizia le 10 parole →' })).toBeVisible();
});

test('home: la card di Macondo e il riquadro d\'esempio, che non è un campo; sul telefono il riquadro non c\'è', async ({ page }) => {
  await page.goto('/');
  const mac = page.locator('#macondo');
  await expect(mac).toBeVisible();
  await expect(mac).toContainText('Fa parte dello stesso progetto di Limbas ed è stata ideata e sviluppata dalla stessa persona');
  await expect(mac).toContainText('averla in tutte le lingue e i dialetti sardi');
  const scopri = mac.getByRole('link', { name: /Scopri Macondo e scaricala/ });
  await expect(scopri).toHaveAttribute('href', 'https://macondoapp.eu/');
  await expect(scopri).toHaveAttribute('target', '_blank');
  await expect(mac).not.toContainText("È un'app che riunisce");
  await expect(mac.getByRole('link', { name: /Traduci una frase/ })).toHaveAttribute('href', '/traduci/');
  const foglio = mac.locator('.foglio');
  if (test.info().project.name === 'telefono') { await expect(foglio).toBeHidden(); return; }
  await expect(foglio).toContainText('Esempio: così ti appare una frase');
  await expect(foglio).toContainText('Accesso › la pagina per entrare, sotto il campo della password');
  await expect(foglio.locator('.campo')).toHaveText('qui scriverai come lo diresti tu');
  await expect(foglio.locator('.campo')).toHaveCSS('border-top-style', 'dashed');
  await expect(foglio.locator('a.campo, .campo a, input, textarea')).toHaveCount(0);        // non si può scrivere né cliccare
  await expect(foglio.getByRole('link', { name: 'Prova con la prima frase →' })).toHaveAttribute('href', /\/traduci\/frase\/\?lingua=sdc/);
});

test('senza schermata, nota né limite resta solo «Guarda l\'app», senza riquadro', async ({ page }) => {
  await signUp(page, 'vuo');
  await page.route('**/api/v1/projects/macondo/next*', async (route) => {
    const j = await (await route.fetch()).json();
    j.unit.screen = null; j.unit.maxLength = null; j.unit.note = null; j.unit.context = '';
    await route.fulfill({ json: j });
  });
  await page.goto('/traduci/frase/?lingua=sdc&sezione=Chat');
  await expect(page.locator('#frase')).toBeVisible();
  await expect(page.locator('#nota-box')).toBeHidden();
  await expect(page.getByText('Dove compare in Macondo')).toBeHidden();
  await expect(page.locator('#guarda-solo')).toBeVisible();
});

test('una categoria sconosciuta o «in arrivo» riporta a /traduci/ con un messaggio onesto', async ({ page }) => {
  await signUp(page, 'sco');
  for (const sez of ['Spesa', 'Inventata']) {
    await page.goto(`/traduci/frase/?lingua=sdc&sezione=${sez}`);
    await expect(page).toHaveURL(/\/traduci\/\?avviso=categoria/);
    await expect(page.locator('#avviso-url')).toContainText('Questa categoria non è ancora aperta');
    await expect(page.getByText(/Per ora non ci sono altre frasi/)).toBeHidden();
  }
});

test('?lingua= chiusa o inesistente: avviso e torna l\'elenco delle lingue', async ({ page }) => {
  await page.goto('/traduci/?lingua=sro');
  await expect(page.locator('#avviso-url')).toContainText('Questa lingua non è ancora aperta');
  await expect(page.locator('#categorie')).toBeHidden();
  await expect(page.getByRole('radio', { name: /Sassarese/ })).toBeVisible();
  await page.goto('/parole/?lingua=zzz');
  await expect(page.locator('#avviso-url')).toContainText('Questa lingua non è ancora aperta');
});

test('indietro o ricarica con la meta già raggiunta: niente schermata di fine, la meta sale da sola', async ({ page }) => {
  await signUp(page, 'ri');
  const g = await page.evaluate(() => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; });
  await page.evaluate((x) => localStorage.setItem('limbas.oggi.archivio.sdc', JSON.stringify({ giorno: x, fatte: 11, meta: 10 })), g);
  await page.goto('/parole/parola/?lingua=sdc');
  await expect(page.locator('#giro-testo')).toHaveText('Oggi · 11 di 20');
  await expect(page.getByRole('heading', { name: /Hai fatto le tue/ })).toBeHidden();
  await page.getByLabel(/Come lo diresti/).fill(`ri${run}`);
  await page.getByRole('button', { name: /Invia/ }).click();
  await expect(page.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();      // la dodicesima: non la schermata di fine
});

test('home: «Traduci una frase» ha testo scuro sul giallo (contrasto leggibile)', async ({ page }) => {
  await page.goto('/');
  const b = page.locator('#macondo .btn2');
  await expect(b).toBeVisible();
  await expect(b).toHaveCSS('color', 'rgb(28, 26, 23)');
});

test('«in arrivo» senza un numero vero non scrive «0 frasi», e «Parole comuni» ha la sua descrizione', async ({ page }) => {
  const sez = (name: string, displayName: string, expected: number | null, description: string | null, upcoming: boolean) =>
    ({ name, displayName, description, priority: 1, total: upcoming ? 0 : 3, approved: 0, missing: upcoming ? 0 : 3, upcoming, expected });
  const lingua = { code: 'sdc', name: 'Sassarese', open: true, total: 3, approved: 0, pending: 0, inArchive: 0, contributors: [], people: [], sections: [
    sez('Menu', 'Menu e bottoni', null, 'Le voci del menu e i bottoni di ogni pagina.', false),
    sez('Parole comuni', 'Parole comuni', null, 'Le parole che tornano in tutta l\'app: Salva, Annulla, Chiudi.', false),
    sez('Chat', 'Chat: i messaggi', null, 'Scrivere, mandare e ricevere messaggi con una persona.', true),
    sez('Chat: gruppi', 'Chat: gruppi', 214, 'Creare un gruppo.', true),
  ] };
  await page.route('**/api/v1/projects/macondo/progress', (r) => r.fulfill({ json: { project: 'macondo', languages: [lingua] } }));
  await page.goto('/traduci/?lingua=sdc');
  const riga = page.locator('#cats > .cat', { hasText: 'Parole comuni' });
  await expect(riga).toContainText('Le parole che tornano in tutta l\'app: Salva, Annulla, Chiudi.');
  await expect(page.locator('#cats > .cat', { hasText: 'Menu e bottoni' })).not.toContainText('Salva');
  // la chat dei messaggi non ha un conteggio: niente numero; i gruppi sì
  await expect(page.locator('#arrivo li', { hasText: 'Chat: i messaggi' })).not.toContainText('frasi');
  await expect(page.locator('#arrivo li', { hasText: 'Chat: i messaggi' })).toContainText('in arrivo');
  await expect(page.locator('#arrivo li', { hasText: 'Chat: gruppi' })).toContainText('214 frasi');
});
