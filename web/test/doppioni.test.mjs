// SPDX-License-Identifier: AGPL-3.0-or-later
// «Questa forma c'è già» e le copie nella coda: i testi e i gesti dei mockup di docs/Da fare/2026-12-12-doppioni-e-voci/.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { riquadro, testoInvio, voceObbligatoria, voceImpossibile, erroreGiaProposta } from '../src/lib/forma-uguale.ts';
import { gestoDi, rigaUguale, numeri, testoUnisci, fraseUnione, gruppoDi, spiegaChiudi } from '../src/lib/revisione-copie.ts';

const approvata = (voices, voiceSlots) => ({ state: 'approved', formId: 'f', text: 'bentu', place: 'Berchidda', voices, voiceSlots });

test('A1: forma approvata con posto: la voce è la scelta predefinita', () => {
  const r = riquadro(approvata(1, 2));
  assert.equal(r.titolo, 'Questa forma c\'è già per Berchidda');
  assert.equal(r.predefinita, 'voce');
  assert.match(r.opzioni[0].piccolo, /C'è posto per altre 2 voci\./);
  assert.equal(r.opzioni[1].titolo, 'È una grafia diversa: mandala lo stesso');
  assert.equal(testoInvio(approvata(1, 2), 'voce', 'Aggiungi la traduzione'), 'Manda la tua voce');
  assert.equal(voceObbligatoria(approvata(1, 2), 'voce'), true);
});

test('A1b: con tre voci la voce è spenta e dice perché, «mandala lo stesso» resta', () => {
  const r = riquadro(approvata(3, 0));
  assert.equal(r.opzioni[0].spenta, true);
  assert.equal(r.opzioni[0].piccolo, 'Berchidda ha già tre voci per bentu: per ora non ne servono altre.');
  assert.equal(r.predefinita, 'stesso');
  assert.equal(r.opzioni.at(-1).spenta, false);
});

test('A2: in attesa di un altro: si sostiene, e non si dice chi né quanti', () => {
  const e = { state: 'pending', proposalId: 'p', text: 'bentu', place: 'Berchidda', supportedByMe: false, myVoice: false, voiceSlots: 3 };
  const r = riquadro(e);
  assert.equal(r.titolo, 'Qualcuno l\'ha già proposta: la sostieni?');
  assert.equal(r.opzioni[0].titolo, 'Sì, la sostengo');
  assert.equal(testoInvio(e, 'sostegno', 'x'), 'Sostieni la proposta');
  assert.equal(voceObbligatoria(e, 'sostegno'), false);
});

test('nessuna forma: niente riquadro; una forma già mia: solo il messaggio', () => {
  assert.equal(riquadro({ state: 'none' }), null);
  assert.equal(riquadro({ state: 'mine', proposalId: 'p' }).soloMessaggio, true);
});

const P = (id, text, place, extra = {}) => ({ id, text, place, author: id, voice: { id: 'v' + id, place: place ?? '', seconds: 2 }, ...extra });

test('B1: unione di tre copie, due forme già approvate, una grafia diversa', () => {
  const ps = [
    P('Maria', 'bentu', 'Berchidda', { copies: [1, 2] }),
    P('Giuseppe', 'bentu', 'Berchidda', { copyOf: 0 }),
    P('Anna', 'Bentu', 'Berchidda', { copyOf: 0 }),
    P('Pietro', 'bentu', 'Ozieri', { sameAs: { id: 'a', text: 'bentu', place: 'Ozieri', voices: 1 } }),
    { ...P('Lucia', 'bentu', 'Ozieri', { sameAs: { id: 'a', text: 'bentu', place: 'Ozieri', voices: 1 } }), voice: null },
    { ...P('Franca', 'bèntu', 'Berchidda'), voice: null },
  ];
  assert.equal(rigaUguale(ps, 0).testo, 'Uguale ad altre 2 proposte qui sotto (2 e 3)');
  assert.equal(rigaUguale(ps, 1).testo, 'Uguale alla proposta 1 · entra con l\'unione');
  assert.equal(rigaUguale(ps, 2).testo, 'Uguale alla proposta 1 (cambia solo la maiuscola) · entra con l\'unione');
  assert.deepEqual(rigaUguale(ps, 3), { testo: 'Uguale a una forma già approvata: bentu, Ozieri', gesto: 'aggiungi' });
  assert.equal(rigaUguale(ps, 4).gesto, 'chiudi');
  assert.equal(rigaUguale(ps, 5).testo, 'Grafia diversa: si decide da sola');
  assert.deepEqual(gestoDi(ps, 0), { tipo: 'unisci', voci: 3, copie: [1, 2] });
  assert.deepEqual(gestoDi(ps, 2).copie, [0, 1]);
  assert.equal(gestoDi(ps, 5), null);
  assert.deepEqual(gruppoDi(ps, 3), []);
  assert.equal(testoUnisci(3), 'Approva e unisci le copie (3 voci)');
});

test('B3: con tre voci già approvate resta solo «Chiudi come copia»', () => {
  const ps = [P('Anna', 'bentu', 'Berchidda', { sameAs: { id: 'a', text: 'bentu', place: 'Berchidda', voices: 3 } })];
  assert.equal(gestoDi(ps, 0).tipo, 'chiudi');
  assert.match(rigaUguale(ps, 0).testo, /ha già 3 voci$/);
});

test('numeri e frase dell\'unione', () => {
  assert.equal(numeri([1, 2]), '2 e 3');
  assert.equal(numeri([1, 2, 3]), '2, 3 e 4');
  assert.equal(fraseUnione({ text: 'bentu', place: 'Berchidda', voicesAdded: 3, voicesOver: 0, people: ['Maria', 'Giuseppe', 'Anna'] }),
    'bentu approvata per Berchidda con 3 voci: le proposte di Maria, Giuseppe e Anna.');
});

test('rilievi: proposta in attesa senza posto o senza paese, la voce è spenta e dice perché', () => {
  const base = { state: 'pending', proposalId: 'p', text: 'bentu', place: 'Berchidda', supportedByMe: false, myVoice: false, voiceSlots: 3 };
  assert.equal(voceImpossibile(base), null);
  assert.match(voceImpossibile({ ...base, voiceSlots: 0 }), /ha già tre voci/);
  assert.match(voceImpossibile({ ...base, place: null }), /non ha un paese/);
  const r = riquadro({ ...base, supportedByMe: true, voiceSlots: 0 });
  assert.equal(r.opzioni[0].spenta, true);
  assert.equal(r.predefinita, 'stesso');
  assert.equal(voceObbligatoria({ ...base, voiceSlots: 0 }, 'sostegno'), false);
  assert.equal(erroreGiaProposta({ ...base, myVoice: true }), 'Questa grafia c\'è già: cambiala.');
  assert.match(erroreGiaProposta(base), /aggiungi la tua voce/);
});

test('rilievi: copia di una forma approvata con le sole voci di chi sostiene → «Aggiungi la voce»', () => {
  const sameAs = { id: 'a', text: 'bentu', place: 'Ozieri', voices: 1 };
  const sost = [{ id: 'v1', place: 'Ozieri', seconds: 2, by: 'Maria' }];
  assert.equal(gestoDi([{ id: 'p', text: 'bentu', place: 'Ozieri', author: 'Lucia', voice: null, supporterVoices: sost, sameAs }], 0).tipo, 'aggiungi');
  assert.equal(gestoDi([{ id: 'p', text: 'bentu', place: 'Ozieri', author: 'Lucia', voice: null, sameAs }], 0).tipo, 'chiudi');
});

test('rilievi: il conto delle voci dell\'unione non supera tre e non conta quelle tolte', () => {
  const v = (id, by) => ({ id, place: 'Berchidda', seconds: 2, by });
  const ps = [
    { id: 'a', text: 'bentu', place: 'Berchidda', author: 'A', voice: v('1'), supporterVoices: [v('2', 'x'), v('3', 'y')], copies: [1] },
    { id: 'b', text: 'bentu', place: 'Berchidda', author: 'B', voice: v('4'), copyOf: 0 },
  ];
  assert.equal(gestoDi(ps, 0).voci, 3);
  assert.equal(gestoDi(ps, 0, (id) => id === '3').voci, 3);
  assert.equal(gestoDi(ps, 0, (id) => id === '3' || id === '2').voci, 2);
});

test('rilievi: «ad Anna» davanti alla A', () => {
  const p = { id: 'p', text: 'bentu', place: 'Ozieri', author: 'Anna', voice: null, sameAs: { id: 'a', text: 'bentu', place: 'Ozieri', voices: 3 } };
  assert.match(spiegaChiudi(p)[0].testo, /: ad $/);
  assert.match(spiegaChiudi({ ...p, author: 'Maria' })[0].testo, /: a $/);
});
