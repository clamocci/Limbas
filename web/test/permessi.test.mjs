// SPDX-License-Identifier: AGPL-3.0-or-later
import test from 'node:test';
import assert from 'node:assert/strict';
import { puoTogliere } from '../src/lib/permessi.ts';

const chi = (curatorLanguages, isAdmin = false, profileComplete = true) => ({ curatorLanguages, isAdmin, profileComplete });

test('«Togli» lo vede chi amministra, o il curatore di tutte le lingue di un contenuto che ne ha', () => {
  assert.equal(puoTogliere(null, []), false);
  assert.equal(puoTogliere(chi([]), []), false);
  assert.equal(puoTogliere(chi([], true), ['sdc', 'sc']), true);
  assert.equal(puoTogliere(chi(['sdc']), ['sdc', 'sdc']), true);
  assert.equal(puoTogliere(chi(['sdc']), ['sdc', 'sc']), false);
  assert.equal(puoTogliere(chi(['sdc']), []), false);   // senza forme vive: solo l'amministratore
  assert.equal(puoTogliere(chi([], true), []), true);
  assert.equal(puoTogliere(chi(['sdc'], true, false), ['sdc']), false);
});
