// SPDX-License-Identifier: AGPL-3.0-or-later
// I corsi, davvero: una lezione di prova (la 98, con parole inventate) si carica, un volontario scrive un nome, un verbo e una frase,
// il curatore corregge e approva, sceglie la forma nella linguetta «Corso» e la tabella compare nella pagina pubblica della parola.
// Tutto ciò che il test crea (lezione, parole, proposte, utenti, curatore) si toglie alla fine, anche se il test cade.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { signUp } from '../helpers';

const PREFISSO = 'zzcorso';
const LINGUA = 'sdc';
const LEZIONE = 98;
const lettere = () => Array.from({ length: 6 }, () => 'abcdefghilmnopqrstuvz'[Math.floor(Math.random() * 21)]).join('');

const psql = (sql: string) => execFileSync('docker', ['exec', process.env.LIMBAS_DB_CONTAINER ?? 'limbas-db', 'psql', '-U', process.env.POSTGRES_USER ?? 'limbas_api_user',
  '-d', process.env.POSTGRES_DB ?? 'limbas_dev', '-At', '-c', sql], { encoding: 'utf8' }).trim();

/** Toglie tutto ciò che la prova ha creato: le parole col prefisso e ciò che vi pende, gli utenti di prova. */
function pulisci(emails: string[]) {
  const unita = `SELECT "Id" FROM limbas.units WHERE "Text" ILIKE '${PREFISSO}%'`;
  const proposte = `SELECT "Id" FROM limbas.proposals WHERE "UnitId" IN (${unita})`;
  const utenti = emails.length ? `SELECT "Id" FROM limbas.users WHERE "NormalizedEmail" IN (${emails.map((e) => `'${e.toLowerCase()}'`).join(',')})` : `SELECT "Id" FROM limbas.users WHERE false`;
  psql([
    `UPDATE limbas.proposals SET "OriginalProposalId" = NULL WHERE "OriginalProposalId" IN (${proposte})`,
    `DELETE FROM limbas.recordings WHERE "ProposalId" IN (${proposte}) OR "SubmittedProposalId" IN (${proposte})`,
    `DELETE FROM limbas.reports WHERE "ProposalId" IN (${proposte})`,
    `DELETE FROM limbas.proposal_events WHERE "ProposalId" IN (${proposte})`,
    `DELETE FROM limbas.course_choices WHERE "UnitId" IN (${unita})`,
    `DELETE FROM limbas.proposals WHERE "UnitId" IN (${unita})`,
    `DELETE FROM limbas.course_cards WHERE "UnitId" IN (${unita}) OR "WordUnitId" IN (${unita}) OR "Lesson" = ${LEZIONE}`,
    `DELETE FROM limbas.unit_keys WHERE "UnitId" IN (${unita})`,
    `DELETE FROM limbas.units WHERE "Text" ILIKE '${PREFISSO}%'`,
    `DELETE FROM limbas.proposal_events WHERE "ActorId" IN (${utenti})`,
    `DELETE FROM limbas.users WHERE "Id" IN (${utenti})`,
  ].join('; '));
}

const senzaScorrimento = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);

test('corsi: nome, verbo e frase dalla lezione, il curatore corregge e sceglie, la tabella è nella pagina pubblica', async ({ browser }) => {
  test.setTimeout(240_000);
  const run = lettere();
  const nome = { it: `${PREFISSO}${run}gatto`, sg: `${PREFISSO}${run}gattu`, pl: `${PREFISSO}${run}gattos` };
  const verbo = { it: `${PREFISSO}${run}mangiare`, inf: `${PREFISSO}${run}mandigai`, f: (p: string) => `${PREFISSO}${run}${p}` };
  const frase = `${PREFISSO[0].toUpperCase()}${PREFISSO.slice(1)} dove sei ${run}?`;
  const opt = test.info().project.use;
  const emails: string[] = [];
  const cartella = mkdtempSync(join(tmpdir(), 'corso-e2e-'));
  const lezione = join(cartella, `lezione-${LEZIONE}`);
  mkdirSync(lezione);
  writeFileSync(join(lezione, 'parole.tsv'), `tema\tparola\tcategoria\tforme_da_chiedere\nProva\t${nome.it}\tnome m\t${nome.sg} / ${nome.pl}\n`);
  writeFileSync(join(lezione, 'verbi.tsv'), ['verbo\tpersona\tpresente\tesempio',
    ...['io', 'tu', 'lui, lei', 'noi', 'voi', 'loro'].map((p) => `${verbo.it}\t${p}\tx\t*x* qui.`)].join('\n') + '\n');
  writeFileSync(join(lezione, 'frasi.tsv'), `n\tfrase\tsituazione\n1\t${frase}\tA una persona sola\n`);

  const contesti: { close(): Promise<void> }[] = [];
  const nuova = async () => { const c = await browser.newContext(opt); contesti.push(c); return c.newPage(); };
  try {
    pulisci([]);                                    // un residuo di una prova caduta
    execFileSync('make', ['-C', join(__dirname, '..', '..'), 'corso', `CORSO=${lezione}`], { stdio: 'ignore' });

    // ---- il volontario: nome, verbo, frase -------------------------------------------------------------
    const v = await nuova();
    emails.push((await signUp(v, 'corsi')).email);
    await v.goto(`/parole/parola/?lingua=${LINGUA}&lezione=${LEZIONE}`);
    await expect(v.locator('#frase')).toHaveText(nome.it);
    await v.locator('[data-chiave="sg"]').fill(nome.sg);
    await v.locator('[data-chiave="pl"]').fill(nome.pl);
    if (test.info().project.name === 'telefono') await senzaScorrimento(v);
    await v.getByRole('button', { name: /Invia/ }).click();
    await expect(v.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    await v.getByRole('button', { name: /Prossima parola/ }).click();
    await expect(v.locator('#frase')).toHaveText(verbo.it);
    await expect(v.locator('#co-verbo-casella')).toBeVisible();            // nessun verbo della lingua: la casella è subito aperta
    await expect(v.getByRole('button', { name: /Invia/ })).toBeDisabled();  // nessuna casella piena
    await v.locator('#co-verbo-casella').fill(verbo.inf);
    for (const k of ['1s', '2s', '3s', '1p', '2p', '3p']) await v.locator(`[data-chiave="${k}"]`).fill(verbo.f(k));
    if (test.info().project.name === 'telefono') await senzaScorrimento(v);
    await v.getByRole('button', { name: /Invia/ }).click();
    await expect(v.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    await v.getByRole('button', { name: /Prossima parola/ }).click();
    await expect(v.locator('#frase')).toHaveText(frase);
    await expect(v.locator('#nota')).toContainText('A una persona sola');
    await v.locator('#testo').fill(`${PREFISSO} aundi ses ${run}?`);
    await v.getByRole('button', { name: /Invia/ }).click();
    await expect(v.getByRole('heading', { name: 'Grazie, è arrivata.' })).toBeVisible();

    // ---- il curatore: corregge il verbo, approva, sceglie -----------------------------------------------
    const cur = await nuova();
    const curEmail = (await signUp(cur, 'curcorsi')).email;
    emails.push(curEmail);
    psql(`INSERT INTO limbas.curators ("UserId", "LanguageCode", "CreatedAt", "RulesVersion") SELECT "Id", '${LINGUA}', now(), 'e2e' FROM limbas.users WHERE "NormalizedEmail" = '${curEmail.toLowerCase()}'`);

    await cur.goto(`/revisione/?lingua=${LINGUA}&q=${PREFISSO}${run}mandigai`);
    await cur.locator('.scelta', { hasText: verbo.inf }).click();
    await expect(cur.getByRole('button', { name: /^Approva tutte e sei/ })).toBeVisible();
    await cur.getByRole('button', { name: /^Correggi/ }).first().click();
    const corretto = `${PREFISSO}${run}mandigo`;
    await cur.locator('#corr-campi [data-chiave="1s"]').fill(corretto);
    await cur.locator('#ok-corr').click();
    await expect(cur.locator('#fatto')).toBeVisible();

    await cur.goto(`/revisione/?lingua=${LINGUA}&q=${PREFISSO}${run}gatt`);
    await cur.locator('.scelta', { hasText: nome.sg }).click();
    await cur.getByRole('button', { name: /^Approva/ }).first().click();
    await expect(cur.locator('#fatto')).toBeVisible();

    await cur.goto(`/revisione/?lingua=${LINGUA}&vista=corso&lezione=${LEZIONE}`);
    const rigaVerbo = cur.locator('#v-corso li', { hasText: verbo.it });
    const forma = rigaVerbo.locator('.co-chip.tab').first();
    await expect(forma).toHaveAttribute('aria-pressed', 'false');
    await forma.click();
    await expect(forma).toHaveAttribute('aria-pressed', 'true');
    await forma.click();                                                      // di nuovo = toglie la scelta
    await expect(forma).toHaveAttribute('aria-pressed', 'false');
    await forma.click();
    await expect(forma).toHaveAttribute('aria-pressed', 'true');
    // se la forma non è più approvata, l'elenco si ricarica e l'avviso resta leggibile
    await cur.route('**/api/v1/review/course/choice', (r) => r.fulfill({ status: 409, json: { error: 'not_approved' } }));
    await rigaVerbo.locator('.co-chip.tab').first().click();
    await expect(cur.locator('#errore')).toContainText('non è più approvata');
    await cur.waitForTimeout(800);
    await expect(cur.locator('#errore')).toContainText('non è più approvata');
    await cur.unroute('**/api/v1/review/course/choice');
    if (test.info().project.name === 'telefono') await senzaScorrimento(cur);

    // ---- la pagina pubblica ---------------------------------------------------------------------------------
    const pubblica = await nuova();
    await pubblica.goto(`/parola/?p=${verbo.it}`);
    await expect(pubblica.getByRole('heading', { name: 'Al presente' })).toBeVisible();
    await expect(pubblica.locator('.co-tab')).toContainText(corretto);
    if (test.info().project.name === 'telefono') await senzaScorrimento(pubblica);
  } finally {
    for (const c of contesti) await c.close().catch(() => {});
    pulisci(emails);
    rmSync(cartella, { recursive: true, force: true });
  }
});

test('corsi: a lezione finita (tutte le schede risposte) si parla della lezione e si riparte dalle parole più usate', async ({ page }) => {
  const { email } = await signUp(page, 'fine');
  try {
    await page.route('**/api/v1/course/next*', (r) => r.fulfill({ json: { finished: true } }));
    await page.goto(`/parole/parola/?lingua=${LINGUA}&lezione=1`);
    await expect(page.getByRole('heading', { name: 'Hai risposto a tutte le schede della lezione 1.' })).toBeVisible();
    await expect(page.getByText('Ora le guarda un curatore')).toBeVisible();
    const vai = page.getByRole('link', { name: /Le parole più usate/ });
    await expect(vai).toHaveAttribute('href', `/parole/parola/?lingua=${LINGUA}`);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
  } finally {
    pulisci([email]);
  }
});
