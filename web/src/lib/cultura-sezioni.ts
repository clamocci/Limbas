// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura»: le quattro sezioni, i filtri nell'indirizzo, la query verso il server e piccole regole di testo.
// Solo funzioni pure (niente DOM, niente importazioni): le prova `node --test` in web/test/cultura-sezioni.test.mjs.
// Contratto: docs/Da fare/2026-12-10-cultura/contratto-sezioni.md.

export type ChiaveSezione = 'filastrocche' | 'indovinelli' | 'poesie' | 'curiosita';
export type Sezione = { chiave: ChiaveSezione; nome: string; descrizione: string; href: string; icona: string };

export const SEZIONI: Sezione[] = [
  { chiave: 'filastrocche', nome: 'Filastrocche', descrizione: 'Con i canti e le ninne nanne.', href: '/cultura/filastrocche/', icona: '<path d="M9 18V5l11-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="17" cy="16" r="3"/>' },
  { chiave: 'indovinelli', nome: 'Indovinelli', descrizione: 'Leggi la domanda, poi scopri la risposta.', href: '/cultura/indovinelli/', icona: '<circle cx="12" cy="12" r="9"/><path d="M9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.7.3-1 .9-1 1.7"/><path d="M12 17h.01"/>' },
  { chiave: 'poesie', nome: 'Poesie', descrizione: 'Di ieri e di oggi, di poeti di paese e di famiglia.', href: '/cultura/poesie/', icona: '<path d="M20 4c-6 0-12 4-14 13l-2 3"/><path d="M8 13c3 0 6-1 8-4"/>' },
  { chiave: 'curiosita', nome: 'Curiosità', descrizione: 'Storie brevi su usanze e parole.', href: '/cultura/curiosita/', icona: '<path d="M9 18h6M10 21h4"/><path d="M12 3a6 6 0 0 0-3.5 10.9c.6.5 1 1.2 1 2.1h5c0-.9.4-1.6 1-2.1A6 6 0 0 0 12 3z"/>' },
];

/** Un punto solo per gli inviti a contribuire («Aggiungi il tuo», «Aggiungi una poesia»…): la frase, l'etichetta e la pagina del modulo. */
export type Invito = { testo: string; etichetta: string; href: string };
export const INDIRIZZO_AGGIUNGI = '/cultura/aggiungi/';
export const INVITI: Record<string, Invito> = {
  filastrocche: { testo: 'Da te si cantava una filastrocca, un canto o una ninna nanna? Scrivila come la dicevano a casa tua.', etichetta: '+ Aggiungi la tua', href: `${INDIRIZZO_AGGIUNGI}filastrocca/` },
  indovinelli: { testo: 'Conosci un indovinello che si faceva a casa tua?', etichetta: '+ Aggiungi un indovinello', href: `${INDIRIZZO_AGGIUNGI}indovinello/` },
  poesie: { testo: 'Hai una poesia, tua o di una persona della tua famiglia? Aggiungila con il nome di chi l\'ha scritta: resta sua, e qui la leggono tutti.', etichetta: '+ Aggiungi una poesia', href: `${INDIRIZZO_AGGIUNGI}poesia/` },
  autori: { testo: 'Manca un autore? Si aggiunge inserendo una sua poesia.', etichetta: '+ Aggiungi una poesia', href: `${INDIRIZZO_AGGIUNGI}poesia/` },
  ingresso: { testo: 'Ricordi un canto, una filastrocca o un indovinello di famiglia? O hai una poesia, tua o di famiglia?', etichetta: '+ Aggiungi il tuo', href: INDIRIZZO_AGGIUNGI },
};
/** L'invito da mostrare; chiave sconosciuta = niente. */
export function invitoDi(chiave: string): Invito | { testo: ''; etichetta: null; href: null } {
  return INVITI[chiave] ?? { testo: '', etichetta: null, href: null };
}
/** «Aggiungi una poesia di <autore>»: il modulo con l'autore già scelto (`?autore=<id>`). */
export const indirizzoPoesiaDi = (idAutore: string) => `${INDIRIZZO_AGGIUNGI}poesia/?autore=${encodeURIComponent(idAutore)}`;

// ---- tipi del contratto ---------------------------------------------------------------------------
export type LinguaC = { code: string; name: string };
export type TemaC = { key: string; label: string };
export type AutoreRiga = { id: string; name: string; place: string; born: number; died?: number | null; bornApprox?: boolean };
export type ItemSummary = {
  id: string; kind: string; title: string; language: LinguaC; place?: string | null; topics: TemaC[];
  firstVerse?: { text: string; translation?: string | null } | null; author?: AutoreRiga | null;
  insertedBy?: { name: string; relation: string } | null; source: { label: string };
};
export type FaccettaLingua = { code: string; name: string; count: number };
export type FaccettaPaese = { name: string; count: number };
export type FaccettaTema = { key: string; label: string; count: number };
export type Faccette = { languages?: FaccettaLingua[]; places?: FaccettaPaese[]; topics?: FaccettaTema[] };
export type RispostaItems = { total: number; items: ItemSummary[]; facets?: Faccette };
export type AutoreElenco = { id: string; name: string; place: string; born: number; bornApprox?: boolean; died?: number | null; languages: LinguaC[]; poemCount: number };
export type RispostaAutori = { total: number; authors: AutoreElenco[]; facets?: Faccette };
export type AutorePagina = {
  id: string; name: string; place: string; born: number; bornApprox?: boolean; died?: number | null; bio?: string | null; bioBy?: string | null;
  languages: LinguaC[]; poems: ItemSummary[]; homonyms: { id: string; name: string; place: string; born: number; died?: number | null }[];
};

// ---- filtri nell'indirizzo -------------------------------------------------------------------------
export type Filtri = { q: string; lingua: string; paese: string; argomento: string; tipo: string };
export const FILTRI_VUOTI: Filtri = { q: '', lingua: '', paese: '', argomento: '', tipo: '' };
export const Q_MAX = 60;
export const PASSO = 20;
export const TIPI_FILASTROCCA = ['filastrocca', 'canto', 'ninna-nanna'] as const;

/** Legge `?lingua=&paese=&argomento=&q=&tipo=`: valori troppo lunghi o fuori elenco si scartano, mai si fidano. */
export function leggiFiltri(search: string, tipiAmmessi: readonly string[] = []): Filtri {
  const p = new URLSearchParams(search);
  const corto = (k: string, max: number) => (p.get(k) ?? '').trim().slice(0, max);
  const tipo = p.get('tipo') ?? '';
  return {
    q: corto('q', Q_MAX),
    lingua: /^[a-z0-9-]{1,20}$/.test(p.get('lingua') ?? '') ? p.get('lingua')! : '',
    paese: corto('paese', 120),
    argomento: /^[a-z0-9-]{1,40}$/.test(p.get('argomento') ?? '') ? p.get('argomento')! : '',
    tipo: tipiAmmessi.includes(tipo) ? tipo : '',
  };
}

/** `?lingua=…` per la barra degli indirizzi: solo i filtri che hanno un valore, sempre nello stesso ordine. */
export function indirizzoFiltri(percorso: string, f: Partial<Filtri>): string {
  const p = new URLSearchParams();
  for (const k of ['tipo', 'q', 'lingua', 'paese', 'argomento'] as const) if (f[k]) p.set(k, f[k]!);
  const s = p.toString();
  return s ? `${percorso}?${s}` : percorso;
}

/** La richiesta a `GET /v1/culture/items`: `section` sempre, `kind` solo per le filastrocche. */
export function queryElenco(section: ChiaveSezione, f: Filtri, offset = 0, limit = PASSO): string {
  const p = new URLSearchParams({ section });
  if (section === 'filastrocche' && f.tipo) p.set('kind', f.tipo);
  if (f.lingua) p.set('language', f.lingua);
  if (f.paese) p.set('place', f.paese);
  if (f.argomento) p.set('topic', f.argomento);
  if (f.q) p.set('q', f.q.slice(0, Q_MAX));
  if (offset) p.set('offset', String(offset));
  p.set('limit', String(limit));
  return `/v1/culture/items?${p}`;
}

/** La richiesta a `GET /v1/culture/authors` (niente argomento: gli autori non ne hanno). */
export function queryAutori(f: Filtri, offset = 0, limit = PASSO): string {
  const p = new URLSearchParams();
  if (f.lingua) p.set('language', f.lingua);
  if (f.paese) p.set('place', f.paese);
  if (f.q) p.set('q', f.q.slice(0, Q_MAX));
  if (offset) p.set('offset', String(offset));
  p.set('limit', String(limit));
  return `/v1/culture/authors?${p}`;
}

export const ciSonoFiltri = (f: Filtri, conTipo = false) => !!(f.q || f.lingua || f.paese || f.argomento || (conTipo && f.tipo));

/** Un menu con un solo valore non serve (salvo che quel valore sia già scelto: allora deve poter essere tolto). */
export const menuUtile = (valori: number, scelto: string) => valori > 1 || (valori === 1 && !!scelto) || (valori === 0 && !!scelto);

// ---- testi -----------------------------------------------------------------------------------------
/** «1921–1998», «nato nel 1938», «nato circa nel 1938», «circa 1921–1998». */
export function anni(nato: number, morto?: number | null, circa = false): string {
  if (morto) return `${circa ? 'circa ' : ''}${nato}–${morto}`;
  return circa ? `nato circa nel ${nato}` : `nato nel ${nato}`;
}

export const conto = (n: number, uno: string, molti: string) => `${n} ${n === 1 ? uno : molti}`;

/** «Nuoro · Deledda, 1894, pagina 44»: il paese, se c'è, e la fonte. */
export const dovePiuFonte = (place: string | null | undefined, fonte: string) => [place, fonte].filter(Boolean).join(' · ');

/** I passi citati tengono la grafia della fonte; si impedisce solo che le virgolette a sergente restino sole a fine riga. */
export const conSpaziInsecabili = (t: string) => t.replace(/« /g, '« ').replace(/ »/g, ' »').replace(/ ([!?;:])/g, ' $1');

export const cognomeDi = (nome: string) => nome.trim().split(/\s+/).pop() ?? nome;
/** «pagina 90», «pagine 56 e 58»; il nome di una pagina web («Nanneddu meu») sta fra virgolette, senza «pagina». */
export const paginaDi = (p: string) => (/^\d+\s*-\s*\d+$/.test(p) ? `pagine ${p.split('-').map((x) => x.trim()).join(' e ')}` : /^\d/.test(p) ? `pagina ${p}` : `«${p}»`);
/** «Deledda, 1894, pagina 89». */
export const citaBreve = (autore: string, anno: number, pagina: string) => `${cognomeDi(autore)}, ${anno}, ${paginaDi(pagina)}`;

export const FONTE_TACE = 'La fonte non lo dice.';

/** Un id di autore del server (guid). */
export const idAutoreValido = (id: string | null | undefined): id is string => !!id && /^[0-9a-f]{8}-?([0-9a-f]{4}-?){3}[0-9a-f]{12}$/i.test(id);
export const indirizzoAutore = (id: string) => `/cultura/autore/?id=${encodeURIComponent(id)}`;
/** Un indirizzo che esce dal sito: solo http e https. */
export const indirizzoEsternoValido = (u: string | null | undefined): u is string => !!u && /^https?:\/\//i.test(u);

// ---- GET /v1/culture: i conteggi e gli assaggi -------------------------------------------------------
export type Assaggi = { conti: Record<ChiaveSezione, number>; assaggi: Partial<Record<ChiaveSezione, ItemSummary[]>> };
const numero = (v: unknown): number | null => (typeof v === 'number' && Number.isFinite(v) ? v : null);

/** `sections` può portare un numero per sezione o un oggetto `{count|total, teasers}`; `teasers` può stare anche accanto, per sezione.
 *  Una forma che non si capisce vale zero e nessun assaggio: la pagina sceglie allora un'altra strada, mai un dato inventato. */
export function leggiSezioni(raw: unknown): Assaggi {
  const r = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;
  const sez = (r.sections && typeof r.sections === 'object' ? r.sections : {}) as Record<string, unknown>;
  const ass = (r.teasers && typeof r.teasers === 'object' ? r.teasers : {}) as Record<string, unknown>;
  const conti = {} as Record<ChiaveSezione, number>;
  const assaggi: Assaggi['assaggi'] = {};
  for (const { chiave } of SEZIONI) {
    const v = sez[chiave];
    let n = numero(v);
    let t: unknown = ass[chiave];
    if (n === null && v && typeof v === 'object') {
      const o = v as Record<string, unknown>;
      n = numero(o.count) ?? numero(o.total);
      t ??= o.teasers;
    }
    conti[chiave] = n ?? 0;
    if (Array.isArray(t)) assaggi[chiave] = (t as ItemSummary[]).slice(0, 2);
  }
  return { conti, assaggi };
}
