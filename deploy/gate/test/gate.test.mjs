// SPDX-License-Identifier: AGPL-3.0-or-later
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import * as pw from '../src/password.mjs';
import * as ses from '../src/sessione.mjs';
import * as ut from '../src/utenti.mjs';
import { limite as creaLimite } from '../src/limite.mjs';
import { prossimoSicuro } from '../src/prossimo.mjs';
import { creaGate } from '../src/server.mjs';

const SEGRETO = 'segreto-di-prova-lungo-almeno-trentadue-caratteri!';
const PASSWORD = 'la-password-molto-segreta-42';
const FONT_DIR = fileURLToPath(new URL('../../../web/public/fonts/', import.meta.url));

// ---------- password ----------
test('password: sale diverso per ogni utente, verifica giusta e sbagliata, parametri espliciti', async () => {
  const a = await pw.cifra('una-password-lunga');
  const b = await pw.cifra('una-password-lunga');
  assert.notEqual(a.sale, b.sale);
  assert.notEqual(a.hash, b.hash);
  assert.deepEqual([a.N, a.r, a.p, a.lunghezza], [16384, 8, 1, 64]);
  assert.equal(await pw.verifica('una-password-lunga', a), true);
  assert.equal(await pw.verifica('una-password-lunga!', a), false);
  assert.equal(await pw.verifica('', a), false);
  assert.equal(await pw.verifica('qualsiasi', undefined), false);   // utente inesistente: stesso lavoro, sempre no
});

// ---------- cookie ----------
test('cookie: valido, falso, scaduto, manomesso', () => {
  const t = 1_800_000_000;
  const c = ses.crea(SEGRETO, 'maria', 7, t);
  assert.deepEqual(ses.leggi(SEGRETO, c, t + 10), { utente: 'maria', versione: 7 });
  assert.equal(ses.leggi('un-altro-segreto-un-altro-segreto-xx', c, t + 10), null, 'firmato con un altro segreto');
  assert.equal(ses.leggi(SEGRETO, c, t + ses.DURATA_S + 1), null, 'scaduto');
  assert.equal(ses.leggi(SEGRETO, c, t + ses.DURATA_S - 5)?.utente, 'maria', 'dura 30 giorni');
  const [payload, firma] = c.split('.');
  const altro = Buffer.from(JSON.stringify({ u: 'maria', v: 7, e: t + 99_999_999 })).toString('base64url');
  assert.equal(ses.leggi(SEGRETO, `${altro}.${firma}`, t + 10), null, 'payload cambiato, firma vecchia');
  const admin = Buffer.from(JSON.stringify({ u: 'admin', v: 7, e: t + 100 })).toString('base64url');
  assert.equal(ses.leggi(SEGRETO, `${admin}.${firma}`, t + 10), null, 'un altro utente');
  assert.equal(ses.leggi(SEGRETO, `${payload}.${firma.slice(0, -2)}AA`, t + 10), null, 'firma toccata');
  for (const male of ['', 'x', '.', 'a.b.c', `${payload}.`, '.firma', 'x'.repeat(2000), null, undefined, 12])
    assert.equal(ses.leggi(SEGRETO, male, t), null, `malformato: ${String(male).slice(0, 20)}`);
});

test('cookie: intestazione con HttpOnly, Secure, SameSite=Lax e 30 giorni', () => {
  const h = ses.intestazioneSet('valore');
  assert.match(h, /^__Host-limbas_accesso=valore; /);
  for (const pezzo of ['Path=/', 'Max-Age=2592000', 'HttpOnly', 'SameSite=Lax', 'Secure']) assert.ok(h.includes(pezzo), pezzo);
  assert.ok(!ses.intestazioneSet('v', { sicuro: false }).includes('Secure'));
});

// ---------- limite ----------
test('limite: 5 errori in 10 minuti fermano, poi la finestra scorre', () => {
  let t = 0;
  const l = creaLimite({ adesso: () => t });
  for (let i = 0; i < 4; i++) { l.errore('1.1.1.1'); t += 1000; }
  assert.equal(l.attesaMs('1.1.1.1'), 0, 'quattro errori: si può ancora provare');
  l.errore('1.1.1.1');
  assert.ok(l.attesaMs('1.1.1.1') > 0, 'cinque errori: pausa');
  assert.equal(l.attesaMs('2.2.2.2'), 0, 'un altro IP non c\'entra');
  t += 10 * 60 * 1000 + 1;
  assert.equal(l.attesaMs('1.1.1.1'), 0, 'passati dieci minuti si riprova');
  l.errore('3.3.3.3'); l.riuscito('3.3.3.3');
  assert.equal(l.attesaMs('3.3.3.3'), 0);
});

// ---------- ?next= ----------
test('next: solo percorsi interni', () => {
  assert.equal(prossimoSicuro('/parole/?p=casa&x=1'), '/parole/?p=casa&x=1');
  assert.equal(prossimoSicuro('/'), '/');
  for (const male of ['https://evil.example/', '//evil.example', '/\\evil.example', '\\\\evil.example', 'javascript:alert(1)', 'evil', '', null, undefined,
    '/a\nb', '/a\rb', '/\t/evil.example', '/%0d%0aSet-Cookie:x', '/_accesso/entra', '/_accesso/esci', 'http://localhost/', '/\\/evil.example', 'x'.repeat(5000)]) {
    const r = prossimoSicuro(male);
    assert.ok(r === '/' || (r.startsWith('/') && !r.startsWith('//') && !r.includes('\\')), `${JSON.stringify(male)} → ${r}`);
    if (typeof male === 'string' && /evil|javascript|_accesso/.test(male)) assert.equal(r, '/', String(male));
  }
  assert.equal(prossimoSicuro('/a/../b'), '/b');
});

// ---------- utenti (file) ----------
function cartella() { return mkdtempSync(join(tmpdir(), 'gate-')); }

test('utenti: aggiungi, cambia, togli, elenca; il file ha solo hash, mai la password', async () => {
  const f = join(cartella(), 'utenti.json');
  await ut.aggiungi(f, 'maria', PASSWORD);
  await assert.rejects(ut.aggiungi(f, 'maria', PASSWORD), /esiste già/);
  await assert.rejects(ut.aggiungi(f, 'Maria Rossi', PASSWORD), /minuscolo/);
  const v1 = ut.leggi(f).utenti.maria.versione;
  await ut.cambia(f, 'maria', PASSWORD + '2');
  assert.ok(ut.leggi(f).utenti.maria.versione > v1);
  assert.ok(!readFileSync(f, 'utf8').includes(PASSWORD));
  ut.togli(f, 'maria');
  assert.deepEqual(ut.elenca(f), []);
  await ut.aggiungi(f, 'maria', PASSWORD);
  assert.ok(ut.leggi(f).utenti.maria.versione > v1, 'lo stesso nome ripreso non riusa la versione di prima');
});

// ---------- server ----------
async function avvia(opzioni = {}) {
  const dir = cartella();
  const file = join(dir, 'utenti.json');
  await ut.aggiungi(file, 'maria', PASSWORD);
  let t = Date.now();
  const righe = [];
  const server = creaGate({ segreto: SEGRETO, fileUtenti: file, fontDir: FONT_DIR, adesso: () => t, limite: creaLimite({ adesso: () => t }), riletturaMs: 1000, log: (r) => righe.push(r), ...opzioni });
  await new Promise((ok) => server.listen(0, '127.0.0.1', ok));
  const base = `http://127.0.0.1:${server.address().port}`;
  return { file, base, righe, avanza: (ms) => { t += ms; }, chiudi: () => server.close(), cambiaOra: (v) => { t = v; } };
}
const modulo = (c) => new URLSearchParams(c).toString();
const entra = (g, utente, password, extra = {}) => fetch(g.base + '/_accesso/entra', {
  method: 'POST', redirect: 'manual', headers: { 'Content-Type': 'application/x-www-form-urlencoded', ...(extra.headers ?? {}) },
  body: modulo({ utente, password, ...(extra.next ? { next: extra.next } : {}) }),
});
const cookieDi = (r) => r.headers.get('set-cookie')?.split(';')[0];
const verifica = (g, cookie, h = {}) => fetch(g.base + '/_accesso/verifica', { headers: { ...(cookie ? { cookie } : {}), ...h } });

test('server: entra con le credenziali giuste, il cookie fa passare la verifica', async () => {
  const g = await avvia();
  try {
    assert.equal((await verifica(g)).status, 401);
    const r = await entra(g, 'maria', PASSWORD, { next: '/parole/?p=casa' });
    assert.equal(r.status, 303);
    assert.equal(r.headers.get('location'), '/parole/?p=casa');
    const set = r.headers.get('set-cookie');
    for (const p of ['HttpOnly', 'Secure', 'SameSite=Lax', 'Max-Age=2592000', 'Path=/']) assert.ok(set.includes(p), p);
    const v = await verifica(g, cookieDi(r));
    assert.equal(v.status, 200);
    assert.equal(v.headers.get('x-utente'), 'maria');
    assert.equal((await verifica(g, 'x=1')).status, 401);
  } finally { g.chiudi(); }
});

test('server: utente inesistente e password sbagliata danno la stessa risposta', async () => {
  const g = await avvia();
  try {
    const a = await entra(g, 'maria', 'sbagliata-sbagliata');
    const b = await entra(g, 'nessuno', 'sbagliata-sbagliata');
    assert.equal(a.status, 401);
    assert.equal(b.status, a.status);
    const ta = (await a.text()).replace(/value="[^"]*"/g, ''), tb = (await b.text()).replace(/value="[^"]*"/g, '');
    assert.equal(ta, tb);
    assert.ok(!a.headers.get('set-cookie'));
    assert.match(ta, /Nome utente o password non corretti/);
  } finally { g.chiudi(); }
});

test('server: dopo 5 errori l\'IP è fermo, anche con la password giusta, e l\'IP falso non aiuta', async () => {
  const g = await avvia();
  try {
    const h = { 'X-Forwarded-For': '9.9.9.9' };
    for (let i = 0; i < 5; i++) assert.equal((await entra(g, 'maria', 'no-no-no-no', { headers: h })).status, 401);
    const fermo = await entra(g, 'maria', PASSWORD, { headers: h });
    assert.equal(fermo.status, 429);
    assert.ok(Number(fermo.headers.get('retry-after')) > 0);
    assert.ok(!fermo.headers.get('set-cookie'));
    // un altro IP (l'ultimo della catena è quello che Caddy ha messo) entra
    assert.equal((await entra(g, 'maria', PASSWORD, { headers: { 'X-Forwarded-For': '8.8.8.8' } })).status, 303);
    // Chi prepone indirizzi falsi alla catena non cambia l'IP vero (conta l'ultimo)
    assert.equal((await entra(g, 'maria', PASSWORD, { headers: { 'X-Forwarded-For': '7.7.7.7, 9.9.9.9' } })).status, 429);
    g.avanza(10 * 60 * 1000 + 1000);
    assert.equal((await entra(g, 'maria', PASSWORD, { headers: h })).status, 303);
  } finally { g.chiudi(); }
});

test('server: sessione scaduta dopo 30 giorni, cookie manomesso o falso, utente tolto entro il minuto', async () => {
  const g = await avvia();
  try {
    const c = cookieDi(await entra(g, 'maria', PASSWORD));
    assert.equal((await verifica(g, c)).status, 200);
    // manomesso
    const [nome, valore] = c.split('=');
    const [payload, firma] = valore.split('.');
    const altro = Buffer.from(JSON.stringify({ ...JSON.parse(Buffer.from(payload, 'base64url')), u: 'admin' })).toString('base64url');
    assert.equal((await verifica(g, `${nome}=${altro}.${firma}`)).status, 401);
    assert.equal((await verifica(g, `${nome}=${payload}.${firma.slice(0, -3)}abc`)).status, 401);
    assert.equal((await verifica(g, `${nome}=falso`)).status, 401);
    // utente tolto: perde la sessione entro un minuto (il file si rilegge ogni secondo nel test, ogni secondo anche in esercizio)
    ut.togli(g.file, 'maria');
    g.avanza(5000);
    assert.equal((await verifica(g, c)).status, 401);
    // lo stesso nome ripreso non rimette in piedi la sessione di prima
    await ut.aggiungi(g.file, 'maria', PASSWORD);
    g.avanza(5000);
    assert.equal((await verifica(g, c)).status, 401);
    const c2 = cookieDi(await entra(g, 'maria', PASSWORD));
    assert.equal((await verifica(g, c2)).status, 200);
    // password cambiata: la sessione di prima finisce
    await ut.cambia(g.file, 'maria', PASSWORD + 'x');
    g.avanza(5000);
    assert.equal((await verifica(g, c2)).status, 401);
    // scaduta
    const c3 = cookieDi(await entra(g, 'maria', PASSWORD + 'x'));
    g.avanza(30 * 24 * 3600 * 1000 - 60_000);
    assert.equal((await verifica(g, c3)).status, 200);
    g.avanza(120_000);
    assert.equal((await verifica(g, c3)).status, 401);
  } finally { g.chiudi(); }
});

test('server: next aperto verso l\'esterno non porta fuori', async () => {
  const g = await avvia();
  try {
    for (const next of ['https://evil.example/', '//evil.example/x', '/\\evil.example', 'javascript:alert(1)']) {
      const r = await entra(g, 'maria', PASSWORD, { next });
      assert.equal(r.headers.get('location'), '/', next);
    }
    const pagina = await (await fetch(g.base + '/_accesso/entra?next=' + encodeURIComponent('"><script>alert(1)</script>'))).text();
    assert.ok(!pagina.includes('<script>'));
  } finally { g.chiudi(); }
});

test('server: verifica dice dove andare solo per le navigazioni, e «Esci» toglie il cookie', async () => {
  const g = await avvia();
  try {
    const nav = await verifica(g, null, { 'X-Forwarded-Method': 'GET', 'X-Forwarded-Uri': '/parole/?p=a&b=c', Accept: 'text/html,*/*' });
    assert.equal(nav.status, 401);
    assert.equal(nav.headers.get('x-accesso-vai'), '/_accesso/entra?next=' + encodeURIComponent('/parole/?p=a&b=c'));
    const api = await verifica(g, null, { 'X-Forwarded-Method': 'GET', 'X-Forwarded-Uri': '/api/v1/home', Accept: 'application/json' });
    assert.equal(api.status, 401);
    assert.equal(api.headers.get('x-accesso-vai'), 'no');
    const post = await verifica(g, null, { 'X-Forwarded-Method': 'POST', Accept: 'text/html' });
    assert.equal(post.headers.get('x-accesso-vai'), 'no');
    const c = cookieDi(await entra(g, 'maria', PASSWORD));
    const fuori = await fetch(g.base + '/_accesso/esci', { method: 'POST', redirect: 'manual', headers: { cookie: c } });
    assert.equal(fuori.status, 303);
    assert.match(fuori.headers.get('set-cookie'), /Max-Age=0/);
    assert.equal((await (await fetch(g.base + '/_accesso/esci')).text()).includes('Vuoi uscire?'), true);
  } finally { g.chiudi(); }
});

test('server: la pagina e i caratteri si servono, il resto no', async () => {
  const g = await avvia();
  try {
    const p = await fetch(g.base + '/_accesso/entra');
    assert.equal(p.status, 200);
    assert.match(p.headers.get('cache-control'), /no-store/);
    assert.match(p.headers.get('x-robots-tag'), /noindex/);
    const t = await p.text();
    for (const x of ['<h1>Entra</h1>', 'name="utente"', 'type="password"', 'LIMBAS']) assert.ok(t.includes(x), x);
    const css = await (await fetch(g.base + '/_accesso/fonts.css')).text();
    assert.ok(css.includes('/_accesso/fonts/Archivo-latin.woff2'));
    assert.equal((await fetch(g.base + '/_accesso/fonts/Archivo-latin.woff2')).status, 200);
    assert.equal((await fetch(g.base + '/_accesso/fonts/..%2F..%2Fserver.mjs')).status, 404);
    assert.equal((await fetch(g.base + '/_accesso/fonts/fonts.css')).status, 404);
    assert.equal((await fetch(g.base + '/altro')).status, 404);
    const grande = await fetch(g.base + '/_accesso/entra', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'password=' + 'a'.repeat(10_000) });
    assert.equal(grande.status, 413);
  } finally { g.chiudi(); }
});

test('server: nessun segreto nei log (password, cookie, segreto)', async () => {
  const g = await avvia();
  try {
    await entra(g, 'maria', 'password-sbagliata-unica-777');
    await entra(g, 'una-password-scritta-nel-nome-utente-999', 'altra-sbagliata-888');
    const r = await entra(g, 'maria', PASSWORD);
    const c = cookieDi(r);
    await verifica(g, c);
    await fetch(g.base + '/_accesso/esci', { method: 'POST', redirect: 'manual', headers: { cookie: c } });
    const testo = JSON.stringify(g.righe);
    assert.ok(g.righe.length >= 4);
    for (const segreto of [PASSWORD, 'password-sbagliata-unica-777', 'altra-sbagliata-888', 'una-password-scritta-nel-nome-utente-999', SEGRETO, c.split('=')[1], c.split('=')[1].split('.')[1]])
      assert.ok(!testo.includes(segreto), `nel log: ${segreto.slice(0, 12)}…`);
    assert.ok(g.righe.some((x) => x.evento === 'accesso_riuscito' && x.utente === 'maria'));
    assert.ok(g.righe.every((x) => !('password' in x) && !('cookie' in x)));
  } finally { g.chiudi(); }
});

test('segreto: senza un segreto lungo il servizio non parte', () => {
  for (const s of [undefined, '', 'corto'])
    assert.throws(() => creaGate({ segreto: s, fileUtenti: '/nonesiste', fontDir: FONT_DIR }), /GATE_SECRET/);
});

test('file utenti assente o rotto: nessuno entra, il servizio resta in piedi', async () => {
  const dir = cartella();
  const file = join(dir, 'utenti.json');
  writeFileSync(file, '{ non è json');
  const server = creaGate({ segreto: SEGRETO, fileUtenti: file, fontDir: FONT_DIR, log: () => {} });
  await new Promise((ok) => server.listen(0, '127.0.0.1', ok));
  try {
    const base = `http://127.0.0.1:${server.address().port}`;
    const r = await fetch(base + '/_accesso/entra', { method: 'POST', redirect: 'manual', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'utente=maria&password=x' });
    assert.equal(r.status, 401);
    assert.equal((await fetch(base + '/_accesso/verifica')).status, 401);
  } finally { server.close(); }
});

// ---------- ruolo: pieno o sola lettura ----------
test('ruolo: nel file, predefinito pieno; un file di prima senza il campo vale pieno; cambia conserva il ruolo; ruolo non cambia la versione', async () => {
  const f = join(cartella(), 'utenti.json');
  await ut.aggiungi(f, 'maria', PASSWORD);
  await ut.aggiungi(f, 'ospite', PASSWORD, 'lettura');
  await assert.rejects(ut.aggiungi(f, 'x1', PASSWORD, 'amministratore'), /ruolo/);
  assert.deepEqual(ut.elenca(f).map((x) => [x.nome, x.ruolo]), [['maria', 'pieno'], ['ospite', 'lettura']]);
  // un file scritto prima che esistesse il ruolo
  const dati = JSON.parse(readFileSync(f, 'utf8'));
  delete dati.utenti.maria.ruolo;
  writeFileSync(f, JSON.stringify(dati));
  assert.equal(ut.elenca(f)[0].ruolo, 'pieno');
  await ut.cambia(f, 'ospite', PASSWORD + '2');
  assert.equal(ut.elenca(f)[1].ruolo, 'lettura', 'cambiare la password non cambia il ruolo');
  const v = ut.leggi(f).utenti.ospite.versione;
  ut.impostaRuolo(f, 'ospite', 'pieno');
  assert.equal(ut.leggi(f).utenti.ospite.versione, v, 'il ruolo non fa uscire chi è dentro');
  assert.equal(ut.elenca(f)[1].ruolo, 'pieno');
  assert.throws(() => ut.impostaRuolo(f, 'nessuno', 'lettura'), /non esiste/);
  assert.throws(() => ut.impostaRuolo(f, 'maria', 'altro'), /ruolo/);
  assert.equal(ut.ruoloDi({ ruolo: 'qualcosa' }), 'lettura', 'valore sconosciuto: chiuso');
});

test('ruolo: la verifica lo dice in X-Accesso-Ruolo, letto dal file a ogni richiesta (cambio immediato), mai dal cookie', async () => {
  const g = await avvia();
  try {
    await ut.aggiungi(g.file, 'ospite', PASSWORD, 'lettura');
    const pieno = cookieDi(await entra(g, 'maria', PASSWORD));
    const r = await entra(g, 'ospite', PASSWORD);
    const lettura = cookieDi(r);
    assert.equal((await verifica(g, pieno)).headers.get('x-accesso-ruolo'), 'pieno');
    assert.equal((await verifica(g, lettura)).headers.get('x-accesso-ruolo'), 'lettura');
    assert.equal((await verifica(g)).headers.get('x-accesso-ruolo'), null, 'senza accesso nessun ruolo');
    ut.impostaRuolo(g.file, 'ospite', 'pieno');
    g.avanza(1500);
    const dopo = await verifica(g, lettura);
    assert.equal(dopo.status, 200, 'la sessione resta');
    assert.equal(dopo.headers.get('x-accesso-ruolo'), 'pieno');
    ut.impostaRuolo(g.file, 'ospite', 'lettura');
    g.avanza(1500);
    assert.equal((await verifica(g, lettura)).headers.get('x-accesso-ruolo'), 'lettura');
  } finally { g.chiudi(); }
});

test('ruolo: il cookie di cortesia si imposta all\'ingresso in lettura, si toglie con «Esci» e quando l\'utente passa a pieno', async () => {
  const g = await avvia();
  try {
    await ut.aggiungi(g.file, 'ospite', PASSWORD, 'lettura');
    const p = await entra(g, 'maria', PASSWORD);
    assert.ok(p.headers.getSetCookie().some((c) => /^limbas_lettura=;.*Max-Age=0/.test(c)), 'un utente pieno non ha il cookie');
    const l = await entra(g, 'ospite', PASSWORD);
    const cortesia = l.headers.getSetCookie().find((c) => c.startsWith('limbas_lettura='));
    for (const x of ['limbas_lettura=1', 'Max-Age=2592000', 'Secure', 'SameSite=Lax', 'Path=/']) assert.ok(cortesia.includes(x), x);
    assert.ok(!cortesia.includes('HttpOnly'), 'serve all\'interfaccia: non HttpOnly');
    const sessioneL = cookieDi(l);
    // già presente: nessuna riga da scrivere
    assert.equal((await verifica(g, `${sessioneL}; limbas_lettura=1`)).headers.get('x-accesso-cookie'), null);
    // mancante (per esempio dopo un passaggio da pieno a lettura): il gate dice di scriverlo
    assert.match((await verifica(g, sessioneL)).headers.get('x-accesso-cookie'), /^limbas_lettura=1;.*Max-Age=2592000/);
    // passato a pieno con il cookie ancora in giro: lo si toglie
    ut.impostaRuolo(g.file, 'ospite', 'pieno');
    g.avanza(1500);
    assert.match((await verifica(g, `${sessioneL}; limbas_lettura=1`)).headers.get('x-accesso-cookie'), /^limbas_lettura=;.*Max-Age=0/);
    assert.equal((await verifica(g, sessioneL)).headers.get('x-accesso-cookie'), null);
    const e = await fetch(g.base + '/_accesso/esci', { method: 'POST', redirect: 'manual', headers: { cookie: sessioneL } });
    assert.ok(e.headers.getSetCookie().some((c) => /^limbas_lettura=;.*Max-Age=0/.test(c)));
  } finally { g.chiudi(); }
});
