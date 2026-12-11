// SPDX-License-Identifier: AGPL-3.0-or-later
// `?next=` del gate, con gli stessi casi del sito e del server (test-vettori/prossimo.json).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { prossimoSicuro } from '../src/prossimo.mjs';

const vettori = JSON.parse(readFileSync(new URL('../../../test-vettori/prossimo.json', import.meta.url), 'utf8'));

test('i vettori condivisi sono almeno 30', () => assert.ok(vettori.length >= 30));

for (const v of vettori) {
  test(`next: ${v.nome}`, () => {
    assert.equal(prossimoSicuro(v.input), v.atteso);
    const u = new URL(prossimoSicuro(v.input), 'https://x.invalid');
    assert.equal(u.host, 'x.invalid');
    assert.ok(!u.pathname.startsWith('//'));
  });
}

test('next: il gate non rimanda a se stesso, né a un percorso troppo lungo', () => {
  for (const p of ['/_accesso', '/_accesso/', '/_accesso/entra', '/_accesso?x=1', '/a/../_accesso/entra', '/_accesso/../_accesso/esci'])
    assert.equal(prossimoSicuro(p), '/', p);
  assert.equal(prossimoSicuro('/' + 'a'.repeat(2001)), '/');
  assert.equal(prossimoSicuro(undefined), '/');
});
