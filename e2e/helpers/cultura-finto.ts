// SPDX-License-Identifier: AGPL-3.0-or-later
// Il server di «Cultura» finto, per le prove delle pagine delle sezioni (S1): risponde alle rotte pubbliche del contratto
// (docs/Da fare/2026-12-10-cultura/contratto-sezioni.md) con dati inventati, segnati [ESEMPIO], e applica davvero filtri, faccette e paginazione.
// Si installa con page.route: nessuna richiesta esce dal browser verso il server vero. Le poesie e gli autori sono tutti inventati;
// le filastrocche e le figure riprendono i passi di Deledda (1894, pubblico dominio) già nel repository.
import type { Page, Route } from '@playwright/test';

type Lingua = { code: string; name: string };
const LINGUE: Record<string, Lingua> = {
  nuorese: { code: 'nuorese', name: 'Sardo nuorese' }, src: { code: 'src', name: 'Sardo logudorese' },
  sro: { code: 'sro', name: 'Sardo campidanese' }, sdn: { code: 'sdn', name: 'Gallurese' },
};
const TEMI: Record<string, string> = { natura: 'Natura', 'casa-famiglia': 'Casa e famiglia', 'lavoro-campagna': 'Lavoro e campagna', nostalgia: 'Nostalgia', amore: 'Amore', 'fede-feste': 'Fede e feste' };
const PAG = (n: number) => `https://digitale-sammlungen.ulb.uni-bonn.de/ulbbndfg/content/pageview/${n}`;

export type AutoreDati = { id: string; name: string; place: string; born: number; died?: number; bornApprox?: boolean; bio?: string; bioBy?: string };
const guid = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
export const AUTORI: AutoreDati[] = [
  { id: guid(1), name: '[ESEMPIO] Giuanne Esempiu', place: 'Bitti', born: 1921, died: 1998, bio: "[ESEMPIO] Faceva il pastore e d'inverno scriveva sul quaderno dei conti.", bioBy: 'Anna, sua nipote' },
  { id: guid(2), name: '[ESEMPIO] Giuanne Esempiu', place: 'Sanluri', born: 1950, died: 2015 },
  { id: guid(3), name: '[ESEMPIO] Maria Prova', place: 'Ozieri', born: 1909, died: 1987 },
  { id: guid(4), name: '[ESEMPIO] Efisio Fintu', place: 'Sanluri', born: 1938 },
  { id: guid(5), name: '[ESEMPIO] Petru Esempiu', place: 'Tempio Pausania', born: 1899, died: 1971 },
];
/** Una poesia inserita da una persona (S2): chi, da dove viene e il testo dei diritti, come li dà il server. */
type Contributo = { name: string; relation: string | null; origin: { kind: string; note: string | null }; rights: { licence: string; free: boolean | null; protectedUntil: number | null; text: string } };
export type Poesia = { id: string; title: string; lingua: string; autore: number; temi: string[]; versi: [string, string][]; fonte: string; contributo?: Contributo };
export const POESIE: Poesia[] = [
  { id: 'esempio-sa-domo', title: '[ESEMPIO] Sa domo in sa costa', lingua: 'nuorese', autore: 1, temi: ['casa-famiglia', 'nostalgia'], fonte: 'Quaderno di famiglia',
    versi: [["In sa costa b'at una domo,", "Sulla costa c'è una casa,"], ['cun sa janna a su sole;', 'con la porta al sole;'], ['Sas pedras mi connoschen,', 'Le pietre mi conoscono,']] },
  { id: 'esempio-sa-nie', title: '[ESEMPIO] Sa nie', lingua: 'nuorese', autore: 1, temi: ['natura'], fonte: 'Quaderno di famiglia', versi: [['Sa nie falat in silenziu,', 'La neve scende in silenzio,']] },
  { id: 'esempio-su-pastore', title: '[ESEMPIO] Su pastore', lingua: 'nuorese', autore: 1, temi: ['lavoro-campagna'], fonte: 'Quaderno di famiglia', versi: [['Su pastore andat cun sas pegoras,', 'Il pastore va con le pecore,']] },
  { id: 'esempio-su-entu', title: '[ESEMPIO] Su entu de beranu', lingua: 'sro', autore: 2, temi: ['natura'], fonte: 'Foglio sciolto, in una lettera', versi: [['Su entu de beranu portat fragu de fenu,', 'Il vento di primavera porta odore di fieno,']] },
  { id: 'esempio-a-sa-luna', title: '[ESEMPIO] A sa luna', lingua: 'src', autore: 3, temi: ['natura'], fonte: 'Foglio sciolto, in una lettera', versi: [['Luna, chi ses bianca che lacte,', 'Luna, che sei bianca come il latte,']] },
  { id: 'esempio-su-trigu', title: '[ESEMPIO] Su trigu', lingua: 'sro', autore: 4, temi: ['lavoro-campagna', 'natura'], fonte: 'Giornale del paese, 1975', versi: [['Su trigu cantat cun su bentu,', 'Il grano canta con il vento,']] },
  { id: 'esempio-lu-ventu', title: '[ESEMPIO] Lu ventu', lingua: 'sdn', autore: 5, temi: ['natura'], fonte: 'Quaderno di famiglia', versi: [['Lu ventu passa e no torra,', 'Il vento passa e non torna,']] },
];
type Fil = { id: string; kind: string; title: string; when: string; versi: [string, string][]; page: number };
const FILASTROCCHE: Fil[] = [
  { id: 'su-candelarju', kind: 'filastrocca', title: 'Su candelarju', when: '31 dicembre', page: 90, versi: [['A nollu dazes su candelarju?', 'Ce lo date il candelaio?'], ['chi siat bonu e siat mannu,', 'che sia buono e sia grande,']] },
  { id: 'isperta-pilu', kind: 'filastrocca', title: 'Isperta, isperta, pilu', when: 'Mentre si pettinano i bambini', page: 44, versi: [['Isperta, isperta, pilu,', 'Pettina, pettina, capello,']] },
  { id: 'sole-sole', kind: 'filastrocca', title: 'Sole, sole', when: "Quando esce il sole d'inverno", page: 45, versi: [['Sole, sole,', 'Sole, sole,']] },
  { id: 'proghe-proghe', kind: 'filastrocca', title: 'Proghe, proghe', when: "Nelle piogge d'estate", page: 45, versi: [['Proghe, proghe,', 'Piove, piove,']] },
  { id: 'dazzenos-abba', kind: 'canto', title: 'Dazzenòs abba, Sennore', when: 'Nelle siccità, per le vie', page: 45, versi: [['Dazzenòs abba, Sennore,', 'Dateci acqua, Signore,']] },
  { id: 'coro-anninno', kind: 'ninna-nanna', title: 'Coro, anninnò, anninnò', when: '', page: 45, versi: [['Coro, anninnò, anninnò,', 'Cuore, ninna-nanna,']] },
];
const FONTE = { author: 'Grazia Deledda', work: 'Tradizioni popolari di Nuoro in Sardegna', publisher: 'Forzani', year: 1894, copy: null, license: 'pubblico dominio' };
const nuorese = LINGUE.nuorese;

const autoreRiga = (a: AutoreDati) => ({ id: a.id, name: a.name, place: a.place, born: a.born, died: a.died, bornApprox: !!a.bornApprox });
export const riassuntoPoesia = (p: Poesia) => ({
  id: p.id, kind: 'poesia', title: p.title, language: LINGUE[p.lingua], place: AUTORI[p.autore - 1].place, topics: p.temi.map((k) => ({ key: k, label: TEMI[k] })),
  firstVerse: { text: p.versi[0][0], translation: p.versi[0][1] }, author: autoreRiga(AUTORI[p.autore - 1]), source: { label: p.fonte },
  insertedBy: p.contributo ? { name: p.contributo.name, relation: p.contributo.relation } : null,
});
const riassuntoFil = (f: Fil) => ({
  id: f.id, kind: f.kind, title: f.title, language: nuorese, place: 'Nuoro', topics: [], firstVerse: { text: f.versi[0][0], translation: f.versi[0][1] },
  source: { label: `Deledda, 1894, pagina ${f.page}` },
});
export const FIGURE = [
  { name: 'Bobboi', summary: 'Un mostro nero dalla voce terribile: rapiva e divorava i bambini cattivi.', looks: 'Un mostro nero, con una voce terribile.', threatens: 'I bambini cattivi: li rapiva e li mangiava.',
    quote: { text: 'Il primo mostro che si fa temere ai bambini, è il « Bobboi », specie di mostro nero, dalla voce terribile.', page: '89', imageUrl: PAG(1055765) }, words: [{ word: 'boche', language: 'nuorese', unitId: 'u-boche' }] },
  { name: 'Ziu Orcu', summary: "L'orco, simile a un orso.", looks: "L'orco. Aveva più o meno la fama di un orso.", threatens: 'I ragazzi cattivi.',
    quote: { text: "Poi viene « ziu Orcu » (l'Orco).", page: '89', imageUrl: PAG(1055765) }, words: [{ word: 'orso', language: 'nuorese' }] },
  { name: 'Maria Menàcra', summary: "Di lei non si sapeva nemmeno com'era fatta.", words: [] },
];
const curiosita = { id: 'gli-spauracchi', kind: 'curiosita', title: 'Gli spauracchi dei bambini', language: nuorese, place: 'Nuoro', topics: [], source: { label: 'Deledda, 1894, pagine 89 e 90' }, firstVerse: null };

const sezioni = () => ({ filastrocche: FILASTROCCHE.length, indovinelli: 3, poesie: POESIE.length, curiosita: 1 });
const panoramica = () => ({
  featured: { id: 'su-candelarju', kind: 'filastrocca', title: 'Su candelarju', language: nuorese, place: 'Nuoro', when: '31 dicembre', preview: "L'ultimo giorno dell'anno i bambini bussavano alle porte.", verses: ['A nollu dazes su candelarju?', 'chi siat bonu e siat mannu,'], moreVerses: true, inPeriod: true },
  riddles: [{ id: 'indovinelli', title: 'Indovinelli', language: nuorese, place: 'Nuoro', source: { ...FONTE, page: '64', pageImage: PAG(1055739) },
    riddles: [{ question: 'Falo ridende, anzio pranghende.', italian: 'Scendo ridendo, salgo piangendo.', answer: 'Su puale', answerItalian: 'La secchia' },
      { question: 'Est birde e no est erba.', italian: 'È verde e non è erba.', answer: 'Sa sindria', answerItalian: 'Il cocomero' }] }],
  curiosities: [{ id: curiosita.id, title: curiosita.title, preview: 'Maria Pettèna, la madre dei venti e gli altri.', language: nuorese, place: 'Nuoro' }],
  sections: sezioni(),
  teasers: { filastrocche: FILASTROCCHE.slice(1, 3).map(riassuntoFil), poesie: POESIE.slice(0, 2).map(riassuntoPoesia) },
});

const piega = (s: string) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
type Filtro = { language: string; place: string; topic: string; q: string; kind: string };
const filtra = (righe: Riga[], f: Filtro, salta: keyof Filtro | '' = '') => righe.filter((r) =>
  (salta === 'language' || !f.language || r.language === f.language) && (salta === 'place' || !f.place || r.place === f.place)
  && (salta === 'topic' || !f.topic || r.topics.includes(f.topic)) && (!f.kind || r.kind === f.kind)
  && (!f.q || piega(r.testo).includes(piega(f.q))));
type Riga = { language: string; place: string; topics: string[]; kind: string; testo: string; fuori: unknown };

const conta = <T,>(valori: T[]) => { const m = new Map<T, number>(); valori.forEach((v) => m.set(v, (m.get(v) ?? 0) + 1)); return m; };
function faccette(tutte: Riga[], f: Filtro, conTemi: boolean) {
  const lingue = conta(filtra(tutte, f, 'language').map((r) => r.language));
  const paesi = conta(filtra(tutte, f, 'place').map((r) => r.place));
  const temi = conta(filtra(tutte, f, 'topic').flatMap((r) => r.topics));
  return {
    languages: [...lingue].map(([code, count]) => ({ code, name: LINGUE[code].name, count })),
    places: [...paesi].sort((a, b) => a[0].localeCompare(b[0], 'it')).map(([name, count]) => ({ name, count })),
    ...(conTemi ? { topics: Object.keys(TEMI).filter((k) => temi.has(k)).map((key) => ({ key, label: TEMI[key], count: temi.get(key)! })) } : {}),
  };
}

export type OpzioniFinte = { vuoto?: boolean; errore?: boolean };
export type Richiesta = { path: string; query: URLSearchParams };

/** Installa il server finto sul contesto della pagina. Restituisce l'elenco delle richieste fatte (per le asserzioni sull'indirizzo e sui parametri). */
export async function installaCulturaFinta(page: Page, opz: OpzioniFinte = {}): Promise<Richiesta[]> {
  const viste: Richiesta[] = [];
  await page.route('**/api/v1/culture**', (route: Route) => {
    const u = new URL(route.request().url());
    const path = u.pathname.replace('/api/v1/culture', '') || '/';
    viste.push({ path, query: u.searchParams });
    const json = (corpo: unknown, status = 200) => route.fulfill({ status, json: corpo });
    if (opz.errore) return json({ error: 'x' }, 503);
    const q = u.searchParams;
    const off = Number(q.get('offset') ?? 0);
    const lim = Math.min(Number(q.get('limit') ?? 20), 50);
    const f: Filtro = { language: q.get('language') ?? '', place: q.get('place') ?? '', topic: q.get('topic') ?? '', q: q.get('q') ?? '', kind: q.get('kind') ?? '' };
    if (f.q.length > 60) return json({ error: 'q_too_long' }, 400);

    if (path === '/') {
      if (opz.vuoto) return json({ featured: null, riddles: [], curiosities: [], sections: { filastrocche: 0, indovinelli: 0, poesie: 0, curiosita: 0 }, teasers: {} });
      return json(panoramica());
    }
    if (path === '/items') {
      const sez = q.get('section');
      if (sez === 'poesie') {
        const tutte: Riga[] = opz.vuoto ? [] : POESIE.map((p) => ({ language: p.lingua, place: AUTORI[p.autore - 1].place, topics: p.temi, kind: 'poesia', testo: `${p.title} ${p.versi.flat().join(' ')} ${AUTORI[p.autore - 1].name}`, fuori: riassuntoPoesia(p) }));
        const ok = filtra(tutte, f);
        return json({ total: ok.length, items: ok.slice(off, off + lim).map((r) => r.fuori), facets: faccette(tutte, f, true) });
      }
      if (sez === 'filastrocche') {
        const tutte: Riga[] = opz.vuoto ? [] : FILASTROCCHE.map((x) => ({ language: 'nuorese', place: 'Nuoro', topics: [], kind: x.kind, testo: `${x.title} ${x.versi.flat().join(' ')}`, fuori: riassuntoFil(x) }));
        const ok = filtra(tutte, f);
        return json({ total: ok.length, items: ok.slice(off, off + lim).map((r) => r.fuori), facets: faccette(tutte, f, false) });
      }
      if (sez === 'curiosita') return json({ total: opz.vuoto ? 0 : 1, items: opz.vuoto ? [] : [curiosita], facets: {} });
      return json({ error: 'section' }, 400);
    }
    if (path === '/authors') {
      const righe: (Riga & { a: AutoreDati })[] = opz.vuoto ? [] : AUTORI.map((a) => ({
        a, language: POESIE.find((p) => p.autore === AUTORI.indexOf(a) + 1)!.lingua, place: a.place, topics: [], kind: '', testo: a.name, fuori: null }));
      const ok = filtra(righe, f).sort((x, y) => x.a.name.localeCompare(y.a.name, 'it') || x.a.place.localeCompare(y.a.place, 'it'));
      return json({
        total: ok.length, facets: faccette(righe, f, false),
        authors: ok.slice(off, off + lim).map(({ a }) => {
          const sue = POESIE.filter((p) => p.autore === AUTORI.indexOf(a) + 1);
          return { id: a.id, name: a.name, place: a.place, born: a.born, bornApprox: false, died: a.died, languages: [...new Set(sue.map((p) => p.lingua))].map((l) => LINGUE[l]), poemCount: sue.length };
        }),
      });
    }
    const autore = /^\/authors\/(.+)$/.exec(path);
    if (autore) {
      const i = AUTORI.findIndex((a) => a.id === autore[1]);
      if (i < 0 || opz.vuoto) return json({ error: 'not_found' }, 404);
      const a = AUTORI[i];
      const sue = POESIE.filter((p) => p.autore === i + 1);
      return json({
        ...autoreRiga(a), bio: a.bio, bioBy: a.bioBy, languages: [...new Set(sue.map((p) => p.lingua))].map((l) => LINGUE[l]), poems: sue.map(riassuntoPoesia),
        homonyms: AUTORI.filter((o) => o.name === a.name && o.id !== a.id).map(autoreRiga),
      });
    }
    const id = path.slice(1);
    const poesia = POESIE.find((p) => p.id === id);
    if (poesia && !opz.vuoto) {
      const a = AUTORI[poesia.autore - 1];
      return json({
        id: poesia.id, kind: 'poesia', title: poesia.title, language: LINGUE[poesia.lingua], place: a.place, when: null, intro: null, note: null,
        topics: poesia.temi.map((k) => ({ key: k, label: TEMI[k] })), author: { ...autoreRiga(a), bio: a.bio, bioBy: a.bioBy },
        verses: poesia.versi.map(([text, translation]) => ({ text, translation })), alternative: [], words: [], figures: [], riddles: [],
        insertedBy: poesia.contributo ? { name: poesia.contributo.name, relation: poesia.contributo.relation } : null,
        origin: poesia.contributo?.origin ?? null, rights: poesia.contributo?.rights ?? null,
        source: poesia.contributo ? { ...FONTE, author: 'Contributo', work: '', year: 2026, page: '', pageImage: '', license: 'CC BY-SA 4.0' }
          : { ...FONTE, author: a.name, work: poesia.fonte, year: 2000, page: '', pageImage: 'https://esempio.invalid/', license: 'CC BY-SA 4.0' },
      });
    }
    const fil = FILASTROCCHE.find((x) => x.id === id);
    if (fil && !opz.vuoto) {
      return json({
        id: fil.id, kind: fil.kind, title: fil.title, language: nuorese, place: 'Nuoro', when: fil.when || null, intro: null, note: null, topics: [],
        verses: fil.versi.map(([text, translation]) => ({ text, translation })), alternative: [], words: [], figures: [], riddles: [], source: { ...FONTE, page: String(fil.page), pageImage: PAG(1055766) },
      });
    }
    if (id === curiosita.id && !opz.vuoto) {
      return json({
        id, kind: 'curiosita', title: curiosita.title, language: nuorese, place: 'Nuoro', when: null, topics: [], note: null,
        intro: "A Nuoro, alla fine dell'Ottocento, ogni pericolo aveva il suo mostro. Li raccontò Grazia Deledda.",
        verses: [], alternative: [], words: [], riddles: [], figures: FIGURE, source: { ...FONTE, page: '89-90', pageImage: PAG(1055765) },
      });
    }
    return json({ error: 'not_found' }, 404);
  });
  return viste;
}
