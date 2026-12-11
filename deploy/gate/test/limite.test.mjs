// SPDX-License-Identifier: AGPL-3.0-or-later
// Il limite dei tentativi di accesso (deploy/gate/src/limite.mjs) e il suo uso nel servizio.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import * as ut from '../src/utenti.mjs';
import { limite as creaLimite, chiaveIp } from '../src/limite.mjs';
import { creaGate } from '../src/server.mjs';

const SEGRETO = 'segreto-di-prova-lungo-almeno-trentadue-caratteri!';
const PASSWORD = 'la-password-molto-segreta-42';
const FONT_DIR = fileURLToPath(new URL('../../../web/public/fonts/', import.meta.url));
const MIN = 60 * 1000;

// ---------- il limite da solo ----------
test('limite: cinque tentativi per indirizzo fermano, poi la finestra scorre', () => {
  let t = 0;
  const l = creaLimite({ adesso: () => t });
  for (let i = 0; i < 5; i++) { assert.equal(l.inizia('1.1.1.1', `u${i}`).attesaMs, 0, `tentativo ${i + 1}`); t += 1000; }
  const fermo = l.inizia('1.1.1.1', 'altro');
  assert.ok(fermo.attesaMs > 0 && fermo.attesaMs <= 10 * MIN);
  assert.equal(l.inizia('2.2.2.2', 'altro').attesaMs, 0, 'un altro indirizzo non c\'entra');
  t += 10 * MIN;
  assert.equal(l.inizia('1.1.1.1', 'altro').attesaMs, 0, 'passati dieci minuti si riprova');
});

test('limite: un accesso riuscito non azzera niente, restituisce solo il proprio posto', () => {
  const l = creaLimite({ adesso: () => 0 });
  // quattro errori su un utente e un accesso riuscito su un altro, a ripetizione: prima o poi l'indirizzo si ferma
  let fermato = -1;
  for (let giro = 0; giro < 4 && fermato < 0; giro++) {
    for (let i = 0; i < 4; i++) { const x = l.inizia('3.3.3.3', 'vittima'); if (x.attesaMs > 0) { fermato = giro; break; } }
    if (fermato >= 0) break;
    const ok = l.inizia('3.3.3.3', 'mio'); if (ok.attesaMs > 0) { fermato = giro; break; }
    ok.riuscito();
  }
  assert.ok(fermato >= 0 && fermato <= 1, `l'indirizzo si ferma entro il secondo giro (fermato al giro ${fermato})`);
  // e l'accesso riuscito da solo non fa perdere il posto a nessuno: un solo tentativo, riuscito, lascia tutto com'era
  const m = creaLimite({ adesso: () => 0 });
  for (let i = 0; i < 4; i++) m.inizia('4.4.4.4', 'x');
  const ok = m.inizia('4.4.4.4', 'y'); ok.riuscito(); ok.riuscito();
  assert.equal(m.inizia('4.4.4.4', 'x').attesaMs, 0, 'il quinto tentativo c\'è ancora');
  assert.ok(m.inizia('4.4.4.4', 'x').attesaMs > 0, 'il sesto no: i quattro errori di prima non sono stati azzerati');
});

test('limite: dieci tentativi per nome utente fermano da qualunque indirizzo, e non fermano gli altri nomi', () => {
  const l = creaLimite({ adesso: () => 0 });
  for (let i = 0; i < 10; i++) assert.equal(l.inizia(`10.0.0.${i}`, 'maria').attesaMs, 0);
  assert.ok(l.inizia('10.0.9.9', 'maria').attesaMs > 0);
  assert.equal(l.inizia('10.0.9.9', 'luca').attesaMs, 0);
});

test('limite: gli IPv6 si raggruppano per /64', () => {
  assert.equal(chiaveIp('2001:db8:1:2:aaaa:bbbb:cccc:dddd'), chiaveIp('2001:db8:1:2::1'));
  assert.equal(chiaveIp('2001:DB8:0001:0002:0:0:0:9'), chiaveIp('2001:db8:1:2::9'));
  assert.notEqual(chiaveIp('2001:db8:1:2::1'), chiaveIp('2001:db8:1:3::1'));
  assert.equal(chiaveIp('::ffff:1.2.3.4'), '1.2.3.4');
  assert.equal(chiaveIp('fe80::1%eth0'), chiaveIp('fe80::2'));
  assert.equal(chiaveIp('1.2.3.4'), '1.2.3.4');
  const l = creaLimite({ adesso: () => 0 });
  for (let i = 0; i < 5; i++) assert.equal(l.inizia(`2001:db8:1:2:${i}:${i}:${i}:${i}`, `u${i}`).attesaMs, 0);
  assert.ok(l.inizia('2001:db8:1:2:ffff::1', 'altro').attesaMs > 0, 'cambiare gli ultimi 64 bit non evita il limite');
  assert.equal(l.inizia('2001:db8:1:3::1', 'altro').attesaMs, 0);
});

test('limite: le voci scadute spariscono e le tabelle hanno un tetto', () => {
  let t = 0;
  const l = creaLimite({ adesso: () => t, vociMax: 100 });
  for (let i = 0; i < 100; i++) l.inizia(`10.1.${Math.floor(i / 250)}.${i % 250}`, `n${i}`);
  assert.deepEqual(l.voci(), { ip: 100, nome: 100 });
  for (let i = 0; i < 1000; i++) l.inizia(`10.2.${Math.floor(i / 250)}.${i % 250}`, `m${i}`);
  assert.deepEqual(l.voci(), { ip: 100, nome: 100 }, 'oltre il tetto esce la voce più vecchia');
  t += 10 * MIN + 1;
  l.inizia('10.3.0.1', 'solo');
  assert.deepEqual(l.voci(), { ip: 1, nome: 1 }, 'le scadute si tolgono');
});

// ---------- il servizio ----------
async function avvia() {
  const file = join(mkdtempSync(join(tmpdir(), 'gate-')), 'utenti.json');
  await ut.aggiungi(file, 'maria', PASSWORD);
  await ut.aggiungi(file, 'luca', PASSWORD);
  let t = Date.now();
  const server = creaGate({ segreto: SEGRETO, fileUtenti: file, fontDir: FONT_DIR, adesso: () => t, limite: creaLimite({ adesso: () => t }), riletturaMs: 1000, log: () => {} });
  await new Promise((ok) => server.listen(0, '127.0.0.1', ok));
  return { base: `http://127.0.0.1:${server.address().port}`, chiudi: () => server.close(), avanza: (ms) => { t += ms; } };
}
const entra = (g, utente, password, ip) => fetch(g.base + '/_accesso/entra', {
  method: 'POST', redirect: 'manual', headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'X-Forwarded-For': ip },
  body: new URLSearchParams({ utente, password }),
}).then(async (r) => { await r.text(); return r.status; });

test('servizio: alternare errori su un utente e accessi riusciti su un altro non evita il blocco', async () => {
  const g = await avvia();
  try {
    const esiti = [];
    for (let giro = 0; giro < 3; giro++) {
      for (let i = 0; i < 4; i++) esiti.push(await entra(g, 'maria', 'sbagliata-sbagliata', '9.9.9.9'));
      esiti.push(await entra(g, 'luca', PASSWORD, '9.9.9.9'));
    }
    assert.ok(esiti.includes(429), `prima o poi si ferma: ${esiti.join(' ')}`);
    assert.equal(esiti.filter((x) => x === 401).length, 5, `gli errori ammessi sono cinque in tutto, non cinque a giro: ${esiti.join(' ')}`);
  } finally { g.chiudi(); }
});

test('servizio: trenta tentativi in parallelo dallo stesso indirizzo non superano il limite', async () => {
  const g = await avvia();
  try {
    const esiti = await Promise.all(Array.from({ length: 30 }, () => entra(g, 'maria', 'sbagliata-sbagliata', '9.9.8.8')));
    assert.equal(esiti.filter((s) => s === 401).length, 5);
    assert.equal(esiti.filter((s) => s === 429).length, 25);
  } finally { g.chiudi(); }
});

test('servizio: dieci errori sullo stesso nome da indirizzi diversi fermano anche chi ha la password giusta; gli altri nomi no', async () => {
  const g = await avvia();
  try {
    for (let i = 0; i < 10; i++) assert.equal(await entra(g, 'maria', 'sbagliata-sbagliata', `8.8.${i}.1`), 401);
    assert.equal(await entra(g, 'maria', PASSWORD, '8.8.99.1'), 429);
    assert.equal(await entra(g, 'luca', PASSWORD, '8.8.99.1'), 303);
    g.avanza(10 * MIN + 1000);
    assert.equal(await entra(g, 'maria', PASSWORD, '8.8.99.2'), 303);
  } finally { g.chiudi(); }
});

test('servizio: utente inesistente e password sbagliata hanno lo stesso limite e la stessa risposta', async () => {
  const g = await avvia();
  try {
    for (let i = 0; i < 10; i++) assert.equal(await entra(g, 'nessuno-qui', 'sbagliata-sbagliata', `7.7.${i}.1`), 401);
    assert.equal(await entra(g, 'nessuno-qui', 'sbagliata-sbagliata', '7.7.99.1'), 429);
    for (let i = 0; i < 10; i++) assert.equal(await entra(g, 'maria', 'sbagliata-sbagliata', `6.6.${i}.1`), 401);
    assert.equal(await entra(g, 'maria', 'sbagliata-sbagliata', '6.6.99.1'), 429);
  } finally { g.chiudi(); }
});

test('servizio: un indirizzo IPv6 dello stesso /64 conta come uno solo', async () => {
  const g = await avvia();
  try {
    for (let i = 0; i < 5; i++) assert.equal(await entra(g, `utente-${i}`, 'sbagliata-sbagliata', `2001:db8:5:5:${i}::${i}`), 401);
    assert.equal(await entra(g, 'maria', PASSWORD, '2001:db8:5:5:ffff::1'), 429);
  } finally { g.chiudi(); }
});
