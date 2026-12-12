// SPDX-License-Identifier: AGPL-3.0-or-later
import test from 'node:test';
import assert from 'node:assert/strict';
import { campiSbagliati, conArticolo, elencoConArticoli, notaLingueSenzaCuratori, soloLingueNote, esitoErrore, testoErrore, NOME_CON_CONTROLLO, COGNOME_CON_CONTROLLO, TESTI_ERRORE } from '../src/lib/curatori.ts';

const buona = { nome: 'Giovanna', cognome: 'Piga', email: 'g@esempio.it', lingue: ['sdn'], perche: 'a'.repeat(20), esperienza: 'b'.repeat(20) };

test('un modulo completo non ha campi sbagliati', () => assert.deepEqual(campiSbagliati(buona), []));

test('i campi sbagliati escono nell\'ordine del modulo', () => {
  assert.deepEqual(campiSbagliati({ nome: '', cognome: ' ', email: 'x@y', lingue: [], perche: 'corto', esperienza: '' }),
    ['nome', 'cognome', 'email', 'lingue', 'perche', 'esperienza']);
});

test('i limiti di lunghezza sono quelli del server', () => {
  assert.deepEqual(campiSbagliati({ ...buona, nome: 'n'.repeat(81) }), ['nome']);
  assert.deepEqual(campiSbagliati({ ...buona, nome: 'n'.repeat(80) }), []);
  assert.deepEqual(campiSbagliati({ ...buona, perche: 'a'.repeat(19) }), ['perche']);
  assert.deepEqual(campiSbagliati({ ...buona, perche: 'a'.repeat(2001) }), ['perche']);
  assert.deepEqual(campiSbagliati({ ...buona, esperienza: 'b'.repeat(3001) }), ['esperienza']);
  assert.deepEqual(campiSbagliati({ ...buona, email: 'a'.repeat(250) + '@e.it' }), ['email']);
});

test('gli articoli delle lingue', () => {
  assert.equal(conArticolo('sdn'), 'il gallurese');
  assert.equal(conArticolo('algherese'), "l'algherese");
  assert.equal(elencoConArticoli(['sdn']), 'il gallurese');
  assert.equal(elencoConArticoli(['sdn', 'tabarchino']), 'il gallurese e il tabarchino');
  assert.equal(elencoConArticoli(['algherese', 'sdn', 'tabarchino']), "l'algherese, il gallurese e il tabarchino");
});

test('la nota sotto i chip cambia con le lingue che mancano', () => {
  assert.match(notaLingueSenzaCuratori(['sdn', 'tabarchino']), /Oggi cerchiamo soprattutto curatori per il gallurese e il tabarchino\.$/);
  assert.equal(notaLingueSenzaCuratori([]), "Puoi sceglierne più d'una.");
});

test('dal server si tengono solo i codici delle sette lingue, nell\'ordine del sito', () => {
  assert.deepEqual(soloLingueNote(['tabarchino', 'sdc', 'altro', 5]), ['sdc', 'tabarchino']);
  assert.deepEqual(soloLingueNote(null), []);
});

test('gli esiti di errore', () => {
  assert.match(esitoErrore(429), /troppe richieste/);
  assert.match(esitoErrore(413), /troppo lungo/);
  assert.match(esitoErrore(503), /Non siamo riusciti/);
});

test('nome e cognome con caratteri di controllo sono rifiutati come dal server, con il motivo giusto', () => {
  for (const x of ['Maria\tPinna', 'Maria\u0007', 'Ma\u2028ria', 'Ma\u2029ria', 'Ma\u0085ria']) {
    assert.deepEqual(campiSbagliati({ ...buona, nome: x }), ['nome'], x);
    assert.equal(testoErrore('nome', { ...buona, nome: x }), NOME_CON_CONTROLLO);
    assert.deepEqual(campiSbagliati({ ...buona, cognome: x }), ['cognome'], x);
    assert.equal(testoErrore('cognome', { ...buona, cognome: x }), COGNOME_CON_CONTROLLO);
  }
  // non dice «al massimo 80 caratteri» e nemmeno «scrivi il tuo nome»
  assert.ok(!NOME_CON_CONTROLLO.includes('80'));
  // un nome sbagliato per lunghezza o vuoto mantiene il testo di sempre
  assert.equal(testoErrore('nome', { ...buona, nome: '' }), TESTI_ERRORE.nome);
  assert.equal(testoErrore('nome', { ...buona, nome: 'n'.repeat(81) }), TESTI_ERRORE.nome);
});

test('un nome fatto solo di caratteri di formato invisibili non vale; uno con un carattere di formato in mezzo sì (il server lo ripulisce dall\'oggetto)', () => {
  assert.deepEqual(campiSbagliati({ ...buona, nome: '\u200B\u202E' }), ['nome']);
  assert.deepEqual(campiSbagliati({ ...buona, nome: 'Ma\u200Bria' }), []);
});
