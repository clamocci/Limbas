// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura»: filtri nell'indirizzo, richieste al server e piccole regole di testo (src/lib/cultura-sezioni.ts).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  INVITI, indirizzoPoesiaDi, SEZIONI, TIPI_FILASTROCCA, anni, citaBreve, conSpaziInsecabili, conto, paginaDi, dovePiuFonte, idAutoreValido,
  indirizzoEsternoValido, indirizzoFiltri, invitoDi, leggiFiltri, leggiSezioni, menuUtile, queryAutori, queryElenco, FILTRI_VUOTI,
} from '../src/lib/cultura-sezioni.ts';

test('filtri: si leggono dall\'indirizzo e i valori strani si scartano', () => {
  const f = leggiFiltri('?lingua=nuorese&paese=Bitti&argomento=casa-famiglia&q=%20domo%20', TIPI_FILASTROCCA);
  assert.deepEqual(f, { q: 'domo', lingua: 'nuorese', paese: 'Bitti', argomento: 'casa-famiglia', tipo: '' });
  assert.deepEqual(leggiFiltri(''), FILTRI_VUOTI);
  assert.equal(leggiFiltri('?lingua=<script>').lingua, '');
  assert.equal(leggiFiltri('?argomento=../x').argomento, '');
  assert.equal(leggiFiltri('?q=' + 'a'.repeat(200)).q.length, 60);
  assert.equal(leggiFiltri('?tipo=canto', TIPI_FILASTROCCA).tipo, 'canto');
  assert.equal(leggiFiltri('?tipo=poesia', TIPI_FILASTROCCA).tipo, '');
  assert.equal(leggiFiltri('?tipo=canto').tipo, '');
});

test('indirizzo: solo i filtri con un valore, sempre nello stesso ordine, e va e viene', () => {
  assert.equal(indirizzoFiltri('/cultura/poesie/', {}), '/cultura/poesie/');
  const f = { q: 'è una casa', lingua: 'nuorese', paese: 'Tempio Pausania', argomento: 'natura', tipo: '' };
  const url = indirizzoFiltri('/cultura/poesie/', f);
  assert.equal(url, '/cultura/poesie/?q=%C3%A8+una+casa&lingua=nuorese&paese=Tempio+Pausania&argomento=natura');
  assert.deepEqual(leggiFiltri(url.split('?')[1]), f);
});

test('query degli elenchi: section sempre, kind solo per le filastrocche, limit di default 20', () => {
  assert.equal(queryElenco('poesie', FILTRI_VUOTI), '/v1/culture/items?section=poesie&limit=20');
  const f = { ...FILTRI_VUOTI, tipo: 'canto', lingua: 'src', paese: 'Ozieri', argomento: 'natura', q: 'luna' };
  assert.equal(queryElenco('poesie', f, 20), '/v1/culture/items?section=poesie&language=src&place=Ozieri&topic=natura&q=luna&offset=20&limit=20');
  assert.equal(queryElenco('filastrocche', f), '/v1/culture/items?section=filastrocche&kind=canto&language=src&place=Ozieri&topic=natura&q=luna&limit=20');
  assert.ok(queryElenco('poesie', { ...FILTRI_VUOTI, q: 'x'.repeat(100) }).includes('q=' + 'x'.repeat(60) + '&'));
});

test('query degli autori: lingua, paese e testo, mai l\'argomento', () => {
  const f = { ...FILTRI_VUOTI, lingua: 'sro', paese: 'Sanluri', argomento: 'natura', q: 'fintu' };
  assert.equal(queryAutori(f), '/v1/culture/authors?language=sro&place=Sanluri&q=fintu&limit=20');
  assert.equal(queryAutori(FILTRI_VUOTI, 40, 20), '/v1/culture/authors?offset=40&limit=20');
});

test('anni dell\'autore', () => {
  assert.equal(anni(1921, 1998), '1921–1998');
  assert.equal(anni(1938), 'nato nel 1938');
  assert.equal(anni(1938, null, true), 'nato circa nel 1938');
  assert.equal(anni(1900, 1970, true), 'circa 1900–1970');
});

test('un menu con un solo valore non si mostra, salvo che sia già scelto', () => {
  assert.equal(menuUtile(0, ''), false);
  assert.equal(menuUtile(1, ''), false);
  assert.equal(menuUtile(1, 'Bitti'), true);
  assert.equal(menuUtile(2, ''), true);
  assert.equal(menuUtile(0, 'Bitti'), true);
});

test('testi: conto, paese e fonte, spazi dei passi citati', () => {
  assert.equal(conto(1, 'poesia', 'poesie'), '1 poesia');
  assert.equal(conto(7, 'poesia', 'poesie'), '7 poesie');
  assert.equal(dovePiuFonte('Nuoro', 'Deledda, 1894, pagina 44'), 'Nuoro · Deledda, 1894, pagina 44');
  assert.equal(dovePiuFonte(null, 'Quaderno'), 'Quaderno');
  assert.equal(conSpaziInsecabili('è « Bobboi », sole !'), 'è « Bobboi », sole !');
  assert.equal(citaBreve('Grazia Deledda', 1894, '89'), 'Deledda, 1894, pagina 89');
  assert.equal(paginaDi('56-58'), 'pagine 56 e 58');
  assert.equal(paginaDi('Nanneddu meu'), '«Nanneddu meu»');
  assert.equal(citaBreve('Peppino Mereu', 1895, 'Nanneddu meu'), 'Mereu, 1895, «Nanneddu meu»');
});

test('indirizzi: id di autore e collegamenti esterni', () => {
  assert.ok(idAutoreValido('0b9f2a3c-1111-4a2b-9c3d-123456789abc'));
  assert.ok(!idAutoreValido('../x'));
  assert.ok(!idAutoreValido(''));
  assert.ok(!idAutoreValido(null));
  assert.ok(indirizzoEsternoValido('https://esempio.invalid/p'));
  assert.ok(!indirizzoEsternoValido('javascript:alert(1)'));
  assert.ok(!indirizzoEsternoValido(undefined));
});

test('sezioni: quattro, nell\'ordine del menu, con indirizzi propri', () => {
  assert.deepEqual(SEZIONI.map((s) => s.chiave), ['filastrocche', 'indovinelli', 'poesie', 'curiosita']);
  assert.deepEqual(SEZIONI.map((s) => s.href), ['/cultura/filastrocche/', '/cultura/indovinelli/', '/cultura/poesie/', '/cultura/curiosita/']);
});

test('inviti: ognuno ha la frase, l\'etichetta e la pagina del modulo (in S2 sono collegamenti veri)', () => {
  for (const k of ['filastrocche', 'indovinelli', 'poesie', 'autori', 'ingresso']) {
    const i = invitoDi(k);
    assert.ok(i.testo.length > 0);
    assert.match(i.href, /^\/cultura\/aggiungi\//);
    assert.ok(i.etichetta.startsWith('+ '));
  }
  assert.equal(invitoDi('ingresso').href, '/cultura/aggiungi/');
  assert.equal(invitoDi('non-esiste').testo, '');
  assert.equal(invitoDi('non-esiste').href, null);
  assert.equal(Object.keys(INVITI).length, 5);
  assert.equal(indirizzoPoesiaDi('abc def'), '/cultura/aggiungi/poesia/?autore=abc%20def');
});

test('GET /v1/culture: conteggi e assaggi nelle due forme, e forme che non si capiscono', () => {
  const a = leggiSezioni({ sections: { filastrocche: 6, indovinelli: 3, poesie: 7, curiosita: 1 }, teasers: { poesie: [{ id: 'a' }, { id: 'b' }, { id: 'c' }] } });
  assert.deepEqual(a.conti, { filastrocche: 6, indovinelli: 3, poesie: 7, curiosita: 1 });
  assert.equal(a.assaggi.poesie.length, 2);
  assert.equal(a.assaggi.filastrocche, undefined);
  const b = leggiSezioni({ sections: { filastrocche: { count: 2, teasers: [{ id: 'x' }] }, poesie: { total: 4 } } });
  assert.equal(b.conti.filastrocche, 2);
  assert.equal(b.conti.poesie, 4);
  assert.equal(b.conti.curiosita, 0);
  assert.equal(b.assaggi.filastrocche.length, 1);
  assert.deepEqual(leggiSezioni(null).conti, { filastrocche: 0, indovinelli: 0, poesie: 0, curiosita: 0 });
  assert.deepEqual(leggiSezioni({ sections: { poesie: 'tanti' } }).assaggi, {});
});
