// SPDX-License-Identifier: AGPL-3.0-or-later
// Le otto domande della scheda «Numeri» (mockup-v2/b3.html), una funzione per domanda. Le frasi e le regole stanno in numeri-testi.ts,
// i mattoni in numeri-grafici.ts. Solo totali, mai un dato per persona.
import { mk } from './staff';
import { NOME_LINGUA } from './lingue';
import { durata, meseLungo, num } from './numeri-formati.ts';
import type { Archivio, Consultazione, Metriche, Moduli, Ricerche, Tecnica, Visite } from './numeri-dati';
import {
  ancora, assi, assiColonne, barraUnica, barreOrizzontali, blocco, cifre, colonneCoppie, colonneImpilate, colonneSemplici, dominio, elenco, elencoBarre,
  frase, grande, h3, INCHIOSTRO, legenda, nota, PETROLIO, tabella, TERRA,
} from './numeri-grafici';
import {
  andamentoCoda, archivioTesti, arrivanoTesti, attesaPerLingua, cercano, codaAttesa, colonne, contributiTesti, curatori, estremoDestro, giornoLungo,
  guardano, iscrittiAFine, iscrittiTesti, LINGUE_BROWSER, lingueDaiDati, NOME_CAMPAGNA, notaColonne, PAGINE, paroleSaltate, NOME_PERIODO, personeAlGiorno, personeOggi, primiGiorniPersone, provenienze,
  RIGHE_ARCHIVIO, SEZIONI_SITO, segnalazioni, sitoTesti, sommaPerColonna, type Colonna,
} from './numeri-testi.ts';
import type { Periodo } from './numeri-formati.ts';

/** `pochiDati`: meno di sette giorni di conteggio (il primo giorno); `since`: da quando si contano le visite. */
export type Contesto = { p: Periodo; oggi: string; from: string; to: string; csv: string; pochiDati: boolean; since: string | null };
export type Voce = { id: string; titolo: string; dom: (n: number, primo: boolean) => HTMLElement };

const NON_LEGGO = 'Non riesco a leggere questi numeri. Riprova fra poco.';
export const sezioneGuasta = (id: string, titolo: string): Voce => ({
  id, titolo, dom: (n, primo) => dominio(n, id, titolo, [titolo], [], [nota(NON_LEGGO)], primo),
});

/** I giorni di una colonna sommati, a partire da una mappa giorno → valore. */
const mappa = <T extends { day: string }>(righe: T[], v: (r: T) => number) => new Map(righe.map((r) => [r.day, v(r)]));
/** Le colonne dei grafici «al giorno»: un giorno per colonna fino a 30 giorni, un mese per colonna oltre. */
const colonneGiorni = (da: string, a: string, p: Periodo): Colonna[] => colonne(da, a, p === '12m' ? '12m' : '7g');
const dalConteggio = (da: string, since: string | null) => (since !== null && since > da ? since : da);

// ---- 1. persone -------------------------------------------------------------------------------------------------------------------
/** Uno dei due contatori di «Persone»: l'occhiello, il numero grande, cosa conta e, se serve, una riga piccola. */
const contatore = (cls: string, occhiello: string, numero: string, etichetta: string, piccola = '') => mk('span', `nz-cnt ${cls}`,
  mk('span', 'nz-cap', occhiello), mk('span', 'nz-big nz-num', numero), mk('span', 'nz-et', etichetta), ...(piccola ? [mk('span', 'nz-pic', piccola)] : []));

export function persone(v: Visite, c: Contesto, minVisitatori: number): Voce {
  const id = 'persone';
  const domanda = 'Quante persone vengono?';
  return {
    id, titolo: 'Persone',
    dom(n, primo) {
      const oggi = personeOggi(v, c.oggi);
      const due = (media: string, etichetta: string) => [mk('span', 'nz-contatori',
        contatore('nz-oggi', 'Oggi', oggi.persone, 'persone, finora', oggi.visite),
        contatore('nz-cnt-periodo', NOME_PERIODO[c.p], media, etichetta))];
      const condivisioni = v.shares.reduce((s, x) => s + x.count, 0);
      const ascolti = (v.cardsByType ?? []).find((x) => x.type === 'ascolti')?.count ?? 0;
      const somme = () => cifre([[num(v.visits.value), 'visite'], [num(v.cardsOpened.value), 'schede aperte'], [num(ascolti), 'voci ascoltate'], [num(condivisioni), 'condivisioni']], true);
      const diCosa = `Le cifre qui sopra sono dei ${NOME_PERIODO[c.p]}, oggi compreso.`;
      if (c.pochiDati) {
        const t = primiGiorniPersone(v, c.oggi, minVisitatori);
        return dominio(n, id, domanda, due(t.media, t.etichetta), [t.sotto], [
          somme(), nota(diCosa, 'nz-sopra'),
          mk('p', 'nz-vuoto nz-poi', mk('b', '', 'Da qui in poi'), ` ${t.da}`), mk('p', 'nz-vuoto', mk('b', '', 'Da dove partire:'), ' quando condividi Limbas aggiungi ', mk('code', '', '?da=whatsapp'), ' o ', mk('code', '', '?da=volantino'), ` al link, così qui vedi quante persone arrivano da lì.`),
        ], primo);
      }
      const t = personeAlGiorno(v, c.p);
      const da = dalConteggio(c.from, v.countingSince);
      const cols = colonneGiorni(da, c.to, c.p);
      const giorno = mappa(v.daily, (d) => d.visitors);
      const valori = c.p === '12m'
        ? cols.map((k) => { const s = sommaPerColonna([k], giorno)[0]!; return k.giorni > 0 ? Math.round(s / k.giorni) : 0; })
        : sommaPerColonna(cols, giorno);
      const oggiAMeta = c.p !== '12m' && c.to === c.oggi;
      const spiega = c.p === '12m' ? 'Ogni colonna è un mese: le persone al giorno, in media.'
        : oggiAMeta ? 'Ogni colonna è un giorno; quella chiara è oggi, ancora a metà, e non entra nella media.' : 'Ogni colonna è un giorno.';
      return dominio(n, id, domanda, due(t.grande, t.etichetta), frase(t.sotto), [
        colonneSemplici(valori, v.visitorsPerDay.average, cols.map((k, i) => `${k.etichetta}: ${num(valori[i]!)}`), oggiAMeta),
        assi(c.p === '12m' ? `${meseLungo(da.slice(0, 7))} ${da.slice(0, 4)}` : giornoLungo(da), estremoDestro(c.to, c.oggi)),
        cifre([[num(v.visits.value), 'visite'], [num(v.cardsOpened.value), 'schede aperte'], [num(ascolti), 'voci ascoltate'], [num(condivisioni), 'condivisioni']]),
        nota(`${spiega} Chi torna lo stesso giorno conta una volta. ${diCosa}`, 'nz-sopra'),
      ], primo);
    },
  };
}

// ---- 2. cosa guardano -------------------------------------------------------------------------------------------------------------
const tipi = (cons: Consultazione, v: Visite) => {
  const carte = (k: string) => (v.cardsByType ?? []).find((x) => x.type === k)?.count ?? 0;
  const cultura = (s: string) => ((cons.cultureBySection ?? []).find((x) => x.section === s)?.items ?? []).map((i) => ({ nome: i.title, n: i.count }));
  const lingua = (code: string) => NOME_LINGUA[code] ?? code;
  return [
    { titolo: 'Parole', testata: `${num(carte('parole'))} aperte`, righe: cons.words.map((x) => ({ nome: x.text, n: x.count, grassetto: true })) },
    { titolo: 'Proverbi e modi di dire', testata: num(carte('modi')), righe: cons.sayings.map((x) => ({ nome: `«${x.text}»`, n: x.count })) },
    { titolo: 'Frasi di tutti i giorni', testata: num(carte('frasi')), righe: cons.daily.map((x) => ({ nome: x.text, n: x.count })) },
    { titolo: 'Poesie', testata: num(carte('poesie')), righe: cultura('poesie') },
    { titolo: 'Filastrocche e canti', testata: num(carte('filastrocche')), righe: cultura('filastrocche') },
    { titolo: 'Indovinelli', testata: num(carte('indovinelli')), righe: cultura('indovinelli') },
    { titolo: 'Curiosità', testata: num(carte('curiosita')), righe: cultura('curiosita') },
    { titolo: 'Autori', testata: num(carte('autori')), righe: cons.authors.map((x) => ({ nome: x.name, n: x.count })) },
    { titolo: 'Paesi nell’Atlante', testata: num(carte('paesi')), righe: cons.places.map((x) => ({ nome: x.name, n: x.count })) },
    { titolo: 'Lingue scelte', testata: 'filtri e ricerche', righe: cons.languages.map((x) => ({ nome: lingua(x.code), n: x.count })) },
    { titolo: 'Voci ascoltate', testata: num(cons.listens.total), righe: cons.listens.byLanguage.map((x) => ({ nome: lingua(x.code), sotto: x.places.slice(0, 2).map((p) => p.name).join(', '), n: x.count })) },
    { titolo: 'Pagine del sito', testata: `${num(v.visits.value)} visite`, righe: v.pages.map((x) => ({ nome: PAGINE[x.page] ?? x.page, n: x.count })) },
  ] as { titolo: string; testata: string; righe: { nome: string; sotto?: string; n: number; grassetto?: boolean }[] }[];
};
export function guardanoVoce(cons: Consultazione, v: Visite): Voce {
  const id = 'guardano';
  return {
    id, titolo: 'Cosa guardano',
    dom(n, primo) {
      const t = guardano(cons);
      const ordine = ['parole', 'frasi', 'atlante', 'cultura'];
      const voci = ordine.map((k) => cons.sections.find((s) => s.section === k)).filter((s) => !!s && s.count > 0).map((s) => ({ nome: SEZIONI_SITO[s!.section]!.nome, c: SEZIONI_SITO[s!.section]!.colore, quota: s!.share, testo: `${Math.round(s!.share)}%` }));
      const griglia = mk('div', 'nz-tipi', ...tipi(cons, v).filter((x) => x.righe.length > 0).map((x) => mk('div', 'nz-tipo',
        mk('div', 'nz-tt', mk('h3', '', x.titolo), mk('span', 'nz-num', x.testata)),
        elencoBarre(x.righe.slice(0, 3)))));
      return dominio(n, id, 'Cosa guardano?', [t.titolo], [t.sotto], [
        ...barraUnica(voci), griglia,
      ], primo);
    },
  };
}

// ---- 3. ricerche -------------------------------------------------------------------------------------------------------------------
export function ricercheVoce(r: Ricerche, c: Contesto): Voce {
  const id = 'cercano';
  return {
    id, titolo: 'Ricerche',
    dom(n, primo) {
      const t = cercano(r, r.countingSince);
      const da = dalConteggio(c.from, r.countingSince);
      const cols = colonneGiorni(da, c.to, c.p);
      const trovate = mappa(r.daily, (d) => d.searches - d.notFound), perse = mappa(r.daily, (d) => d.notFound);
      const a = sommaPerColonna(cols, trovate), b = sommaPerColonna(cols, perse);
      const grafico = colonneImpilate(cols.map((k, i) => ({ titolo: `${k.etichetta}: ${num(a[i]! + b[i]!)} ricerche, ${num(b[i]!)} senza risultato`, pezzi: [{ v: b[i]!, c: TERRA }, { v: a[i]!, c: INCHIOSTRO }] })));
      const aggiungi = (term: string, listed: boolean) => (listed ? mk('span', 'nz-agg nz-fatto', 'In elenco') : ancora('nz-agg', 'Aggiungi alle parole', `/parole/aggiungi/?it=${encodeURIComponent(term)}`));
      const persone = (k: number) => `${num(k)} ${k === 1 ? 'persona' : 'persone'}`;
      const mancano = mk('ul', 'nz-el nz-az', ...r.notFoundTerms.slice(0, 5).map((x) => mk('li', '', mk('span', 'nz-t', mk('b', '', x.term)), mk('span', 'nz-p', persone(x.visitors)), aggiungi(x.term, x.listed))));
      const trovateTop = elenco(r.foundTerms.slice(0, 5).map((x) => ({ nome: x.term, grassetto: true, valore: persone(x.visitors) })));
      const corpo: Node[] = [
        blocco(legenda([{ nome: 'trovano qualcosa', c: INCHIOSTRO }, { nome: 'senza risultato', c: TERRA }]), grafico, assi(giornoLungo(da), estremoDestro(c.to, c.oggi)), nota(t.nota, 'nz-sotto')),
      ];
      const due = mk('div', 'nz-due');
      due.style.marginTop = '34px';
      if (r.notFoundTerms.length) due.append(mk('div', '', h3('Cercate e non trovate'), mancano));
      if (r.foundTerms.length) due.append(mk('div', '', h3('Le più cercate, e trovate'), trovateTop));
      if (due.childElementCount) corpo.push(due);
      corpo.push(cifre(t.trovate.map(([n2, e]) => [n2, e])));
      const altre = r.otherNotFoundSearches > 0 ? ` Altre ${num(r.otherNotFoundSearches)} ricerche senza risultato non si mostrano.` : '';
      corpo.push(nota(`Una parola compare solo se l'hanno cercata almeno ${r.minVisitors} persone diverse nello stesso giorno.${altre}`, 'nz-dopo'));
      return dominio(n, id, 'Cosa cercano e non trovano?', [t.titolo], [t.sotto], corpo, primo);
    },
  };
}

// ---- 4. archivio -------------------------------------------------------------------------------------------------------------------
export function archivioVoce(a: Archivio, m: Metriche | null, c: Contesto): Voce {
  const id = 'archivio';
  return {
    id, titolo: 'Archivio',
    dom(n, primo) {
      const t = archivioTesti(a, c.p);
      const cols = colonneGiorni(c.from, c.to, c.p);
      const f = mappa(a.daily, (d) => d.forms), fr = mappa(a.daily, (d) => d.phrases), cu = mappa(a.daily, (d) => d.culture);
      const x = sommaPerColonna(cols, f), y = sommaPerColonna(cols, fr), z = sommaPerColonna(cols, cu);
      const grafico = colonneImpilate(cols.map((k, i) => ({ titolo: `${k.etichetta}: ${num(x[i]! + y[i]! + z[i]!)} nuove`, pezzi: [{ v: x[i]!, c: TERRA }, { v: y[i]!, c: INCHIOSTRO }, { v: z[i]!, c: PETROLIO }] })));
      const righe = a.rows.filter((r) => RIGHE_ARCHIVIO[r.type]).map((r) => {
        const d = RIGHE_ARCHIVIO[r.type]!;
        return { celle: [d.nome, num(r.total), mk('span', r.new > 0 ? 'nz-piu' : '', r.new > 0 ? `+${num(r.new)}` : '0'), r.pending === null ? '—' : num(r.pending)] as (Node | string)[], sotto: d.sotto };
      });
      const corpo: Node[] = [
        blocco(legenda([{ nome: 'forme nelle lingue e parole', c: TERRA }, { nome: 'frasi, proverbi e corso', c: INCHIOSTRO }, { nome: 'Cultura e voci', c: PETROLIO }]), grafico, assi(giornoLungo(c.from), estremoDestro(c.to, c.oggi)),
          nota(c.p === '12m' ? 'Cose nuove approvate ogni mese. Il giorno di un caricamento dalle fonti non si conta qui.' : 'Cose nuove approvate ogni giorno. Il giorno di un caricamento dalle fonti non si conta qui.', 'nz-sotto')),
        blocco(tabella(['Che cosa', 'In tutto', 'Nuove nel periodo', 'In attesa adesso'], righe)),
      ];
      const lingue = lingueDaiDati(a.formsByLanguage, m?.languages).map(({ code, name }) => ({ code, nome: name ?? NOME_LINGUA[code] ?? code, ap: a.formsByLanguage?.find((l) => l.code === code)?.approved ?? 0, l: m?.languages?.find((l) => l.code === code) }));
      if (lingue.length > 0) {
        const max = Math.max(1, ...lingue.map((l) => l.ap));
        corpo.push(blocco(h3('Forme approvate per lingua, nel periodo'), barreOrizzontali(lingue.map((l) => ({
          nome: l.nome,
          sotto: !l.l ? undefined : l.l.curators === 0 ? mk('span', 'nz-ocra', `nessun curatore · ${num(l.l.pending)} in attesa`) : `${num(l.l.pending)} in attesa · ${curatori(l.l.curators)}`,
          quota: (l.ap / max) * 100, valore: num(l.ap),
        }))), nota('Solo totali per lingua, nessun nome di curatore.', 'nz-dopo')));
      }
      return dominio(n, id, 'Cosa cresce nell’archivio?', [t.titolo], [c.pochiDati ? 'Questi numeri vengono dall’archivio, non dalle visite: ci sono già tutti.' : t.sotto], corpo, primo);
    },
  };
}

// ---- 5. contributi e revisione ---------------------------------------------------------------------------------------------------
const NOME_TIPO: Record<string, string> = { parole: 'Traduci le parole', parola: 'Aggiungi una parola', detti: 'Proverbi e modi di dire', cultura: 'Cultura', voci: 'Voci' };
export function contributiVoce(m: Metriche, mod: Moduli | null, c: Contesto, perPersona: boolean): Voce {
  const id = 'contributi';
  return {
    id, titolo: 'Contributi e revisione',
    dom(n, primo) {
      const inviati = mod ? mod.submitted.value : m.submissions.total.value;
      const approvati = mod ? mod.approved : Math.max(0, m.decisions.total.value - m.decisions.rejected.value);
      const t = contributiTesti(inviati, approvati, mod ? mod.opened.value : null, m.reviewTime.median.value, c.since, c.oggi);
      const passi = mod
        ? mk('div', 'nz-passi', mk('span', '', mk('b', 'nz-num', num(mod.opened.value)), 'moduli aperti'), mk('span', 'nz-fr', '→'), mk('span', '', mk('b', 'nz-num', num(inviati)), 'inviati'), mk('span', 'nz-fr', '→'), mk('span', '', mk('b', 'nz-num', num(approvati)), 'approvati'))
        : mk('div', 'nz-passi', mk('span', '', mk('b', 'nz-num', num(inviati)), 'inviati'), mk('span', 'nz-fr', '→'), mk('span', '', mk('b', 'nz-num', num(approvati)), 'approvati'));
      const cols = colonne(c.from, c.to, c.p);
      const ins = sommaPerColonna(cols, mappa(m.daily, (d) => d.submissions)), app = sommaPerColonna(cols, mappa(m.daily, (d) => d.approvals));
      const coda = cols.map((k) => { const h = [...(m.queueHistory ?? [])].reverse().find((q) => q.day <= k.a); return h ? h.pending : (m.queueHistory?.[0]?.pending ?? 0); });
      const corpo: Node[] = [passi];
      const conDati = [...ins, ...app, ...coda].some((x) => x > 0);
      const grafico = mk('div', 'nz-blocco', legenda([{ nome: 'inviati', c: INCHIOSTRO }, { nome: 'approvati', c: TERRA }, { nome: `in attesa, a fine ${c.p === '7g' ? 'giorno' : c.p === '12m' ? 'mese' : 'settimana'}`, c: '#1C1A17', linea: true }]),
        colonneCoppie(cols.map((k, i) => ({ a: ins[i]!, b: app[i]!, titolo: `${k.etichetta}: ${num(ins[i]!)} inviati, ${num(app[i]!)} approvati, ${num(coda[i]!)} in attesa` })), m.queueHistory?.length ? coda : [], [INCHIOSTRO, TERRA]),
        assiColonne(cols.map((k) => k.etichetta)),
        nota([[notaColonne(cols, c.p), m.queueHistory?.length ? andamentoCoda(coda, c.p) : ''].filter(Boolean).join(' ')], 'nz-sotto'));
      grafico.style.marginTop = '30px';
      if (conDati) corpo.push(grafico);   // niente grafico vuoto
      if (mod && mod.types.length) {
        const somma = (k: 'opened' | 'submitted' | 'approved') => mod.types.reduce((s, x) => s + x[k], 0);
        corpo.push(blocco(tabella(['Modulo', 'Aperti', 'Inviati', 'Approvati'], [
          ...mod.types.map((x) => ({ celle: [NOME_TIPO[x.type] ?? x.type, num(x.opened), num(x.submitted), num(x.approved)] })),
          { celle: ['In tutto', num(somma('opened')), num(somma('submitted')), num(somma('approved'))], totale: true },
        ])));
      }
      const attese = attesaPerLingua(m, perPersona);
      if (attese.length) {
        const max = Math.max(1, ...attese.map((r) => r.secondi ?? 0));
        corpo.push(blocco(h3('Di solito decise dopo, per lingua'), barreOrizzontali(attese.map((r) => ({
          nome: NOME_LINGUA[r.code] ?? r.nome, sotto: r.curatori === 0 ? 'nessun curatore' : r.curatori === 1 ? 'un solo curatore' : undefined,
          quota: ((r.secondi ?? 0) / max) * 100, valore: r.secondi === null ? '—' : durata(r.secondi), acc: r.lenta,
        }))), nota('A metà delle proposte: quanto aspettano prima della decisione. Non è la velocità di una persona.', 'nz-dopo')));
      }
      const righe: { nome: string; sotto?: string; valore: string }[] = [];
      const mediana = m.reviewTime.median.value;
      if (mediana !== null) righe.push({ nome: 'Di solito decise dopo', sotto: m.reviewTime.p90.value !== null ? `9 su 10 entro ${durata(m.reviewTime.p90.value)}` : undefined, valore: durata(mediana) });
      if (!c.pochiDati) { righe.push({ nome: 'Corrette prima di approvarle', valore: num(m.decisions.corrected.value) }); righe.push({ nome: 'Rifiutate', valore: num(m.decisions.rejected.value) }); }
      righe.push({ nome: 'In attesa adesso', sotto: codaAttesa(m) ?? undefined, valore: num(m.queue.pending) });
      const s = segnalazioni(m, c.pochiDati);
      righe.push({ nome: 'Segnalazioni', sotto: s.sotto, valore: s.valore });
      const salt = paroleSaltate(m);
      if (!c.pochiDati && m.skippedWords.total.value > 0) righe.push({ nome: 'Parole saltate da chi traduce', sotto: salt ?? undefined, valore: num(m.skippedWords.total.value) });
      corpo.push(blocco(h3('Revisione'), elenco(righe)));
      return dominio(n, id, 'Quanti contribuiscono, e quanto aspettano?', [t.titolo], [t.sotto], corpo, primo);
    },
  };
}

// ---- 6. iscritti e curatori -----------------------------------------------------------------------------------------------------
export function iscrittiVoce(m: Metriche, c: Contesto, revisori: boolean): Voce {
  const id = 'iscritti';
  return {
    id, titolo: 'Iscritti e curatori',
    dom(n, primo) {
      const t = iscrittiTesti(m);
      const k = m.curators;
      const cifreRiga = c.pochiDati
        ? cifre([[num(m.users.total), 'iscritti in tutto'], [num(m.contributors.active.value), 'hanno contribuito'], [num(k.total), 'curatori'], [num(k.withoutCurator.length), k.withoutCurator.length === 1 ? 'lingua senza curatore' : 'lingue senza curatore']], true)
        : cifre([[num(m.users.total), 'iscritti in tutto'], [`+${num(m.registrations.value)}`, 'nel periodo'], [num(m.contributors.active.value), 'hanno contribuito'], [num(m.contributors.new.value), 'per la prima volta']], true);
      const cols = colonne(c.from, c.to, c.p);
      const nuovi = mappa(m.daily, (d) => d.registrations);
      const perCol = sommaPerColonna(cols, nuovi);
      const totali = iscrittiAFine(m.users.total, cols, nuovi);
      const unita = c.p === '7g' ? 'nel giorno' : c.p === '12m' ? 'nel mese' : 'nella settimana';
      const corpo: Node[] = [cifreRiga,
        blocco(legenda([{ nome: `nuovi ${unita}`, c: INCHIOSTRO }, { nome: 'iscritti in tutto', c: '#1C1A17', linea: true }]),
          colonneCoppie(cols.map((q, i) => ({ a: perCol[i]!, b: -1, titolo: `${q.etichetta}: ${num(perCol[i]!)} nuovi, ${num(totali[i]!)} in tutto` })), totali, [INCHIOSTRO, TERRA]), assiColonne(cols.map((q) => q.etichetta)))];
      if (!c.pochiDati) {
        const senza = k.withoutCurator;
        corpo.push(blocco(h3('Curatori'), elenco([
          { nome: 'Curatori', sotto: `in ${num(k.languagesCovered)} ${k.languagesCovered === 1 ? 'lingua' : 'lingue'} su ${num(k.languagesTotal)}`, valore: num(k.total) },
          { nome: 'Hanno deciso almeno una proposta nel periodo', valore: num(k.active) },
          { nome: 'Nuovi curatori', sotto: k.openInvitations > 0 ? `${num(k.openInvitations)} ${k.openInvitations === 1 ? 'invito ancora da accettare' : 'inviti ancora da accettare'}` : undefined, valore: num(k.new) },
          { nome: 'Lingue senza curatore', sotto: senza.length ? senza.map((l) => `${l.name.toLowerCase()}: ${num(l.pending)} ${l.pending === 1 ? 'proposta aspetta' : 'proposte aspettano'}`).join(' · ') : undefined, valore: num(senza.length) },
        ]), nota(revisori ? 'Solo numeri. Il lavoro di ogni curatore è nella sezione dei revisori, più in basso.' : 'Solo numeri. Il lavoro di ogni curatore resta nella vista dei revisori, spenta finché i curatori non sono avvisati.', 'nz-dopo')));
      }
      return dominio(n, id, 'Quante persone si iscrivono?', [t.titolo], [t.sotto], corpo, primo);
    },
  };
}

// ---- 7. da dove arrivano ---------------------------------------------------------------------------------------------------------
export function arrivanoVoce(v: Visite, c: Contesto): Voce | null {
  const id = 'arrivano';
  const breve = c.pochiDati;
  const t = arrivanoTesti(v, breve);
  if (!t) return null;
  return {
    id, titolo: 'Da dove arrivano',
    dom(n, primo) {
      const gruppi = provenienze(v, breve).sort((a, b) => b.share - a.share);
      const tutto = gruppi.length > 0 ? 100 / gruppi.reduce((s, g) => s + g.share, 0) : 1;
      const corpo: Node[] = [...barraUnica(gruppi.map((g) => ({ nome: g.nome, c: g.colore, quota: g.share * tutto, testo: `${Math.round(g.share)}%` })), true)];
      if (!breve) {
        const camp = [...v.campaigns].sort((a, b) => (a.name === 'altra' ? 1 : b.name === 'altra' ? -1 : b.count - a.count));
        const NOME_DISP: Record<string, string> = { telefono: 'Telefono', computer: 'Computer', tablet: 'Tablet' };
        const lingue = v.browserLanguages.reduce((o, l) => { const k = l.language === 'it' || l.language === 'en' ? l.language : 'altro'; o[k] = (o[k] ?? 0) + l.share; return o; }, {} as Record<string, number>);
        const due = mk('div', 'nz-due');
        due.style.marginTop = '30px';
        if (camp.length) due.append(mk('div', '', h3('Link condivisi'), elenco(camp.map((x) => ({ nome: x.name === 'altra' ? 'Altri' : (NOME_CAMPAGNA[x.name] ?? x.name.charAt(0).toUpperCase() + x.name.slice(1)), valore: num(x.count) })))));
        const dx = mk('div', '');
        if (v.devices.length) dx.append(h3('Con cosa'), elenco(v.devices.map((d) => ({ nome: NOME_DISP[d.device] ?? d.device, valore: `${Math.round(d.share)}%` }))));
        if (v.browserLanguages.length) {
          const l = h3('Lingua del browser');
          if (v.devices.length) l.style.marginTop = '22px';
          dx.append(l, elenco(['it', 'en', 'altro'].filter((k) => lingue[k] !== undefined).map((k) => ({ nome: k === 'altro' ? 'Altre' : LINGUE_BROWSER[k]!, valore: `${Math.round(lingue[k]!)}%` }))));
        }
        if (dx.childElementCount) due.append(dx);
        if (due.childElementCount) corpo.push(due);
        corpo.push(nota('Del sito di provenienza si tiene solo il tipo (motore di ricerca, social…), mai il nome.', 'nz-dopo'));
      }
      return dominio(n, id, 'Da dove arrivano, e con cosa?', [t.titolo], [t.sotto], corpo, primo);
    },
  };
}

// ---- 8. il sito ---------------------------------------------------------------------------------------------------------------------
export function sitoVoce(tec: Tecnica): Voce | null {
  const id = 'sito';
  const t = sitoTesti(tec);
  if (!t) return null;
  return {
    id, titolo: 'Il sito',
    dom: (n, primo) => dominio(n, id, 'Il sito funziona bene?', [t.titolo], [t.sotto], [elenco(t.righe.map((r) => ({ nome: r.nome, sotto: r.sotto, valore: num(r.richieste) })))], primo),
  };
}

/** Il piede: il CSV e come si conta. */
export function piede(csv: string): HTMLElement {
  return mk('div', 'nz-fondo', ancora('nz-nota', 'Scarica i numeri (CSV)', csv), mk('span', 'nz-nota', 'Nessun cookie, nessun dato per persona su chi visita: ', ancora('', 'come contiamo', '/privacy/'), '.'));
}
