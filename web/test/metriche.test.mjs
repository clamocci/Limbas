// SPDX-License-Identifier: AGPL-3.0-or-later
import test from 'node:test';
import assert from 'node:assert/strict';
import { paginaDi, provenienza, campagna, conDaCondivisione, contaRicerche, contaModulo, contaFiltro, FERMO_MS } from '../src/lib/metriche.ts';

const mandati = [];
globalThis.fetch = (url, opzioni) => {
  mandati.push({ q: Object.fromEntries(new URL(url, 'https://limbas.test').searchParams), opzioni });
  return Promise.reject(new Error('rete giù'));
};
const nuovi = () => mandati.splice(0).map((m) => m.q);

test('il percorso diventa il nome della pagina; l\'amministrazione non si conta', () => {
  assert.equal(paginaDi('/'), 'home');
  assert.equal(paginaDi('/parole/parola/'), 'parole');
  assert.equal(paginaDi('/parola'), 'parola');
  assert.equal(paginaDi('/parole/aggiungi/'), 'parole-aggiungi');
  assert.equal(paginaDi('/cultura/autori/'), 'cultura-sezione');
  assert.equal(paginaDi('/cultura/aggiungi/poesia/'), 'cultura-aggiungi');
  assert.equal(paginaDi('/traduci/frase/'), 'traduci');
  assert.equal(paginaDi('/regole-sassarese/'), 'regole');
  assert.equal(paginaDi('/inventata/'), 'altro');
  assert.equal(paginaDi('/amministrazione/'), null);
});

test('di chi manda si tiene solo il nome del sito', () => {
  assert.equal(provenienza('https://www.google.com/search?q=casa', 'https://limbas.test'), 'www.google.com');
  assert.equal(provenienza('https://limbas.test/parola/?p=casa', 'https://limbas.test'), 'interno');
  assert.equal(provenienza('', 'https://limbas.test'), '');
  assert.equal(campagna('volantino-sassari'), 'volantino-sassari');
  assert.equal(campagna('Mario Rossi'), '');
  assert.equal(campagna(null), '');
  assert.equal(conDaCondivisione('https://limbas.test/parola/?p=casa'), 'https://limbas.test/parola/?p=casa&da=condivisione');
});

test('una ricerca parte quando il risultato resta fermo o si preme Invio, una volta sola, mai un prefisso superato', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const r = contaRicerche('home');
  r.fermo('ca');
  t.mock.timers.tick(FERMO_MS - 1);
  r.scrive();
  r.fermo('casa');
  t.mock.timers.tick(FERMO_MS);
  assert.deepEqual(nuovi(), [{ e: 'ricerca', dove: 'home', q: 'casa' }]);
  r.adesso(' Casa ');
  r.adesso('c');
  assert.deepEqual(nuovi(), []);
  r.adesso('x'.repeat(80));
  assert.equal(nuovi()[0].q.length, 60);
});

test('il segnale è anonimo per il browser e non si ripete per lo stesso modulo', async () => {
  contaModulo('parola');
  contaModulo('parola');
  contaFiltro('atlante', 'lingua', '');
  contaFiltro('atlante', 'comune', 'Bitti');
  assert.equal(mandati[0].opzioni.keepalive, true);
  assert.equal(mandati[0].opzioni.credentials, 'same-origin');
  assert.deepEqual(nuovi(), [{ e: 'modulo_aperto', tipo: 'parola' }, { e: 'filtro', dove: 'atlante', tipo: 'comune', v: 'Bitti' }]);
});
