// SPDX-License-Identifier: AGPL-3.0-or-later
// Motori di ricerca: ogni pagina è classificata (lib/seo.ts), la sitemap ha le pubbliche e solo quelle, ognuna con titolo, descrizione,
// canonical e Open Graph propri; le private sono `noindex` e il proxy (riservato.caddy) le conosce tutte.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, statSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';
import { PUBBLICHE, PER_VOCE, PRIVATE, BOZZE } from '../src/lib/seo.ts';
import { breve } from '../src/lib/seo-pagina.ts';
import { paginaParola } from '../src/lib/indirizzi.ts';
import config from '../astro.config.mjs';

const SITO = 'https://limbas.app';
const radice = new URL('..', import.meta.url).pathname;
const fuori = mkdtempSync(join(tmpdir(), 'limbas-seo-'));
const file = (d, est) => readdirSync(d).flatMap((n) => { const p = join(d, n); return statSync(p).isDirectory() ? file(p, est) : p.endsWith(est) ? [p] : []; });
const privata = (p) => PRIVATE.some((q) => p.startsWith(q));
const percorsoDi = (rel) => ('/' + rel.replace(/(^|\/)index\.(astro|html)$/, '$1').replace(/\.(astro|html)$/, '/'));
const pagina = (p) => readFileSync(join(fuori, p, 'index.html'), 'utf8');
const attr = (html, re) => html.match(re)?.[1];
const titolo = (h) => attr(h, /<title>([^<]*)<\/title>/);
const meta = (h, nome) => attr(h, new RegExp(`<meta (?:name|property)="${nome}" content="([^"]*)"`));
const canonico = (h) => attr(h, /<link rel="canonical" href="([^"]*)"/);

before(() => { execFileSync('npx', ['astro', 'build', '--outDir', fuori], { cwd: radice, stdio: 'pipe' }); });
after(() => rmSync(fuori, { recursive: true, force: true }));

test('ogni pagina di src/pages sta in uno solo dei tre elenchi, e gli elenchi non hanno voci inventate', () => {
  const pagine = file(join(radice, 'src/pages'), '.astro').map((p) => percorsoDi(relative(join(radice, 'src/pages'), p))).filter((p) => p !== '/404/');
  for (const p of pagine) assert.equal([PUBBLICHE.includes(p), PER_VOCE.includes(p), privata(p), BOZZE.includes(p)].filter(Boolean).length, 1, p);
  for (const p of [...PUBBLICHE, ...PER_VOCE, ...PRIVATE, ...BOZZE]) assert.ok(pagine.includes(p), `${p} non è una pagina`);
});

test('la sitemap ha tutte le pagine pubbliche e nessuna privata o di una voce', () => {
  const xml = readFileSync(join(fuori, 'sitemap.xml'), 'utf8');
  const voci = [...xml.matchAll(/<loc>([^<]*)<\/loc>/g)].map((m) => m[1]);
  assert.deepEqual(voci, PUBBLICHE.map((p) => SITO + p));
  for (const v of voci) assert.ok(!privata(new URL(v).pathname), v);
});

test('ogni pagina pubblica ha titolo e descrizione propri, canonical e Open Graph', () => {
  const titoli = new Set(), descrizioni = new Set();
  for (const p of PUBBLICHE) {
    const h = pagina(p);
    const t = titolo(h), d = meta(h, 'description');
    assert.ok(t?.endsWith('· Limbas'), p);
    assert.ok(d && d.length >= 30 && d.length <= 200, `${p}: descrizione «${d}»`);
    assert.ok(!titoli.has(t), `${p}: titolo ripetuto «${t}»`);
    assert.ok(!descrizioni.has(d), `${p}: descrizione ripetuta`);
    titoli.add(t); descrizioni.add(d);
    assert.equal(canonico(h), SITO + p, p);
    assert.equal(meta(h, 'og:url'), SITO + p, p);
    assert.equal(meta(h, 'og:title'), t, p);
    assert.equal(meta(h, 'og:description'), d, p);
    assert.equal(meta(h, 'twitter:card'), 'summary', p);
    assert.equal(meta(h, 'robots'), undefined, p);
  }
});

test('le pagine di una voce non hanno un canonical fisso (le farebbe collassare in una) e non sono noindex', () => {
  for (const p of PER_VOCE) {
    const h = pagina(p);
    assert.equal(canonico(h), undefined, p);
    assert.equal(meta(h, 'og:url'), undefined, p);
    assert.equal(meta(h, 'robots'), undefined, p);
  }
});

test('le pagine private e la 404 sono noindex, senza canonical', () => {
  const private_ = file(fuori, '.html').map((p) => percorsoDi(relative(fuori, p))).filter(privata);
  assert.ok(private_.length >= PRIVATE.length);
  for (const h of [...private_.map(pagina), readFileSync(join(fuori, '404.html'), 'utf8')]) {
    assert.equal(meta(h, 'robots'), 'noindex');
    assert.equal(canonico(h), undefined);
    assert.equal(meta(h, 'og:title'), undefined);
  }
});

test('il proxy conosce ogni pagina privata: robots.txt le vieta e X-Robots-Tag le nasconde', () => {
  const caddy = readFileSync(join(radice, '../deploy/caddy/riservato.caddy'), 'utf8');
  const vietate = [...caddy.matchAll(/^\s*Disallow: (\S+)$/gm)].map((m) => m[1]);
  const nascoste = caddy.match(/^\s*@privato path (.+)$/m)[1].split(' ');
  for (const p of PRIVATE) {
    assert.ok(vietate.includes(p), `robots.txt: manca ${p}`);
    assert.ok(nascoste.includes(p + '*') && nascoste.includes(p.slice(0, -1)), `X-Robots-Tag: manca ${p}`);
  }
  for (const v of vietate.filter((v) => v !== '/')) for (const p of [...PUBBLICHE, ...PER_VOCE]) assert.ok(!p.startsWith(v), `${v} vieta ${p}`);
});

test('la descrizione di una voce si accorcia alla parola intera', () => {
  assert.equal(breve('  uno   due  '), 'uno due');
  const lunga = breve('parola '.repeat(60));
  assert.ok(lunga.length <= 160 && lunga.endsWith('parola…'), lunga);
});

test('la sitemap delle parole (fatta dall\'API) usa gli indirizzi e il dominio dei canonical', () => {
  const leggi = (f) => readFileSync(join(radice, f), 'utf8');
  for (const c of JSON.parse(leggi('../test-vettori/indirizzi-parole.json')))
    assert.equal(new URL(paginaParola(c.parola, c.locale), config.site).href, c.atteso, c.parola);
  assert.equal(leggi('../backend/Limbas.Api/Endpoints/SitemapEndpoints.cs').match(/const string Site = "([^"]+)"/)[1], config.site);
  assert.match(leggi('../deploy/caddy/riservato.caddy'), new RegExp(`^\\s*Sitemap: ${config.site}/sitemap-parole\\.xml$`, 'm'));
});
