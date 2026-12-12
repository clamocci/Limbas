// SPDX-License-Identifier: AGPL-3.0-or-later
// L'accesso riservato (deploy/gate + deploy/caddy/riservato.caddy), provato nell'ambiente delle prove, dove il sito sta dietro il gate
// come sulla VM di Macondo. Il resto della suite gira già «dal gate», con il cookie di global-setup: questo file prova il gate stesso.
import { test, expect, type Browser, type BrowserContext } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import http from 'node:http';
import { BASE, HOST, gateNuovoUtente, gateUtenti } from '../ambiente';

const SENZA_ACCESSO = { cookies: [], origins: [] };

/** Un contesto di chi non è mai entrato (le opzioni del progetto, senza il cookie dell'accesso). */
async function anonimo(browser: Browser): Promise<BrowserContext> {
  return browser.newContext({ ...test.info().project.use, storageState: SENZA_ACCESSO });
}

interface Risposta { status: number; headers: Record<string, string | string[] | undefined>; body: string }
interface Richiesta { method?: string; path: string; headers?: Record<string, string>; body?: string }

/** Richiesta con il percorso scritto esattamente come lo diamo (niente normalizzazione di `..`, che un client normale farebbe). */
function cruda(r: Richiesta): Promise<Risposta> {
  return new Promise((ok, no) => {
    const req = http.request({ host: 'prove.limbas.localhost', port: 8090, method: r.method ?? 'GET', path: r.path, headers: { ...r.headers } }, (res) => {
      let b = ''; res.on('data', (d) => (b += d)); res.on('end', () => ok({ status: res.statusCode ?? 0, headers: res.headers, body: b }));
    });
    req.on('error', no);
    req.end(r.body);
  });
}

/** Le stesse richieste, ma da dentro la rete dove sta (finto) Traefik: da lì X-Forwarded-For è creduto, come sulla VM. */
function dalProxyFidato(richieste: Richiesta[]): Risposta[] {
  const script = `
    const http = require('node:http');
    const rich = JSON.parse(process.env.RICH);
    const una = (r) => new Promise((ok, no) => {
      const q = http.request({ host: 'limbas-prove-proxy', port: 8090, method: r.method ?? 'GET', path: r.path, headers: { host: 'prove.limbas.localhost:8090', ...r.headers } }, (res) => {
        let b = ''; res.on('data', (d) => (b += d)); res.on('end', () => ok({ status: res.statusCode, headers: res.headers, body: b }));
      });
      q.on('error', no); q.end(r.body);
    });
    (async () => { const out = []; for (const r of rich) out.push(await una(r)); console.log(JSON.stringify(out)); })();`;
  const out = execFileSync('docker', ['run', '--rm', '--network', 'limbas-prove-traefik', '--ip', '10.213.78.200', '-e', `RICH=${JSON.stringify(richieste)}`, 'node:22-alpine', 'node', '-e', script], { encoding: 'utf8' });
  return JSON.parse(out.trim().split('\n').pop()!);
}

const form = (o: Record<string, string>) => new URLSearchParams(o).toString();
const HTML = { Accept: 'text/html' };
const FORM = { 'Content-Type': 'application/x-www-form-urlencoded' };

test.describe('accesso riservato', () => {
  test('senza credenziali nessuna pagina si apre e si va su «Entra», con il ritorno dove si voleva andare', async ({ browser }) => {
    const ctx = await anonimo(browser);
    const page = await ctx.newPage();
    for (const [percorso, atteso] of [['/', '/'], ['/parole/', '/parole/'], ['/cultura/', '/cultura/'], ['/parola/?p=casa&x=1', '/parola/?p=casa&x=1']] as const) {
      await page.goto(percorso);
      await expect(page).toHaveURL(new RegExp('/_accesso/entra\\?next=' + encodeURIComponent(atteso).replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '$'));
      await expect(page.getByRole('heading', { name: 'Entra', level: 1 })).toBeVisible();
      await expect(page.getByLabel('Nome utente')).toBeVisible();
      await expect(page.getByLabel('Password')).toBeVisible();
    }
    // l'API: 401 per chi non è entrato, anche con le pagine in cache altrove
    for (const p of ['/api/v1/home', '/api/v1/search?q=casa', '/api/v1/archive', '/api/v1/phrases', '/api/v1/me']) {
      const r = await ctx.request.get(BASE + p);
      expect(r.status(), p).toBe(401);
      expect(await r.text()).not.toContain('"words"');
    }
    await ctx.close();
  });

  test('robots.txt vieta tutto e ogni risposta dice noindex, anche prima di entrare', async ({ browser }) => {
    const ctx = await anonimo(browser);
    const r = await ctx.request.get(BASE + '/robots.txt');
    expect(r.status()).toBe(200);
    expect(await r.text()).toBe('User-agent: *\nDisallow: /');
    for (const p of ['/robots.txt', '/_accesso/entra', '/', '/api/health', '/api/v1/catalogs/macondo/sdc/latest', '/api/v1/home'])
      expect((await ctx.request.get(BASE + p, { maxRedirects: 0 })).headers()['x-robots-tag'], p).toBe('noindex, nofollow');
    // e dopo l'accesso
    const prop = await browser.newContext({ ...test.info().project.use });
    expect((await prop.request.get(BASE + '/parole/')).headers()['x-robots-tag']).toBe('noindex, nofollow');
    await prop.close(); await ctx.close();
  });

  test('credenziali giuste: si entra, il cookie ha i flag giusti, il sito funziona, «Esci» chiude', async ({ browser }) => {
    const pw = gateNuovoUtente('prova-ingresso');
    const ctx = await anonimo(browser);
    const page = await ctx.newPage();
    await page.goto('/parole/');
    await page.getByLabel('Nome utente').fill('prova-ingresso');
    await page.getByLabel('Password').fill(pw);
    await page.getByRole('button', { name: /Entra/ }).click();
    await expect(page).toHaveURL(/\/parole\/$/);
    await expect(page.getByRole('link', { name: 'Archivio' }).or(page.locator('.testata-wrap')).first()).toBeVisible();
    const c = (await ctx.cookies()).find((x) => x.name.endsWith('limbas_accesso'))!;
    expect(c).toBeTruthy();
    expect(c.httpOnly).toBe(true);
    expect(c.secure).toBe(true);
    expect(c.sameSite).toBe('Lax');
    const giorni = (c.expires - Date.now() / 1000) / 86400;
    expect(giorni).toBeGreaterThan(29.9);
    expect(giorni).toBeLessThan(30.1);
    expect(c.name.startsWith('__Host-')).toBe(true);
    // il sito vero, API compresa
    expect((await ctx.request.get(BASE + '/api/v1/home')).status()).toBe(200);
    await page.goto('/cultura/');
    await expect(page).toHaveURL(/\/cultura\/$/);
    // già dentro: la pagina «Entra» lo dice e offre «Esci»
    await page.goto('/_accesso/entra');
    await expect(page.getByRole('heading', { name: 'Sei già dentro' })).toBeVisible();
    await page.getByRole('button', { name: 'Esci' }).click();
    await expect(page).toHaveURL(/\/_accesso\/entra$/);
    await page.goto('/parole/?dopo-esci=1');      // un indirizzo mai visto: il browser non può servirlo dalla sua copia
    await expect(page).toHaveURL(/\/_accesso\/entra\?next=/);
    expect((await ctx.request.get(BASE + '/api/v1/home')).status()).toBe(401);
    await ctx.close();
    gateUtenti('togli', 'prova-ingresso');
  });

  test('credenziali sbagliate: la stessa risposta per un utente che non c\'è e per una password sbagliata', async ({ browser }) => {
    gateNuovoUtente('prova-errori');
    const ctx = await anonimo(browser);
    const page = await ctx.newPage();
    const testi: string[] = [];
    for (const [u, p] of [['prova-errori', 'password-sbagliata-1'], ['nessuno-qui', 'password-sbagliata-1']]) {
      await page.goto('/_accesso/entra');
      await page.getByLabel('Nome utente').fill(u);
      await page.getByLabel('Password').fill(p);
      await page.getByRole('button', { name: /Entra/ }).click();
      await expect(page.getByRole('alert')).toHaveText('Nome utente o password non corretti.');
      testi.push(await page.getByRole('alert').innerText());
      expect((await ctx.cookies()).filter((x) => x.name.endsWith('limbas_accesso'))).toHaveLength(0);
    }
    expect(testi[0]).toBe(testi[1]);
    await ctx.close();
    gateUtenti('togli', 'prova-errori');
  });

  test('dopo cinque errori l\'IP si ferma anche con la password giusta; un altro IP no; l\'IP scritto da chi chiama non conta', async () => {
    const pw = gateNuovoUtente('prova-limite');
    const ip = `198.51.100.${10 + Math.floor(Math.random() * 200)}`;
    const altro = `203.0.113.${10 + Math.floor(Math.random() * 200)}`;
    const tentativo = (utente: string, password: string, xff: string): Richiesta => ({ method: 'POST', path: '/_accesso/entra', headers: { ...FORM, 'X-Forwarded-For': xff }, body: form({ utente, password }) });
    // Da dentro la rete di Traefik: l'IP del visitatore è quello scritto nella catena.
    const r = dalProxyFidato([
      ...Array.from({ length: 5 }, () => tentativo('prova-limite', 'no-no-no-no-no', ip)),
      tentativo('prova-limite', pw, ip),                     // password giusta, ma l'IP è fermo
      tentativo('prova-limite', pw, altro),                  // un altro IP entra
      tentativo('prova-limite', pw, `${altro}, ${ip}`),      // l'ultimo della catena è quello vero: fermo
    ]);
    expect(r.slice(0, 5).map((x) => x.status)).toEqual([401, 401, 401, 401, 401]);
    expect(r[5].status).toBe(429);
    expect(r[5].headers['set-cookie']).toBeUndefined();
    expect(Number(r[5].headers['retry-after'])).toBeGreaterThan(0);
    expect(r[5].body).toContain('Troppi tentativi');
    expect(r[6].status).toBe(303);
    expect(r[7].status).toBe(429);
    // Dal computer (non fidato) un X-Forwarded-For falso non fa cambiare IP: cinque errori con indirizzi sempre diversi fermano lo stesso
    const stesso = Array.from({ length: 5 }, (_, i) => cruda(tentativo('prova-limite', 'no-no-no-no-no', `192.0.2.${i + 1}`)));
    expect((await Promise.all(stesso)).map((x) => x.status).every((s) => s === 401 || s === 429)).toBe(true);
    expect((await cruda(tentativo('prova-limite', pw, '192.0.2.200'))).status).toBe(429);
    gateUtenti('togli', 'prova-limite');
    // Chi era stato fermato dal computer lo resta per dieci minuti: qui si deve poter riprendere subito a lavorare.
    // (Il sito delle prove vede il computer come un solo IP: il limite è stato fatto scattare solo con utenti inesistenti? No: con un utente vero,
    //  quindi lo si libera riavviando il gate, che tiene il limite in memoria.)
    execFileSync('docker', ['restart', 'limbas-prove-gate'], { stdio: 'ignore' });
    for (let i = 0; i < 30; i++) { try { if ((await cruda({ path: '/_accesso/salute' })).status === 200) break; } catch { /* riparte */ } await new Promise((ok) => setTimeout(ok, 500)); }
  });

  test('un utente tolto perde la sessione entro un minuto; un cookie manomesso o inventato non vale', async ({ browser }) => {
    const pw = gateNuovoUtente('prova-tolto');
    const ctx = await anonimo(browser);
    const page = await ctx.newPage();
    await page.goto('/_accesso/entra?next=/parole/');
    await page.getByLabel('Nome utente').fill('prova-tolto');
    await page.getByLabel('Password').fill(pw);
    await page.getByRole('button', { name: /Entra/ }).click();
    await expect(page).toHaveURL(/\/parole\/$/);

    // manomesso: stesso payload di un'altra persona, firma di prima
    const c = (await ctx.cookies()).find((x) => x.name.endsWith('limbas_accesso'))!;
    const [payload, firma] = c.value.split('.');
    const altro = Buffer.from(JSON.stringify({ ...JSON.parse(Buffer.from(payload, 'base64url').toString()), u: 'e2e' })).toString('base64url');
    const manomesso = await browser.newContext({ ...test.info().project.use, storageState: { cookies: [{ ...c, value: `${altro}.${firma}` }], origins: [] } });
    expect((await manomesso.request.get(BASE + '/api/v1/home')).status()).toBe(401);
    const inventato = await browser.newContext({ ...test.info().project.use, storageState: { cookies: [{ ...c, value: 'eyJ1IjoiZTJlIiwidiI6MSwiZSI6OTk5OTk5OTk5OX0.AAAA' }], origins: [] } });
    expect((await inventato.request.get(BASE + '/api/v1/home')).status()).toBe(401);
    await manomesso.close(); await inventato.close();

    // tolto: dopo al più qualche secondo (il gate rilegge il file ogni 5) non entra più, e rientrando con lo stesso nome la sessione di prima resta morta
    expect((await ctx.request.get(BASE + '/api/v1/home')).status()).toBe(200);
    gateUtenti('togli', 'prova-tolto');
    await expect.poll(async () => (await ctx.request.get(BASE + '/api/v1/home')).status(), { timeout: 20_000, intervals: [1000] }).toBe(401);
    await page.goto('/parole/?dopo-tolto=1');
    await expect(page).toHaveURL(/\/_accesso\/entra\?next=/);
    const pw2 = gateNuovoUtente('prova-tolto');
    await new Promise((ok) => setTimeout(ok, 2000));
    expect((await ctx.request.get(BASE + '/api/v1/home')).status()).toBe(401);
    expect(pw2).not.toBe(pw);
    await ctx.close();
    gateUtenti('togli', 'prova-tolto');
  });

  test('«?next=» non porta mai fuori dal sito', async () => {
    const pw = gateNuovoUtente('prova-next');
    // Si prova da dentro la rete fidata, con IP finti: i tentativi non toccano il limite del computer.
    const ip = `198.51.100.${10 + Math.floor(Math.random() * 200)}`;
    const next = ['https://evil.example/x', '//evil.example/x', '/\\evil.example', 'javascript:alert(1)', '/%0d%0aSet-Cookie:x=1', 'http://prove.limbas.localhost:8090@evil.example/'];
    const r = dalProxyFidato(next.map((n) => ({ method: 'POST', path: '/_accesso/entra', headers: { ...FORM, 'X-Forwarded-For': ip }, body: form({ utente: 'prova-next', password: pw, next: n }) })));
    for (const x of r) {
      expect(x.status).toBe(303);
      // Un percorso interno (anche con %0d%0a scritto come testo: non è un a capo vero) oppure «/»: mai un altro sito.
      expect(String(x.headers.location)).toMatch(/^\/(?![\/\\])[^\r\n\\]*$/);
    }
    expect(r.slice(0, 4).map((x) => x.headers.location)).toEqual(['/', '/', '/', '/']);
    gateUtenti('togli', 'prova-next');
  });

  test('le tre eccezioni passano senza accesso, solo con quel metodo e quel percorso; tutto il resto no', async () => {
    const libero = async (r: Richiesta) => (await cruda(r));
    // 1. PUT del sorgente: arriva all'API (che chiede il suo token e risponde in JSON), non si ferma al gate
    const put = await libero({ method: 'PUT', path: '/api/v1/projects/macondo/source', headers: { 'Content-Type': 'application/json' }, body: '{}' });
    expect(put.status).toBe(401);
    expect(put.body).toContain('"error"');
    expect(put.body).not.toContain('Serve l\'accesso');
    // 2. cataloghi
    const cat = await libero({ path: '/api/v1/catalogs/macondo/sdc/latest' });
    expect(cat.status).toBe(200);
    expect(JSON.parse(cat.body)).toBeTruthy();
    // 3. salute
    const salute = await libero({ path: '/api/health' });
    expect(salute.status).toBe(200);
    expect(JSON.parse(salute.body).status).toBe('ok');
    // fuori dalle eccezioni: il gate (401 senza corpo dell'API)
    const chiusi: Richiesta[] = [
      { method: 'GET', path: '/api/v1/projects/macondo/source' },
      { method: 'POST', path: '/api/v1/projects/macondo/source' },
      { method: 'DELETE', path: '/api/v1/projects/macondo/source' },
      { method: 'PUT', path: '/api/v1/projects/macondo/source/x' },
      { method: 'POST', path: '/api/v1/catalogs/macondo/sdc/latest' },
      { method: 'PUT', path: '/api/v1/catalogs/macondo/sdc/latest' },
      { method: 'GET', path: '/api/v1/catalogs' },
      { method: 'GET', path: '/api/v1/catalogs/' },
      { method: 'POST', path: '/api/health' },
      { method: 'GET', path: '/api/health/' },
      { method: 'GET', path: '/api/healthz' },
      { method: 'GET', path: '/API/health' },
      { method: 'GET', path: '/api/v1/me' },
      { method: 'GET', path: '/api/v1/home' },
      { method: 'GET', path: '/' },
    ];
    for (const r of chiusi) {
      const x = await libero({ ...r, headers: { Accept: 'application/json' } });
      expect(x.status, `${r.method} ${r.path}`).toBe(401);
      expect(x.body, `${r.method} ${r.path}`).toBe('Serve l\'accesso.');
    }
    // I percorsi scritti in modo anomalo non arrivano nemmeno al gate: 400, per chiunque.
    for (const r of [
      { method: 'PUT', path: '/api/v1/projects//source' },
      { method: 'PUT', path: '/api/v1/projects/../source' },
      { method: 'GET', path: '/api/v1/catalogs/macondo/../../me' },
      { method: 'GET', path: '/api/v1/catalogs/macondo/%2e%2e/%2e%2e/me' },
      { method: 'GET', path: '/api/v1/catalogs/macondo%2F..%2F..%2Fme' },
      { method: 'GET', path: '/api/v1/catalogs/macondo/sdc/latest%00' },
      { method: 'GET', path: '/api/health%2f..%2fv1/me' },
    ]) {
      const x = await libero({ ...r, headers: { Accept: 'application/json' } });
      expect(x.status, `${r.method} ${r.path}`).toBe(400);
      expect(x.body, `${r.method} ${r.path}`).toBe('Percorso non valido.');
    }
  });

  test('i corpi delle richieste hanno un tetto: un megabyte per tutto, di più solo per i file; anche per chi non è entrato', async () => {
    const corpo = (mb: number) => JSON.stringify({ x: 'a'.repeat(Math.floor(mb * 1024 * 1024)) });
    const H = { 'Content-Type': 'application/json', Origin: BASE };
    for (const [metodo, path] of [['PUT', '/api/v1/me'], ['POST', '/api/v1/reports'], ['POST', '/api/v1/auth/login'], ['POST', '/api/v1/units/00000000-0000-0000-0000-000000000000/proposals']] as const) {
      const x = await cruda({ method: metodo, path, headers: H, body: corpo(1.5) });
      expect(x.status, `${metodo} ${path}`).toBe(413);
    }
    expect((await cruda({ method: 'POST', path: '/_accesso/entra', headers: FORM, body: 'x=' + 'a'.repeat(2 * 1024 * 1024) })).status).toBe(413);
    // il sorgente di un progetto: fino a 8 MiB arriva all'API (che chiede il token), oltre no
    const tre = await cruda({ method: 'PUT', path: '/api/v1/projects/macondo/source', headers: H, body: corpo(3) });
    expect(tre.status).toBe(401);
    expect(tre.body).toContain('"error"');
    expect((await cruda({ method: 'PUT', path: '/api/v1/projects/macondo/source', headers: H, body: corpo(8.5) })).status).toBe(413);
    // le rotte dei file: oltre il tetto del file no (2 MB più il modulo), sotto sì (arrivano al gate: 401 per chi non è entrato)
    for (const path of ['/api/v1/me/avatar', '/api/v1/words', '/api/v1/sayings', '/api/v1/units/00000000-0000-0000-0000-000000000000/proposals/voice']) {
      expect((await cruda({ method: path.endsWith('avatar') ? 'PUT' : 'POST', path, headers: H, body: corpo(2.5) })).status, path).toBe(413);
      expect((await cruda({ method: path.endsWith('avatar') ? 'PUT' : 'POST', path, headers: H, body: corpo(1.9) })).status, path).toBe(401);
    }
  });

  test('l\'IP del visitatore: dal computer X-Forwarded-For scritto da chi chiama si butta; da Traefik si crede, con l\'ultimo indirizzo non fidato', async () => {
    const eco = (xff?: string): Richiesta => ({ path: '/__e2e/eco', headers: { ...(xff ? { 'X-Forwarded-For': xff, 'X-Forwarded-Proto': 'https' } : {}) } });
    const dalComputer = JSON.parse((await cruda(eco('1.2.3.4, 5.6.7.8'))).body);
    expect(dalComputer.xff).not.toContain('1.2.3.4');
    expect(dalComputer.xff).not.toContain('5.6.7.8');
    expect(dalComputer.xff).toMatch(/^[0-9a-f.:]+$/);
    expect(dalComputer.xff.includes(',')).toBe(false);
    expect(dalComputer.proto).toBe('http');          // anche X-Forwarded-Proto scritto da chi chiama non conta
    const [a, b, c] = dalProxyFidato([eco('203.0.113.5'), eco('9.9.9.9, 203.0.113.5'), eco()]).map((x) => JSON.parse(x.body));
    expect(a.xff).toBe('203.0.113.5');
    expect(a.proto).toBe('https');                   // Traefik dice https: l'API lo sa
    expect(b.xff).toBe('203.0.113.5');               // una catena: vale l'ultimo indirizzo non fidato, non il primo
    expect(c.xff).toBe('10.213.78.200');             // senza intestazione: l'indirizzo della connessione
    // lo stesso vale per il gate: un tentativo con un IP scritto da chi chiama conta sull'IP vero (provato nel test del limite)
  });

  test('il gate non apre altro che le sue pagine, i caratteri e la salute', async ({ browser }) => {
    const ctx = await anonimo(browser);
    expect((await cruda({ path: '/_accesso/fonts/..%2Fserver.mjs' })).status).toBe(400);   // il percorso anomalo non arriva nemmeno al gate
    for (const p of ['/_accesso/', '/_accesso/utenti.json', '/_accesso/fonts/fonts.css', '/_accesso/fonti']) {
      const r = await cruda({ path: p });
      expect(r.status, p).toBe(404);
      expect(r.body.includes('scrypt'), p).toBe(false);
    }
    expect((await cruda({ path: '/_accesso/fonts/Archivo-latin.woff2' })).status).toBe(200);
    expect((await cruda({ path: '/_accesso/fonts.css' })).status).toBe(200);
    await ctx.close();
    expect(HOST).toBe('prove.limbas.localhost:8090');
  });
});

test.describe('accesso in sola lettura', () => {
  /** Vero se il proxy ferma una scrittura di questo contesto (l'API, con l'Origin giusto, risponde altro). */
  const bloccato = async (ctx: BrowserContext) => (await (await ctx.request.post(BASE + '/api/v1/auth/login', { data: {}, headers: { Origin: BASE } })).text()).includes('read_only');
  const ENTRA = async (browser: Browser, nome: string, pw: string) => {
    const ctx = await anonimo(browser);
    const page = await ctx.newPage();
    await page.goto('/_accesso/entra?next=/parole/');
    await page.getByLabel('Nome utente').fill(nome);
    await page.getByLabel('Password').fill(pw);
    await page.getByRole('button', { name: /Entra/ }).click();
    await expect(page).toHaveURL(/\/parole\/$/);
    return { ctx, page };
  };
  const SCRITTURE: Array<[string, string, string?]> = [
    ['POST', '/api/v1/units/00000000-0000-0000-0000-000000000000/proposals/voice', '{}'],
    ['POST', '/api/v1/reports', '{}'],
    ['POST', '/api/v1/auth/login', '{"identifier":"x","password":"y"}'],
    ['POST', '/api/v1/auth/register', '{"email":"x@esempio.it","username":"xxx","password":"una-password-lunga","acceptTerms":true,"over14":true}'],
    ['POST', '/api/v1/auth/password/forgot', '{"email":"x@esempio.it"}'],
    ['POST', '/api/v1/auth/password/reset', '{"token":"x","password":"una-password-lunga"}'],
    ['POST', '/api/v1/auth/confirm', '{"token":"x"}'],
    ['POST', '/api/v1/me/password', '{"current":"x","new":"y"}'],
    ['GET', '/api/v1/auth/macondo/start'],
    ['GET', '/api/v1/AUTH/macondo/start'],
    ['POST', '/api/v1/auth/macondo/callback', '{}'],
    ['DELETE', '/api/v1/me/avatar'],
    ['PUT', '/api/v1/me/avatar', '{}'],
    ['PATCH', '/api/v1/me', '{}'],
  ];

  test('chi è in sola lettura guarda e basta: pagine e letture sì, ogni scrittura e ogni accesso con un account 403 read_only', async ({ browser }) => {
    const pw = gateNuovoUtente('prova-lettura', true);
    const { ctx, page } = await ENTRA(browser, 'prova-lettura', pw);
    for (const p of ['/', '/parole/', '/cultura/']) {
      await page.goto(p);
      await expect(page).toHaveURL(new RegExp(p === '/' ? '/$' : p + '$'));
      await expect(page.locator('.testata-wrap')).toBeVisible();
    }
    for (const p of ['/api/v1/home', '/api/v1/auth/providers'])
      expect((await ctx.request.get(BASE + p)).status(), p).toBe(200);
    for (const [metodo, percorso, corpo] of SCRITTURE) {
      const r = await ctx.request.fetch(BASE + percorso, { method: metodo, data: corpo, headers: corpo ? { 'Content-Type': 'application/json' } : {}, maxRedirects: 0 });
      expect(r.status(), `${metodo} ${percorso}`).toBe(403);
      expect(await r.json(), `${metodo} ${percorso}`).toEqual({ error: 'read_only' });
      expect(r.headers()['content-type']).toContain('application/json');
    }
    // OPTIONS è una lettura: non lo ferma il ruolo (risponde l'API)
    expect(await (await ctx.request.fetch(BASE + '/api/v1/home', { method: 'OPTIONS' })).text()).not.toContain('read_only');
    // un'intestazione scritta da chi chiama non cambia niente
    for (const falso of ['pieno', 'lettura', '']) {
      const r = await ctx.request.post(BASE + '/api/v1/auth/login', { data: {}, headers: { 'X-Accesso-Ruolo': falso, 'X-Accesso-Cookie': 'x=1' } });
      expect(r.status(), `intestazione «${falso}»`).toBe(403);
    }
    await ctx.close();
    gateUtenti('togli', 'prova-lettura');
  });

  test('i percorsi scritti in modo anomalo sono rifiutati per ogni ruolo e prima di ogni altra regola; quelli veri passano', async () => {
    const entra = async (nome: string, pw: string) => {
      const r = await cruda({ method: 'POST', path: '/_accesso/entra', headers: FORM, body: form({ utente: nome, password: pw }) });
      expect(r.status).toBe(303);
      return String(([] as string[]).concat(r.headers['set-cookie'] ?? []).find((c) => c.startsWith('__Host-limbas_accesso'))).split(';')[0];
    };
    const lettura = await entra('prova-percorsi-l', gateNuovoUtente('prova-percorsi-l', true));
    const pieno = await entra('prova-percorsi-p', gateNuovoUtente('prova-percorsi-p'));
    const ANOMALI = [
      '/api/v1/x/../auth/macondo/start', '/api/v1/x/./auth/macondo/start', '/api/v1/./auth/macondo/start', '/api/v1/x/..',
      '/api/v1/x/%2e%2e/auth/macondo/start', '/api/v1/x/%2E%2E/auth/macondo/start', '/api/v1/x/.%2e/auth/macondo/start', '/api/v1/x/%2e./auth/macondo/start',
      '/api/v1/x%2f..%2fauth/macondo/start', '/api/v1/x%2Fauth', '/api/v1/x%5c..%5cauth', '/api/v1/x%5Cauth', '/api/v1/x\\auth',
      '//api/v1/home', '/api//v1/auth/macondo/start', '/api/v1//auth/macondo/start', '/api/v1/auth//macondo/start',
      '/api/v1/auth;x/macondo/start', '/api/v1/home;jsessionid=1', '/api/v1/x/..;/auth/macondo/start',
      '/api/v1/%252e%252e/auth/macondo/start', '/api/v1/x%252fauth', '/api/v1/x%255cauth', '/api/v1/home%00', '/api/v1/home%0d%0a', '/parole/%2e%2e/%2e%2e/',
      '/_accesso/../api/v1/home',
    ];
    for (const [ruolo, cookie] of [['lettura', lettura], ['pieno', pieno], ['anonimo', '']] as const) {
      for (const p of ANOMALI) {
        const x = await cruda({ path: p, headers: { ...(cookie ? { Cookie: cookie } : {}), Accept: 'application/json' } });
        expect(x.status, `${ruolo} GET ${p}`).toBe(400);
        expect(x.body, `${ruolo} GET ${p}`).toBe('Percorso non valido.');
        const y = await cruda({ method: 'POST', path: p, headers: { ...(cookie ? { Cookie: cookie } : {}), Origin: BASE, 'Content-Type': 'application/json' }, body: '{}' });
        expect(y.status, `${ruolo} POST ${p}`).toBe(400);
      }
    }
    // Tutto ciò che il sito usa davvero passa (anche con `//`, `..` o `;` nella query, che non fa parte del percorso).
    for (const [ruolo, cookie] of [['lettura', lettura], ['pieno', pieno]] as const) {
      for (const p of ['/', '/parole/', '/cultura/', '/parola/?p=casa&x=1', '/parole/?p=a//b&q=../x;y&n=%2e%2e', '/api/v1/home', '/api/v1/auth/providers', '/api/health', '/robots.txt', '/_accesso/entra', '/.well-known/x']) {
        const x = await cruda({ path: p, headers: { Cookie: cookie } });
        expect(x.status, `${ruolo} GET ${p}`).not.toBe(400);
        expect(x.status, `${ruolo} GET ${p}`).toBeLessThan(500);
      }
    }
    // la sola lettura regge anche senza trucchi di percorso
    expect((await cruda({ path: '/api/v1/auth/macondo/start', headers: { Cookie: lettura } })).status).toBe(403);
    expect((await cruda({ path: '/api/v1/auth/providers', headers: { Cookie: lettura } })).status).toBe(200);
    gateUtenti('togli', 'prova-percorsi-l'); gateUtenti('togli', 'prova-percorsi-p');
  });

  test('l\'intestazione X-Accesso-Ruolo mandata da chi ha il ruolo pieno non toglie nulla e da chi non è entrato non apre nulla', async ({ browser }) => {
    const anon = await anonimo(browser);
    const r = await anon.request.get(BASE + '/api/v1/home', { headers: { 'X-Accesso-Ruolo': 'pieno' } });
    expect(r.status()).toBe(401);
    expect((await anon.request.post(BASE + '/api/v1/auth/login', { data: {}, headers: { 'X-Accesso-Ruolo': 'pieno' } })).status()).toBe(401);
    await anon.close();
  });

  test('la fascia compare e «Contribuisci» ed «Entra» spariscono; per chi ha il ruolo pieno niente cambia', async ({ browser }) => {
    const pwL = gateNuovoUtente('prova-fascia', true);
    const { ctx, page } = await ENTRA(browser, 'prova-fascia', pwL);
    const telefono = test.info().project.name === 'telefono';
    const cookie = (await ctx.cookies()).find((c) => c.name === 'limbas_lettura')!;
    expect(cookie.value).toBe('1');
    expect(cookie.httpOnly).toBe(false);
    expect(cookie.secure).toBe(true);
    expect(cookie.sameSite).toBe('Lax');
    expect((cookie.expires - Date.now() / 1000) / 86400).toBeGreaterThan(29.9);
    for (const p of ['/', '/parole/', '/cultura/']) {
      await page.goto(p);
      await expect(page.getByRole('status').filter({ hasText: 'Stai guardando Limbas in sola lettura: non si può proporre né entrare con un account.' })).toBeVisible();
      await expect(page.locator('#contrib-box')).toBeHidden();
      if (!telefono) await expect(page.locator('#progetto-btn')).toBeVisible();
      await expect(page.locator('#user-slot')).toBeHidden();
      await expect(page.locator('#user-entra')).toBeHidden();
    }
    if (telefono) {
      await page.locator('#menu-tel').click();
      await expect(page.locator('#menu-pannello')).toBeVisible();
      await expect(page.locator('#pannello-voci a:not(.mp-sub)', { hasText: 'Parole' })).toBeVisible();
      await expect(page.locator('#pannello-voci .mp-et:not(.mp-pr)')).toBeHidden();
      await expect(page.locator('#pannello-voci a.mp-sub:not(.mp-pr)')).toHaveCount(8);
      await expect(page.locator('#pannello-voci .mp-et.mp-pr')).toBeVisible();
      await expect(page.locator('#pannello-voci a.mp-sub.mp-pr')).toHaveCount(2);
      await expect(page.locator('#pannello-voci a.mp-sub.mp-pr').first()).toBeVisible();
      await expect(page.locator('#pannello-voci a.mp-sub.mp-pr').last()).toBeVisible();
      await expect(page.locator('#pannello-voci .mp-sg:not(.mp-sg-vuota)').first()).toBeHidden();
      await expect(page.locator('#pannello-voci a.mp-sub:not(.mp-pr)').first()).toBeHidden();
      await expect(page.locator('#mp-utente')).toBeHidden();
    }
    // passa a pieno: alla richiesta dopo il cookie di cortesia sparisce e la fascia non c'è più (la sessione resta)
    gateUtenti('ruolo', 'prova-fascia', 'pieno');
    await expect.poll(async () => await bloccato(ctx), { timeout: 15_000, intervals: [500] }).toBe(false);
    await page.goto('/parole/?pieno=1');
    await expect(page.getByRole('status').filter({ hasText: 'sola lettura' })).toHaveCount(0);
    expect((await ctx.cookies()).find((c) => c.name === 'limbas_lettura')).toBeUndefined();
    if (!telefono) await expect(page.locator('#contrib-box')).toBeVisible();
    await expect(page.locator('#user-slot')).toBeVisible();
    // e di nuovo a lettura: cambia subito, la fascia torna
    gateUtenti('ruolo', 'prova-fascia', 'lettura');
    await expect.poll(async () => await bloccato(ctx), { timeout: 15_000, intervals: [500] }).toBe(true);
    await page.goto('/parole/?lettura=1');
    await expect(page.getByRole('status').filter({ hasText: 'sola lettura' })).toBeVisible();
    // «Esci» toglie anche il cookie di cortesia
    await page.goto('/_accesso/entra');
    await page.getByRole('button', { name: 'Esci' }).click();
    expect((await ctx.cookies()).find((c) => c.name === 'limbas_lettura')).toBeUndefined();
    await ctx.close();
    gateUtenti('togli', 'prova-fascia');
  });

  test('chi ha il ruolo pieno (l\'utente delle altre prove) non ha né fascia né blocchi', async ({ page, request }) => {
    await page.goto('/parole/');
    await expect(page.locator('.fascia-lettura')).toHaveCount(0);
    expect((await page.context().cookies()).find((c) => c.name === 'limbas_lettura')).toBeUndefined();
    const r = await request.post(BASE + '/api/v1/auth/login', { data: {}, headers: { 'X-Accesso-Ruolo': 'lettura', Origin: BASE } });
    expect(await r.text()).not.toContain('read_only');   // la risposta è dell'API (bad_origin o altro), non del blocco
    if (test.info().project.name !== 'telefono') await expect(page.locator('#contrib-box')).toBeVisible();
  });
});

