// SPDX-License-Identifier: AGPL-3.0-or-later
import test from 'node:test';
import assert from 'node:assert/strict';
import {
  proporzione, suDieci, colonne, notaColonne, andamentoCoda, personeAlGiorno, primiGiorniPersone, personeOggi, guardano, cercano, archivioTesti, contributiTesti,
  attesaPerLingua, iscrittiAFine, iscrittiTesti, provenienze, arrivanoTesti, sitoTesti, sommaPerColonna, giornoConSettimana, segnalazioni, lingueDaiDati,
} from '../src/lib/numeri-testi.ts';

const visite = (extra = {}) => ({
  countingSince: '2026-11-01', visitorsPerDay: { average: 412, max: 1185, maxDay: '2026-12-03', previousAverage: 368 },
  daily: [], sources: [], campaigns: [], devices: [], ...extra,
});

test('proporzione e suDieci dicono le quote a parole', () => {
  assert.equal(proporzione(52), 'Metà');
  assert.equal(proporzione(25), 'Un quarto');
  assert.equal(proporzione(33), 'Un terzo');
  assert.equal(proporzione(95), 'Quasi tutte');
  assert.equal(proporzione(41), '41 su 100');
  assert.equal(suDieci(38), 'Quasi 4 su 10');
  assert.equal(suDieci(41), 'Più di 4 su 10');
});

test('le colonne: giorni, settimane da lunedì (con i capi tagliati) e mesi', () => {
  const sett = colonne('2026-11-15', '2026-12-14', '30g');
  assert.deepEqual(sett.map((c) => c.giorni), [1, 7, 7, 7, 7, 1]);
  assert.equal(sett[1].etichetta, '16–22 nov');
  assert.equal(sett[3].etichetta, '30 nov–6 dic');
  assert.equal(notaColonne(sett, '30g'), 'La prima colonna è un giorno solo. L\'ultima è la settimana in corso.');
  assert.equal(colonne('2026-12-08', '2026-12-14', '7g').length, 7);
  const mesi = colonne('2025-12-15', '2026-12-14', '12m');
  assert.equal(mesi.length, 13);
  assert.equal(mesi[0].parziale, true);
  assert.equal(mesi[0].giorni, 17);
  // ogni giorno cade in una sola colonna
  assert.equal(sett.reduce((s, c) => s + c.giorni, 0), 30);
  assert.equal(mesi.reduce((s, c) => s + c.giorni, 0), 365);
});

test('sommaPerColonna somma i giorni di ogni colonna', () => {
  const cols = colonne('2026-12-01', '2026-12-09', '30g');
  const g = new Map([['2026-12-01', 5], ['2026-12-07', 2], ['2026-12-08', 4]]);
  assert.deepEqual(sommaPerColonna(cols, g), [5, 6]);
  assert.equal(sommaPerColonna(cols, g).reduce((s, n) => s + n, 0), 11);
});

test('la coda: cresce, cala o resta', () => {
  assert.match(andamentoCoda([118, 130, 140, 150, 158], '30g'), /cresce di una decina a settimana/);
  assert.match(andamentoCoda([50, 40, 30], '30g'), /cala di una decina/);
  assert.match(andamentoCoda([10, 10, 10], '30g'), /resta più o meno uguale/);
});

test('persone: confronto con il periodo prima e primo giorno', () => {
  const t = personeAlGiorno(visite(), '30g');
  assert.equal(t.grande, '412');
  assert.deepEqual(t.sotto[1], { su: '12 su 100 in più' });
  assert.match(t.sotto.join(' ').replace(/\[object Object\]/g, ''), /30 giorni prima erano 368/);
  assert.equal(personeAlGiorno(visite({ visitorsPerDay: { average: 300, max: 5, maxDay: null, previousAverage: 400 } }), '7g').sotto[1].giu, '25 su 100 in meno');
  assert.equal(personeAlGiorno(visite({ visitorsPerDay: { average: 300, max: 5, maxDay: null, previousAverage: 0 } }), '7g').sotto.length, 0);
  const p = primiGiorniPersone(visite({ countingSince: '2026-12-14' }), '2026-12-14', 3);
  assert.equal(p.media, '—');
  assert.equal(p.etichetta, 'al giorno, da domani');
  assert.equal(p.sotto, 'Contiamo le visite da stamattina, 14 dicembre.');
  assert.match(p.da, /almeno 3 persone/);
  assert.equal(primiGiorniPersone(visite({ countingSince: null }), '2026-12-14', 3).etichetta, 'al giorno');
});

test('persone: oggi ha sempre il suo numero e la media dei primi giorni conta solo quelli finiti', () => {
  const v = visite({
    countingSince: '2026-12-14', visitorsPerDay: { average: 11, max: 20, maxDay: '2026-12-15', previousAverage: 0 },
    daily: [{ day: '2026-12-16', visitors: 3, visits: 4 }],
  });
  assert.deepEqual(personeOggi(v, '2026-12-16'), { persone: '3', visite: '4 visite' });
  assert.deepEqual(personeOggi(v, '2026-12-17'), { persone: '0', visite: '0 visite' });
  const p = primiGiorniPersone(v, '2026-12-16', 3);
  assert.equal(p.media, '11');
  assert.equal(p.sotto, 'Contiamo le visite da lunedì 14 dicembre: la media conta i 2 giorni finiti, oggi no. Il giorno con più persone è stato martedì 15 dicembre: 20.');
  assert.match(primiGiorniPersone(v, '2026-12-15', 3).sotto, /la media conta il giorno finito, oggi no/);
});

test('giorno con la settimana', () => assert.equal(giornoConSettimana('2026-12-03'), 'giovedì 3 dicembre'));

test('cosa guardano: la sezione più vista e la sua quota', () => {
  const g = guardano({ sections: [{ section: 'parole', count: 5, share: 52 }, { section: 'cultura', count: 2, share: 13 }] });
  assert.equal(g.titolo, 'Soprattutto le parole');
  assert.match(g.sotto, /^Metà delle pagine viste sono parole\./);
});

test('ricerche: titolo, quota senza risultato e come si trovano', () => {
  const r = { found: 5341, notFound: 869, notFoundTerms: [{}], daily: [], byMatched: [{ matched: 'italiano', count: 66 }, { matched: 'sdc', count: 28 }, { matched: 'piu', count: 3 }], countingSince: null };
  const t = cercano(r, null);
  assert.equal(t.titolo, '14 ricerche su 100 non trovano niente');
  assert.match(t.sotto, /6\.210 ricerche in tutto, 5\.341 trovano qualcosa\./);
  assert.deepEqual(t.trovate.map((x) => x[0]), ['68%', '29%', '3%']);
  const giorni = Array.from({ length: 30 }, (_, i) => ({ day: `2026-11-${String(i + 1).padStart(2, '0')}`, searches: 100, notFound: i < 15 ? 18 : 11 }));
  assert.match(cercano({ ...r, daily: giorni }, null).nota, /erano 18 su 100 all'inizio di novembre, oggi 11\.$/);
  assert.equal(cercano({ ...r, notFound: 0 }, null).titolo, 'Tutte le ricerche trovano qualcosa');
});

test('archivio: cose nuove e dettaglio', () => {
  const a = { newTotal: 304, rows: [{ type: 'forms', new: 180 }, { type: 'poems', new: 5 }, { type: 'rhymes', new: 9 }, { type: 'riddles', new: 3 }, { type: 'curiosities', new: 5 }] };
  const t = archivioTesti(a, '30g');
  assert.equal(t.titolo, '304 cose nuove in 30 giorni');
  assert.match(t.sotto, /La Cultura è cresciuta di 22 pezzi, le forme nelle lingue di 180\./);
  assert.equal(archivioTesti({ newTotal: 0, rows: [] }, '7g').titolo, 'Niente di nuovo in 7 giorni');
  assert.equal(archivioTesti({ newTotal: 1, rows: [] }, '7g').titolo, '1 cosa nuova in 7 giorni');
});

test('contributi: imbuto e attesa', () => {
  const t = contributiTesti(318, 241, 1240, 39600, null, '2026-12-14');
  assert.equal(t.titolo, '318 contributi inviati, 241 approvati');
  assert.equal(t.sotto, "Di 4 moduli aperti, circa 1 arriva fino all'invio. Una proposta di solito si decide in 11 ore.");
  assert.match(contributiTesti(318, 241, null, 39600, '2026-12-14', '2026-12-14').sotto, /lo contiamo da oggi\.$/);
});

test('l\'attesa per lingua: ordine, «—» in fondo e la più lenta segnata solo se il doppio della media', () => {
  const l = (code, medianSeconds, curators) => ({ code, name: code, medianSeconds, curators });
  const m = { languages: [l('a', 3 * 86400, 1), l('b', 21600, 3), l('c', null, 0), l('d', 32400, 3)], reviewTime: { median: { value: 39600 } } };
  const r = attesaPerLingua(m);
  assert.deepEqual(r.map((x) => x.code), ['b', 'd', 'a', 'c']);
  assert.equal(r.find((x) => x.code === 'a').lenta, true);
  assert.equal(r.filter((x) => x.lenta).length, 1);
  const lento = attesaPerLingua({ ...m, reviewTime: { median: { value: 3 * 86400 } } });
  assert.equal(lento.filter((x) => x.lenta).length, 0);
});

test('iscritti: totale a fine colonna', () => {
  const cols = colonne('2026-12-01', '2026-12-14', '30g');
  const nuovi = new Map([['2026-12-02', 4], ['2026-12-10', 6]]);
  const t = iscrittiAFine(100, cols, nuovi);
  assert.equal(t[t.length - 1], 100);
  assert.equal(t[0], 94);
  assert.equal(iscrittiTesti({ registrations: { value: 71 }, confirmations: { value: 64 }, contributors: { active: { value: 57 }, new: { value: 21 } } }).sotto,
    '64 hanno confermato l\'indirizzo. 57 persone hanno contribuito, 21 per la prima volta.');
  assert.equal(iscrittiTesti({ registrations: { value: 1 }, confirmations: { value: 1 }, contributors: { active: { value: 0 }, new: { value: 0 } } }).titolo, '1 nuova iscritta');
});

test('da dove arrivano: i gruppi, il titolo e la legenda', () => {
  const v = visite({
    sources: [{ source: 'diretto', count: 38, share: 38 }, { source: 'campagna', count: 24, share: 24 }, { source: 'ricerca', count: 19, share: 19 }, { source: 'wikipedia', count: 2, share: 2 }, { source: 'altro', count: 1, share: 1 }],
    campaigns: [{ name: 'whatsapp', count: 29 }, { name: 'volantino-cagliari', count: 8 }, { name: 'condivisione', count: 4 }], devices: [{ device: 'telefono', share: 71 }, { device: 'computer', share: 26 }],
  });
  const t = arrivanoTesti(v, false);
  assert.equal(t.titolo, 'Quasi 4 su 10 vengono da soli');
  assert.match(t.sotto, /7 su 10 sono al telefono\.$/);
  const g = provenienze(v, false);
  assert.equal(g.find((x) => x.chiave === 'altri').share, 3);
  assert.equal(g.find((x) => x.chiave === 'campagna').nome, 'Link condivisi (WhatsApp, volantini…)');
  const primo = visite({ sources: [{ source: 'campagna', count: 78, share: 78 }, { source: 'diretto', count: 22, share: 22 }], campaigns: [{ name: 'whatsapp', count: 78 }], devices: [{ device: 'telefono', share: 80 }] });
  assert.equal(arrivanoTesti(primo, true).titolo, 'Quasi tutti dal link di WhatsApp');
  assert.equal(arrivanoTesti(primo, true).sotto, '8 su 10 dal telefono.');
  assert.equal(provenienze(primo, true).find((x) => x.chiave === 'diretto').nome, "Scrivono l'indirizzo");
  assert.equal(arrivanoTesti(visite(), false), null);
});

test('il sito: errori, richieste fermate e la spiegazione detta una volta sola', () => {
  const riga = (route, requests, errors5xx, slow) => ({ route, requests, errors4xx: 0, errors5xx, slow });
  const t = sitoTesti({ rejected429: [{ policy: 'x', count: 3 }], main: [riga('/v1/word', 7180, 0, 0), riga('/v1/search', 6400, 1, 4), riga('/v1/voices/{id:guid}/audio', 1520, 0, 9)] });
  assert.equal(t.titolo, 'Sì: 1 errore ogni 15.100 richieste');
  assert.equal(t.sotto, '3 richieste fermate perché troppo frequenti.');
  assert.deepEqual(t.righe.map((r) => r.nome), ['Ricerca', 'Ascolto delle voci', 'Scheda di una parola']);
  assert.equal(t.righe[0].sotto, '1 errore, 4 lente (oltre 1 secondo)');
  assert.equal(t.righe[1].sotto, 'nessun errore, 9 lente');
  assert.equal(sitoTesti({ rejected429: [], main: [riga('/v1/search', 0, 0, 0)] }), null);
  assert.equal(sitoTesti({ rejected429: [], main: [riga('/v1/search', 10, 0, 0)] }).titolo, 'Sì: nessun errore');
  assert.match(sitoTesti({ rejected429: [], main: [riga('/v1/search', 100, 5, 0)] }).titolo, /^Non sempre/);
});

test('segnalazioni: forma breve e forma piena', () => {
  const m = { reports: { opened: { value: 9 }, closed: { value: 8 }, closedKept: { value: 5 }, closedRemoved: { value: 3 }, openNow: 4 } };
  assert.deepEqual(segnalazioni(m, true), { sotto: '4 ancora aperte', valore: '9 nuove' });
  assert.equal(segnalazioni(m, false).sotto, '8 chiuse: 5 lasciate, 3 forme tolte · 4 ancora aperte');
});

test('le lingue vengono dai dati: l\'ordine fisso solo per ordinare, le altre in fondo per nome', () => {
  const r = lingueDaiDati([{ code: 'zzz', name: 'Zeta' }, { code: 'sro', name: 'Campidanese' }], [{ code: 'sdc', name: 'Logudorese' }, { code: 'aaa', name: 'Alfa' }, { code: 'sro', name: 'Campidanese' }], null);
  assert.deepEqual(r.map((x) => x.code), ['sdc', 'sro', 'aaa', 'zzz']);
  assert.deepEqual(lingueDaiDati(undefined, null), []);
});

test('con le statistiche per persona spente il tempo di una lingua con un curatore solo non si vede', () => {
  const l = (code, medianSeconds, curators) => ({ code, name: code, medianSeconds, curators });
  const m = { languages: [l('a', 7200, 1), l('b', 3600, 3)], reviewTime: { median: { value: 3600 } } };
  const spente = attesaPerLingua(m, false);
  assert.equal(spente.find((x) => x.code === 'a').secondi, null);
  assert.equal(spente.find((x) => x.code === 'a').lenta, false);
  assert.equal(spente.find((x) => x.code === 'b').secondi, 3600);
  assert.equal(attesaPerLingua(m, true).find((x) => x.code === 'a').secondi, 7200);
  assert.deepEqual(attesaPerLingua({ reviewTime: { median: { value: null } } }), []);
});
