// SPDX-License-Identifier: AGPL-3.0-or-later
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { disaccordo, disaccordoDelServer, lingueAmmesse, paeseNonAmmesso, siParla } from '../src/lib/paese-lingua.ts';

const nuoro = { name: 'Nuoro', province: 'Nuoro', language: 'nuorese' };
const olbia = { name: 'Olbia', province: 'Sassari', language: 'src', alsoSpoken: ['sdn'] };

test('lingue ammesse: la principale e le altre; alsoSpoken assente = vuoto', () => {
  assert.deepEqual(lingueAmmesse(nuoro), ['nuorese']);
  assert.deepEqual(lingueAmmesse(olbia), ['src', 'sdn']);
  assert.deepEqual(lingueAmmesse({ ...nuoro, language: null }), []);
  assert.deepEqual(lingueAmmesse(null), []);
});

test('disaccordo: testo del contratto, con più lingue elencate e «Ad» davanti ad A', () => {
  assert.equal(disaccordo(nuoro, 'sdc'), 'A Nuoro si parla sardo nuorese, non sassarese. Cambia il paese o lascialo vuoto.');
  assert.equal(disaccordo(nuoro, 'nuorese'), null);
  assert.equal(disaccordo(olbia, 'sdn'), null);
  assert.equal(disaccordo(olbia, 'sdc'), 'A Olbia si parla sardo logudorese o gallurese, non sassarese. Cambia il paese o lascialo vuoto.');
  assert.match(disaccordo({ name: 'Alghero', province: 'Sassari', language: 'algherese' }, 'sdc'), /^Ad Alghero si parla algherese, non sassarese/);
  assert.equal(disaccordo(null, 'sdc'), null);
});

test('il 422 del server dice lo stesso testo', () => {
  assert.equal(disaccordoDelServer({ error: 'place_language_mismatch', place: 'Nuoro', language: 'sdc', expected: 'nuorese', accepted: ['nuorese'] }),
    'A Nuoro si parla sardo nuorese, non sassarese. Cambia il paese o lascialo vuoto.');
  assert.equal(disaccordoDelServer({ error: 'altro' }), null);
});

test('più lingue: «e» nella nota, «o» negli errori', () => {
  assert.equal(siParla('Olbia', ['src', 'sdn']), 'A Olbia si parla sardo logudorese e gallurese');
  assert.equal(siParla('Nuoro', ['nuorese']), 'A Nuoro si parla sardo nuorese');
  assert.equal(paeseNonAmmesso('Olbia', ['src', 'sdn'], 'sdc'), 'A Olbia si parla sardo logudorese o gallurese: qui stai scrivendo in sassarese.');
  assert.equal(disaccordoDelServer({ error: 'place_language_mismatch', place: 'Olbia', language: 'sdc', accepted: ['src', 'sdn'] }),
    'A Olbia si parla sardo logudorese o gallurese, non sassarese. Cambia il paese o lascialo vuoto.');
});
