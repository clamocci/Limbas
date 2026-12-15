// SPDX-License-Identifier: AGPL-3.0-or-later
// Motori di ricerca. Il proxy delle prove è riservato e senza LIMBAS_INDICIZZA: è il caso «spenta». Per gli altri casi si avviano, sulla
// stessa rete delle prove, tre copie del proxy di esercizio (deploy/caddy/Caddyfile.proxy + riservato.caddy, quelli dell'immagine),
// ognuna con le sue variabili: aperto e accesa, aperto e spenta, riservato e accesa.
import { test, expect, type APIRequestContext, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';
import { ADMIN, BASE, GATE_STATO } from '../ambiente';
import { invitaCuratore, signIn, signUp, uniqueEmail } from '../helpers';
import { PRIVATE, PUBBLICHE } from '../../web/src/lib/seo';

const SITO = 'https://limbas.app';
const PROXY = [
  { porta: 8091, accesso: 'aperto', indicizza: 'true' },
  { porta: 8092, accesso: 'aperto', indicizza: '' },
  { porta: 8093, accesso: 'riservato', indicizza: 'true' },
] as const;
const indirizzo = (porta: number) => `http://prove.limbas.localhost:${porta}`;
const [ACCESA, SPENTA, RISERVATA] = PROXY.map((p) => indirizzo(p.porta));
const nome = (porta: number) => `limbas-prove-proxy-${porta}`;
const SENZA_ACCESSO = { cookies: [], origins: [] };
const TUTTO_VIETATO = 'User-agent: *\nDisallow: /';
// La mappa delle parole la fa l'API: si prova all'indirizzo del sito e a quello dell'API, anche scritto in altri modi.
const MAPPA_PAROLE = ['/sitemap-parole.xml', '/api/sitemap-parole.xml', '/api/sitemap-parole.xml/', '/api/Sitemap-Parole.XML', '/api/sitemap%2Dparole.xml', '/sitemap-parole.xml?pagina=1'];
const indirizzi = async (request: APIRequestContext, base: string) =>
  [...(await (await request.get(base + '/sitemap-parole.xml')).text()).matchAll(/<loc>([^<]*)<\/loc>/g)].map((m) => m[1]);

const togli = (porta: number) => { try { execFileSync('docker', ['rm', '-f', nome(porta)], { stdio: 'ignore' }); } catch { /* non c'era */ } };

test.beforeAll(async () => {
  const caddy = resolve(__dirname, '../../deploy/caddy');
  for (const p of PROXY) {
    togli(p.porta);
    execFileSync('docker', ['run', '-d', '--rm', '--name', nome(p.porta), '--network', 'limbas-prove', '-p', `${p.porta}:80`,
      '-e', 'CADDY_TRUSTED_PROXIES=10.213.78.128/25', '-e', `LIMBAS_ACCESSO=${p.accesso}`, ...(p.indicizza ? ['-e', `LIMBAS_INDICIZZA=${p.indicizza}`] : []),
      '-v', `${caddy}/Caddyfile.proxy:/etc/caddy/Caddyfile:ro`, '-v', `${caddy}/riservato.caddy:/etc/caddy/riservato.caddy:ro`, 'caddy:2-alpine'], { stdio: 'ignore' });
  }
  for (const p of PROXY) await expect.poll(async () => (await fetch(`${indirizzo(p.porta)}/api/health`).catch(() => null))?.status ?? 0, { timeout: 30_000 }).toBe(200);
});
test.afterAll(() => { for (const p of PROXY) togli(p.porta); });

const robot = async (request: APIRequestContext, url: string) => (await request.get(url, { maxRedirects: 0 })).headers()['x-robots-tag'];
const canonico = (page: Page) => page.locator('link[rel="canonical"]');
const noindex = (page: Page) => page.locator('meta[name="robots"][content="noindex"]');

test.describe('indicizzazione spenta, o sito riservato: tutto come prima', () => {
  test.use({ storageState: SENZA_ACCESSO });

  test('robots.txt vieta tutto, ogni risposta è noindex e la sitemap non c\'è', async ({ request }) => {
    for (const base of [SPENTA, RISERVATA]) {
      expect(await (await request.get(base + '/robots.txt')).text(), base).toBe(TUTTO_VIETATO);
      for (const p of ['/robots.txt', '/api/health', '/sitemap.xml']) expect(await robot(request, base + p), base + p).toBe('noindex, nofollow');
    }
    for (const p of ['/', '/parole/', '/parola/?p=casa', '/api/v1/home']) expect(await robot(request, SPENTA + p), p).toBe('noindex, nofollow');
    for (const p of MAPPA_PAROLE) {
      expect((await request.get(SPENTA + p)).status(), p).toBe(404);
      expect(await (await request.get(SPENTA + p)).text(), p).not.toContain('<loc>');
      expect((await request.get(RISERVATA + p, { maxRedirects: 0 })).status(), p).toBe(401);
    }
    expect((await request.get(SPENTA + '/sitemap.xml')).status()).toBe(404);
    // dietro l'accesso riservato, anche con la variabile accesa: chi non è entrato non vede niente
    expect((await request.get(RISERVATA + '/sitemap.xml', { maxRedirects: 0 })).status()).toBe(401);
    expect((await request.get(RISERVATA + '/', { maxRedirects: 0 })).status()).toBe(401);
  });

  test('chi è entrato nell\'accesso riservato trova le pagine noindex e nessuna sitemap', async ({ browser }) => {
    const ctx = await browser.newContext({ ...test.info().project.use, storageState: GATE_STATO });
    for (const base of [BASE, RISERVATA]) {
      expect((await ctx.request.get(base + '/sitemap.xml')).status(), base).toBe(404);
      for (const p of MAPPA_PAROLE) expect((await ctx.request.get(base + p)).status(), base + p).toBe(404);
      const r = await ctx.request.get(base + '/parole/');
      expect(r.status(), base).toBe(200);
      expect(r.headers()['x-robots-tag'], base).toBe('noindex, nofollow');
    }
    await ctx.close();
  });
});

test.describe('indicizzazione accesa', () => {
  test.use({ storageState: SENZA_ACCESSO });

  test('robots.txt vieta le sole pagine private, lascia leggere API e file, e indica la sitemap', async ({ request }) => {
    const r = await request.get(ACCESA + '/robots.txt');
    expect(r.status()).toBe(200);
    const testo = await r.text();
    const vietate = [...testo.matchAll(/^Disallow: (.+)$/gm)].map((m) => m[1]);
    expect(vietate).toEqual([...PRIVATE, '/_accesso/', '/api/v1/auth/']);
    expect([...testo.matchAll(/^Sitemap: (.+)$/gm)].map((m) => m[1])).toEqual([`${SITO}/sitemap.xml`, `${SITO}/sitemap-parole.xml`]);
    expect(testo).not.toContain('Disallow: /\n');
  });

  test('niente noindex su pagine pubbliche e file; resta su API, gate e pagine private; la 404 è noindex', async ({ request }) => {
    const casa = await (await request.get(ACCESA + '/')).text();
    const file = casa.match(/(?:src|href)="(\/_astro\/[^"]+)"/)![1];
    for (const p of [...PUBBLICHE, '/parola/?p=casa', '/sitemap.xml', '/sitemap-parole.xml', '/favicon.svg', '/fonts/fonts.css', '/js/testata.js', file]) {
      const r = await request.get(ACCESA + p);
      expect(r.status(), p).toBe(200);
      expect(r.headers()['x-robots-tag'], p).toBeUndefined();
    }
    for (const p of [...PRIVATE, '/revisione/numeri/', '/entra/conferma/', '/_accesso/entra', '/api/health', '/api/v1/home', '/api/v1/search?q=casa', '/api/v1/catalogs/macondo/sdc/latest'])
      expect(await robot(request, ACCESA + p), p).toBe('noindex, nofollow');
    const manca = await request.get(ACCESA + '/pagina-che-non-c-e/');
    expect(manca.status()).toBe(404);
    expect(await manca.text()).toContain('<meta name="robots" content="noindex">');
  });

  test('la sitemap elenca le pagine pubbliche e ognuna si apre a chi non è entrato, con il suo canonical', async ({ page, request }) => {
    test.setTimeout(120_000);
    const r = await request.get(ACCESA + '/sitemap.xml');
    expect(r.headers()['content-type']).toContain('xml');
    const voci = [...(await r.text()).matchAll(/<loc>([^<]*)<\/loc>/g)].map((m) => m[1]);
    expect(voci).toEqual(PUBBLICHE.map((p) => SITO + p));
    const titoli = new Set<string>();
    for (const p of PUBBLICHE) {
      await page.goto(ACCESA + p, { waitUntil: 'networkidle' });
      expect(page.url(), p).toBe(ACCESA + p);          // nessun rinvio a «Entra»
      await expect(canonico(page), p).toHaveAttribute('href', SITO + p);
      await expect(noindex(page), p).toHaveCount(0);
      titoli.add(await page.title());
    }
    expect(titoli.size).toBe(PUBBLICHE.length);
  });

  test('la sitemap delle parole: solo quelle approvate, e l\'indirizzo si apre e ha per canonical se stesso, anche con accenti e apostrofi', async ({ page, browser }) => {
    test.setTimeout(180_000);
    const opt = test.info().project.use;
    const run = Array.from({ length: 6 }, () => 'abcdefghilmnopqrstuvz'[Math.floor(Math.random() * 21)]).join('');
    // una parola italiana nuova e una locale, inventate, con accento, apostrofo, spazio e parentesi
    const italiana = `e2e${run} città d'oro (là)`;
    const locale = `e2e${run} ammèntu ’e 'omo`;
    const attesi = [
      `${SITO}/parola/?p=e2e${run}%20citt%C3%A0%20d%27oro%20(l%C3%A0)`,
      `${SITO}/parola/?s=e2e${run}%20amm%C3%A8ntu%20%E2%80%99e%20%27omo`,
    ];
    const v = await (await browser.newContext(opt)).newPage();
    await signUp(v, 'mappa');
    for (const [forma, italiano] of [[`e2e${run}oro`, italiana], [locale, '']]) {
      await v.goto('/parole/aggiungi/');
      await expect(v.locator('#modulo')).toBeVisible();
      await v.getByRole('radio', { name: 'Sassarese' }).check();
      await v.locator('#forma').fill(forma);
      if (italiano) await v.locator('#italiano').fill(italiano);
      else {
        await v.getByRole('radio', { name: /Non c'è una parola uguale/ }).check();
        await v.locator('#significato').fill('[ESEMPIO] un ricordo di casa');
      }
      await v.getByRole('radio', { name: 'Nome', exact: true }).check();
      await v.getByRole('button', { name: 'Aggiungi la parola' }).click();
      await expect(v.locator('#grazie')).toBeVisible();
    }
    const inAttesa = await indirizzi(page.request, ACCESA);
    for (const u of attesi) expect(inAttesa).not.toContain(u);

    const adm = await (await browser.newContext(opt)).newPage();
    await signIn(adm, ADMIN, 'Admin E2E');
    const email = uniqueEmail('cur');
    const cur = await (await browser.newContext(opt)).newPage();
    await signIn(cur, email, 'Curatore E2E');
    await invitaCuratore(adm, cur, email, 'sdc');
    for (const forma of [`e2e${run}oro`, locale]) {
      await cur.goto(`/revisione/?lingua=sdc&q=${encodeURIComponent(forma)}`);
      await cur.locator('.scelta', { hasText: forma }).click();
      await cur.getByRole('button', { name: /^Approva/ }).first().click();
      await expect(cur.locator('#fatto')).toBeVisible();
    }

    await expect.poll(async () => (await indirizzi(page.request, ACCESA)).filter((u) => attesi.includes(u)).length).toBe(2);
    const tutti = await indirizzi(page.request, ACCESA);
    expect(new Set(tutti).size).toBe(tutti.length);
    for (const u of [...attesi, tutti[0], tutti[Math.floor(tutti.length / 2)], tutti.at(-1)!]) {
      await page.goto(u.replace(SITO, ACCESA));
      await expect(canonico(page), u).toHaveAttribute('href', u);
      await expect(noindex(page), u).toHaveCount(0);
      await expect(page.locator('#categorie section'), u).not.toHaveCount(0);
    }
  });

  test('la pagina di una parola ha titolo, descrizione e canonical con la sua parola, senza altri parametri', async ({ page }) => {
    await page.goto(ACCESA + '/parola/?p=casa&aggiungi=1');
    await expect(canonico(page)).toHaveAttribute('href', `${SITO}/parola/?p=casa`);
    await expect(canonico(page)).toHaveCount(1);
    await expect(page).toHaveTitle('casa · Limbas');
    await expect(page.locator('meta[name="description"]')).toHaveAttribute('content', /«casa»/);
    await expect(page.locator('meta[property="og:url"]')).toHaveAttribute('content', `${SITO}/parola/?p=casa`);
    await expect(page.locator('meta[property="og:title"]')).toHaveAttribute('content', 'casa · Limbas');
    await expect(noindex(page)).toHaveCount(0);
  });

  test('frasi, proverbi, pezzi e autori: si arriva dai collegamenti e ognuno ha il suo canonical', async ({ page, browser }) => {
    // Le «frasi di tutti i giorni» in prova non ci sono: ne aggiunge una chi amministra, e alla fine la toglie.
    const testo = `[ESEMPIO] indicizzata ${Date.now().toString(36)}`;
    const adm = await browser.newContext({ ...test.info().project.use, storageState: GATE_STATO });
    const a = await adm.newPage();
    await signIn(a, ADMIN);
    await a.goto('/frasi/?tipo=frasi');
    await a.getByRole('button', { name: '+ Aggiungi una frase' }).click();
    await a.getByLabel('La frase in italiano').fill(testo);
    await a.getByLabel('Situazione').fill('Salutare');
    await a.getByRole('button', { name: 'Aggiungi', exact: true }).click();
    await expect(a.locator('#elenco li', { hasText: testo })).toBeVisible();
    try {
      for (const [elenco, prefisso] of [
        ['/frasi/', '/frasi/modo/?id='], [`/frasi/?tipo=frasi&q=${encodeURIComponent(testo)}`, '/frase/?id='],
        ['/cultura/poesie/', '/cultura/pezzo/?id='], ['/cultura/autori/', '/cultura/autore/?id='],
      ]) {
        await page.goto(ACCESA + elenco);
        const href = (await page.locator(`main a[href^="${prefisso}"]`).first().getAttribute('href'))!.split('&')[0];
        await page.goto(ACCESA + href);
        await expect(canonico(page), href).toHaveAttribute('href', SITO + href);
        await expect(noindex(page), href).toHaveCount(0);
        await expect(page.locator('meta[property="og:url"]'), href).toHaveAttribute('content', SITO + href);
        await expect(page, href).not.toHaveTitle(/^(Frase|Autore|Cultura|Modo di dire) · Limbas$/);
      }
    } finally {
      const tutto = (await (await adm.request.get(`${BASE}/api/v1/phrases`)).json()) as { daily: { id: string; italian: string }[] };
      for (const f of tutto.daily.filter((f) => f.italian === testo))
        await adm.request.post(`${BASE}/api/v1/phrases/daily/${f.id}/remove`, { headers: { Origin: BASE }, data: { reason: '[ESEMPIO] fine della prova' } });
      await adm.close();
    }
  });

  test('una voce che non c\'è è noindex e senza canonical', async ({ page }) => {
    for (const p of ['/parola/?p=zzqqxx', '/parola/', '/frase/?id=00000000-0000-0000-0000-000000000000', '/frasi/modo/?id=00000000-0000-0000-0000-000000000000', '/cultura/pezzo/?id=non-c-e', '/cultura/autore/?id=00000000-0000-0000-0000-000000000000']) {
      await page.goto(ACCESA + p);
      await expect(noindex(page), p).toHaveCount(1);
      await expect(canonico(page), p).toHaveCount(0);
    }
  });
});
