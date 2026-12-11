// SPDX-License-Identifier: AGPL-3.0-or-later
// I controlli di username e password che il sito fa da sé (il server decide comunque).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { usernameValido, passwordProblema, messaggio, MESSAGGI } from '../src/lib/credenziali.ts';

test('lo username si ripulisce e deve stare in 3–30 caratteri [a-z0-9._-]', () => {
  assert.equal(usernameValido('  Maria.Rossi-7 '), 'maria.rossi-7');
  for (const cattivo of ['ab', 'a'.repeat(31), 'con spazio', 'con@chiocciola', 'è', '', 'x/y', '<b>']) assert.equal(usernameValido(cattivo), null, cattivo);
  assert.equal(usernameValido('a'.repeat(30)), 'a'.repeat(30));
});

test('la password: da 10 a 128 caratteri, mai uguale a username o email', () => {
  assert.equal(passwordProblema('corta'), 'password_too_short');
  assert.equal(passwordProblema('x'.repeat(129)), 'password_too_long');
  assert.equal(passwordProblema('x'.repeat(128)), null);
  assert.equal(passwordProblema('MariaRossi77', 'mariarossi77'), 'password_like_identity');
  assert.equal(passwordProblema('mario.rossi@esempio.it', '', 'Mario.Rossi@esempio.it'), 'password_like_identity');
  assert.equal(passwordProblema('mario.rossi', '', 'mario.rossi@esempio.it'), 'password_like_identity');
  assert.equal(passwordProblema('una frase lunga con spazi'), null);
});

test('ogni codice del server ha un messaggio e uno sconosciuto ne ha uno generico', () => {
  for (const c of ['username_invalid', 'username_taken', 'password_too_short', 'password_too_common', 'password_like_identity', 'terms_required']) assert.ok(MESSAGGI[c], c);
  assert.match(messaggio('boh'), /controlla/);
});
