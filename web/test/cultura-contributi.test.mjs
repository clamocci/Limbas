// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura», S2: diritti (70 anni), righe in coppia, controllo del modulo e risposte del server (src/lib/cultura-contributi.ts).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  annoDa, controllaContributo, costruisciRichiesta, dirittiDi, inseritaDa, inseritoDa, origineTesto, leggiErroreServer, liberaPerDiritti, protettaFino,
  relazioniAmmesse, righeInCoppia, titoloDa,
} from '../src/lib/cultura-contributi.ts';

const OGGI = 2026;

test('70 anni: libera solo se morto da più di 70 anni; anno di morte vuoto = non libera', () => {
  assert.equal(liberaPerDiritti(1955, OGGI), true);   // 71 anni
  assert.equal(liberaPerDiritti(1956, OGGI), false);  // esattamente 70: ancora protetta
  assert.equal(liberaPerDiritti(1998, OGGI), false);
  assert.equal(liberaPerDiritti(null, OGGI), false);
  assert.equal(liberaPerDiritti(undefined, OGGI), false);
  assert.equal(liberaPerDiritti(Number.NaN, OGGI), false);
  assert.equal(protettaFino(1998), 2068);
});

test('«un\'altra persona» si propone solo per una poesia libera', () => {
  assert.deepEqual(relazioniAmmesse(1998, OGGI), ['autore', 'erede', 'permesso']);
  assert.deepEqual(relazioniAmmesse(null, OGGI), ['autore', 'erede', 'permesso']);
  assert.deepEqual(relazioniAmmesse(1900, OGGI), ['autore', 'erede', 'permesso', 'altro']);
});

test('la frase dei diritti: calcolata se protetta, nessuna se libera', () => {
  assert.equal(dirittiDi('Giuanne', 1921, 1998, OGGI).frase, 'Giuanne è morto nel 1998: la poesia è protetta fino al 2068.');
  assert.deepEqual(dirittiDi('Giuanne', 1850, 1900, OGGI), { libera: true, frase: '' });
  assert.match(dirittiDi('Efisio', 1938, null, OGGI).frase, /Senza l'anno di morte la poesia di Efisio/);
  assert.doesNotMatch(dirittiDi('', null, null, OGGI).frase, /di L'autore/);
  assert.equal(dirittiDi('', 1921, 1998, OGGI).frase.startsWith('L\'autore è morto'), true);
});

test('anno: solo cifre, al massimo quattro', () => {
  assert.equal(annoDa(' 1921 '), 1921);
  assert.equal(annoDa('19x1'), null);
  assert.equal(annoDa('12345'), null);
  assert.equal(annoDa(''), null);
});

test('righe in coppia: stesso numero di righe, traduzione obbligatoria, righe vuote tra le strofe ignorate', () => {
  const ok = righeInCoppia('uno\n\ndue', 'one\ntwo');
  assert.equal(ok.errore, null);
  assert.deepEqual(ok.coppie, [{ text: 'uno', translation: 'one' }, { text: 'due', translation: 'two' }]);
  assert.equal(righeInCoppia('', 'x').errore, 'testo_vuoto');
  assert.equal(righeInCoppia('a', '  ').errore, 'traduzione_vuota');
  const d = righeInCoppia('a\nb', 'x');
  assert.equal(d.errore, 'righe_diverse');
  assert.deepEqual([d.righeTesto, d.righeTraduzione], [2, 1]);
  assert.equal(righeInCoppia('a<b', 'x').errore, 'segni_vietati');
  assert.equal(righeInCoppia('a'.repeat(301), 'x').errore, 'riga_lunga');
  assert.equal(righeInCoppia('a\n'.repeat(81), 'x\n'.repeat(81)).errore, 'troppe_righe');
});

const base = () => ({
  tipo: 'poesia', titolo: '', paese: 'Bitti', lingua: 'nuorese', testo: 'uno\ndue', traduzione: 'one\ntwo', quando: '', argomenti: ['natura'], origine: 'quaderno', origineNota: '',
  autore: { id: '', nome: '[ESEMPIO] Giuanne Esempiu', paese: 'Bitti', nato: '1921', circa: false, morto: '1998', chiEra: '' },
  relazione: 'erede', parola: 'nipote', consenso: true, nomeAutore: true, risposta: '', rispostaTraduzione: '', note: '',
});

test('titolo: dalla prima riga, senza i segni che il server rifiuta e accorciato a una parola intera', () => {
  assert.equal(titoloDa('\n  Sa domo "in sa" costa & oltre\nseconda'), 'Sa domo in sa costa  oltre'.replace('  ', ' '));
  const lungo = 'parola '.repeat(40);
  const t = titoloDa(lungo);
  assert.ok(t.length <= 120 && !t.endsWith(' ') && t.endsWith('parola'));
  assert.equal(titoloDa('<<>>'), '');
});

test('poesia completa: nessun errore; un campo per volta mancante dà il suo errore', () => {
  assert.deepEqual(controllaContributo(base(), OGGI), {});
  const prova = (cambia, campo) => { const d = base(); cambia(d); assert.ok(controllaContributo(d, OGGI)[campo], campo); };
  prova((d) => { d.traduzione = ''; }, 'traduzione');
  prova((d) => { d.traduzione = 'solo una'; }, 'traduzione');
  prova((d) => { d.titolo = 'a&b'; }, 'titolo');
  prova((d) => { d.argomenti = []; }, 'argomenti');
  prova((d) => { d.argomenti = ['natura', 'amore', 'nostalgia', 'fede-feste']; }, 'argomenti');
  prova((d) => { d.autore.nato = ''; }, 'autore-nato');
  prova((d) => { d.autore.nato = '999'; }, 'autore-nato');
  prova((d) => { d.autore.morto = '1900'; }, 'autore-morto');
  prova((d) => { d.autore.nome = 'A "B"'; }, 'autore-nome');
  prova((d) => { d.autore.chiEra = 'x'.repeat(401); }, 'chi-era');
  prova((d) => { d.relazione = ''; }, 'relazione');
  prova((d) => { d.consenso = false; }, 'consenso');
  prova((d) => { d.nomeAutore = false; }, 'nome-autore');
  prova((d) => { d.origine = ''; }, 'origine');
  prova((d) => { d.origine = 'stampata'; }, 'origine-nota');
  prova((d) => { d.lingua = ''; }, 'lingua');
  // il paese è facoltativo, e con un autore già scelto non si ricontrollano i suoi dati
  const d = base(); d.paese = ''; d.autore = { id: 'abc', nome: '', paese: '', nato: '', circa: false, morto: '', chiEra: '' }; d.relazione = 'autore';
  assert.deepEqual(controllaContributo(d, OGGI), {});
});

test('«un\'altra persona» è rifiutata se la poesia è protetta o l\'anno di morte manca, accettata se libera', () => {
  const d = base(); d.relazione = 'altro';
  assert.ok(controllaContributo(d, OGGI).relazione);
  d.autore.morto = '';
  assert.ok(controllaContributo(d, OGGI).relazione);
  d.autore.nato = '1850'; d.autore.morto = '1900';
  assert.equal(controllaContributo(d, OGGI).relazione, undefined);
});

test('filastrocca e indovinello: traduzione obbligatoria, argomenti da uno a tre solo per la filastrocca, stampata chiede dove', () => {
  const f = { ...base(), tipo: 'filastrocca', origine: 'orale', relazione: '' };
  assert.deepEqual(controllaContributo(f, OGGI), {});
  f.traduzione = '';
  assert.ok(controllaContributo(f, OGGI).traduzione);
  f.traduzione = 'one\ntwo'; f.argomenti = [];
  assert.ok(controllaContributo(f, OGGI).argomenti);
  f.argomenti = ['natura']; f.origine = 'stampata';
  assert.ok(controllaContributo(f, OGGI)['origine-nota']);
  f.origineNota = 'Un libro, 1950';
  assert.deepEqual(controllaContributo(f, OGGI), {});
  const i = { ...base(), tipo: 'indovinelli', argomenti: [], origine: 'orale', relazione: '', testo: 'Domanda?', traduzione: 'Question?' };
  assert.ok(controllaContributo(i, OGGI).risposta);
  assert.ok(controllaContributo(i, OGGI)['risposta-traduzione']);
  i.risposta = 'Su puale'; i.rispostaTraduzione = 'La secchia';
  assert.deepEqual(controllaContributo(i, OGGI), {});
  i.risposta = 'x'.repeat(121);
  assert.ok(controllaContributo(i, OGGI).risposta);
});

test('richiesta: forma del contratto, titolo dal primo verso, niente stringhe vuote', () => {
  const r = costruisciRichiesta(base());
  assert.equal(r.kind, 'poesia');
  assert.equal(r.title, 'uno');
  assert.equal(r.relation, 'erede');
  assert.equal(r.relationWord, 'nipote');
  assert.equal(r.consent, true);
  assert.deepEqual(r.origin, { kind: 'quaderno', note: undefined });
  assert.equal(r.when, undefined);
  assert.equal(r.authorId, undefined);
  assert.equal(r.newAuthor.bio, undefined);
  assert.equal(r.newAuthor.born, 1921);
  assert.equal(r.newAuthor.bornApprox, undefined);
  assert.deepEqual(r.verses, [{ text: 'uno', translation: 'one' }, { text: 'due', translation: 'two' }]);
  const a = base(); a.relazione = 'autore'; a.autore.id = 'g-1';
  const ra = costruisciRichiesta(a);
  assert.equal(ra.relationWord, undefined);
  assert.equal(ra.authorId, 'g-1');
  assert.equal('newAuthor' in ra, false);
  const i = costruisciRichiesta({ ...base(), tipo: 'indovinelli', testo: 'D?', traduzione: 'Q?', risposta: 'x', rispostaTraduzione: 'y' });
  assert.deepEqual(i.riddles, [{ question: 'D?', translation: 'Q?', answer: 'x', answerTranslation: 'y' }]);
  assert.equal('verses' in i, false);
  assert.equal('topics' in i, false);
  assert.equal('newAuthor' in i, false);
  assert.equal('relation' in i, false);
  const f = costruisciRichiesta({ ...base(), tipo: 'canto', quando: ' 31 dicembre ' });
  assert.equal(f.when, '31 dicembre');
  assert.equal('relation' in f, false);
});

test('note: facoltative, al massimo 2000 caratteri, senza < >; una nota vuota non si manda', () => {
  assert.equal(costruisciRichiesta(base()).note, undefined);
  const d = { ...base(), note: '  La parola «ziu» qui è un titolo di rispetto.\nSecondo rigo.  ' };
  assert.deepEqual(controllaContributo(d, OGGI), {});
  assert.equal(costruisciRichiesta(d).note, 'La parola «ziu» qui è un titolo di rispetto.\nSecondo rigo.');
  assert.deepEqual(controllaContributo({ ...base(), note: 'x'.repeat(2000) }, OGGI), {});
  assert.ok(controllaContributo({ ...base(), note: 'x'.repeat(2001) }, OGGI).note);
  assert.ok(controllaContributo({ ...base(), note: 'a <b>' }, OGGI).note);
  assert.equal(leggiErroreServer(422, { error: 'invalid_text', errors: ['note'] }).campo, 'note');
});

test('errori del server: codici noti accanto al campo, nomi dei campi tradotti, il resto in fondo', () => {
  assert.equal(leggiErroreServer(422, { error: 'rights_required' }).campo, 'relazione');
  assert.equal(leggiErroreServer(422, { error: 'consent_required' }).campo, 'consenso');
  const e = leggiErroreServer(409, { error: 'author_exists', authorId: 'g-9' });
  assert.deepEqual([e.campo, e.autoreId], ['autore-nome', 'g-9']);
  const inv = leggiErroreServer(422, { error: 'invalid_text', errors: ['verses', 'topics', 'born', 'verses'] });
  assert.equal(inv.campo, 'testo');
  assert.deepEqual(inv.altri.map(([c]) => c), ['argomenti', 'autore-nato']);
  assert.equal(leggiErroreServer(429, { error: 'too_many_requests' }).campo, 'invio');
  assert.equal(leggiErroreServer(500, null).campo, 'invio');
  assert.equal(leggiErroreServer(0, null).campo, 'invio');
  assert.equal(leggiErroreServer(422, { error: 'invalid_text', errors: ['qualcosa-di-nuovo'] }).campo, 'invio');
});

test('«Inserita da»', () => {
  assert.equal(inseritaDa('poesia', 'Anna', 'erede, nipote'), 'Inserita da Anna, erede dell\'autore, nipote');
  assert.equal(inseritaDa('poesia', 'Anna', 'erede'), 'Inserita da Anna, erede dell\'autore');
  assert.equal(inseritaDa('poesia', 'Anna', 'l\'autore'), 'Inserita da Anna, che l\'ha scritta');
  assert.equal(inseritaDa('poesia', 'Anna', 'con il permesso degli eredi'), 'Inserita da Anna, con il permesso degli eredi');
  assert.equal(inseritaDa('poesia', 'una persona', null), 'Inserita da una persona');
  assert.equal(inseritaDa('indovinelli', 'Anna', ''), 'Inserito da Anna');
});

test('«Inserita da» senza la parola, e da dove viene a parole', () => {
  assert.equal(inseritoDa('Anna', 'erede, nipote'), 'Anna, erede dell\'autore, nipote');
  assert.equal(inseritoDa('Anna', null), 'Anna');
  assert.equal(origineTesto('stampata', 'Un libro, 1950'), 'Stampato: Un libro, 1950.');
  assert.equal(origineTesto('stampata', null), 'Stampato.');
  assert.match(origineTesto('quaderno', ''), /quaderno/);
  assert.equal(origineTesto('sconosciuto', null), '');
});
