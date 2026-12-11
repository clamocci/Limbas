// SPDX-License-Identifier: AGPL-3.0-or-later
// La regola di `?next=` del sito, con gli stessi casi del gate e del server (test-vettori/prossimo.json).
// Si lancia con `npm test` (Node 22.18 o più nuovo legge i file .ts senza compilarli).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { prossimoSicuro, percorsoInterno } from '../src/lib/prossimo.ts';

const vettori = JSON.parse(readFileSync(new URL('../../test-vettori/prossimo.json', import.meta.url), 'utf8'));

test('i vettori condivisi sono almeno 30, con casi buoni e ostili', () => {
  assert.ok(vettori.length >= 30);
  assert.ok(vettori.some((v) => v.atteso !== '/') && vettori.some((v) => v.atteso === '/' && v.input));
});

for (const v of vettori) {
  test(`next: ${v.nome}`, () => {
    assert.equal(prossimoSicuro(v.input), v.atteso);
    // Qualunque sia l'esito, risolto da un browser resta sullo stesso sito e il percorso non comincia con due barre.
    const u = new URL(prossimoSicuro(v.input), 'https://x.invalid');
    assert.equal(u.host, 'x.invalid');
    assert.ok(!u.pathname.startsWith('//'));
  });
}

test('next: troppo lungo e non stringhe', () => {
  assert.equal(prossimoSicuro('/' + 'a'.repeat(2001)), '/');
  assert.equal(percorsoInterno(undefined), null);
  assert.equal(percorsoInterno(42), null);
});
