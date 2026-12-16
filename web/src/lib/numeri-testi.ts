// SPDX-License-Identifier: AGPL-3.0-or-later
// Le frasi e i raggruppamenti della scheda «Numeri»: ogni titolo, sottotitolo e colonna del grafico nasce qui da un numero, senza DOM.
// Così le regole («Metà delle pagine…», «Quasi 4 su 10…») si provano con i test. Mockup: docs/Da fare/2026-12-12-metriche/mockup-v2/b3.html.
import { durata, giornoCorto, meseLungo, etichetteMesi, num, type Periodo } from './numeri-formati.ts';
import type { Archivio, Consultazione, Metriche, Ricerche, Tecnica, Visite } from './numeri-dati.ts';

/** Un pezzo di frase: testo semplice, o in verde (`su`) o in ocra (`giu`) per ciò che cresce o cala. */
export type Parte = string | { su: string } | { giu: string };

const GIORNO_MS = 86_400_000;
const giornoUtc = (ymd: string) => { const [y, m, d] = ymd.split('-').map(Number); return Date.UTC(y!, m! - 1, d); };
export const comeYmd = (ms: number) => new Date(ms).toISOString().slice(0, 10);
export const aggiungiGiorni = (ymd: string, n: number) => comeYmd(giornoUtc(ymd) + n * GIORNO_MS);
const WEEKDAY = new Intl.DateTimeFormat('it-IT', { weekday: 'long', timeZone: 'UTC' });
/** «14 dicembre». */
export const giornoLungo = (ymd: string) => `${Number(ymd.split('-')[2])} ${meseLungo(ymd.slice(0, 7))}`;
/** «giovedì 3 dicembre». */
export const giornoConSettimana = (ymd: string) => `${WEEKDAY.format(new Date(giornoUtc(ymd)))} ${giornoLungo(ymd)}`;
/** «oggi, 14 dicembre» se è oggi, altrimenti «14 dicembre». */
export const estremoDestro = (ymd: string, oggi: string) => (ymd === oggi ? `oggi, ${giornoLungo(ymd)}` : giornoLungo(ymd));

export const NOME_PERIODO: Record<Periodo, string> = { '7g': '7 giorni', '30g': '30 giorni', '12m': '12 mesi' };
const pl = (n: number, uno: string, tanti: string) => `${num(n)} ${n === 1 ? uno : tanti}`;

/** «Metà», «Quasi tutte», «Un quarto» o «37 su 100»: come si dice una quota. `femminile`: «tutte» o «tutti». */
export function proporzione(quota: number, femminile = true): string {
  const q = Math.round(quota);
  if (quota >= 90) return femminile ? 'Quasi tutte' : 'Quasi tutti';
  if (quota >= 47 && quota <= 53) return 'Metà';
  if (quota >= 23 && quota <= 27) return 'Un quarto';
  if (quota >= 31 && quota <= 35) return 'Un terzo';
  return `${q} su 100`;
}
/** «Quasi 4 su 10» (o «Più di 4 su 10» se la quota è poco oltre). */
export function suDieci(quota: number): string {
  const n = Math.round(quota / 10);
  return n * 10 >= quota ? `Quasi ${n} su 10` : `Più di ${n} su 10`;
}

// ---- 1. persone ---------------------------------------------------------------------------------------------------------
export function personeAlGiorno(v: Visite, p: Periodo): { grande: string; etichetta: string; sotto: Parte[] } {
  const media = Math.round(v.visitorsPerDay.average);
  const prima = v.visitorsPerDay.previousAverage;
  const sotto: Parte[] = [];
  if (prima > 0) {
    const pct = Math.round(((media - prima) / prima) * 100);
    sotto.push(`Nei ${NOME_PERIODO[p]} prima erano ${num(prima)}: `);
    sotto.push(pct >= 1 ? { su: `${num(pct)} su 100 in più` } : pct <= -1 ? { giu: `${num(-pct)} su 100 in meno` } : 'più o meno lo stesso numero');
    sotto.push('. ');
  }
  if (v.visitorsPerDay.maxDay) sotto.push(`Il giorno con più persone è stato ${giornoConSettimana(v.visitorsPerDay.maxDay)}: ${num(v.visitorsPerDay.max)}.`);
  return { grande: num(media), etichetta: 'al giorno, in media', sotto };
}

/** Il contatore fisso: le persone e le visite di oggi, fin qui. */
export function personeOggi(v: Visite, oggi: string): { persone: string; visite: string } {
  const d = v.daily.find((x) => x.day === oggi);
  return { persone: num(d?.visitors ?? 0), visite: pl(d?.visits ?? 0, 'visita', 'visite') };
}

/** Quanti giorni mancano al grafico («fra sette giorni»). */
const FRA = ['', 'domani', 'fra due giorni', 'fra tre giorni', 'fra quattro giorni', 'fra cinque giorni', 'fra sei giorni', 'fra sette giorni'];
/** I primi giorni: la media del periodo conta solo i giorni finiti; senza nemmeno uno non c'è un numero da dire. */
export function primiGiorniPersone(v: Visite, oggi: string, minVisitatori: number): { media: string; etichetta: string; sotto: string; da: string; avvio: string } {
  const dal = v.countingSince;
  const contati = dal === null ? 0 : Math.round((giornoUtc(oggi) - giornoUtc(dal)) / GIORNO_MS) + 1;
  const finiti = Math.max(0, contati - 1);
  const max = v.visitorsPerDay.maxDay ? ` Il giorno con più persone è stato ${giornoConSettimana(v.visitorsPerDay.maxDay)}: ${num(v.visitorsPerDay.max)}.` : '';
  const sotto = dal === null ? 'Il conteggio delle visite non è ancora cominciato.'
    : finiti === 0 ? `Contiamo le visite da stamattina, ${giornoLungo(oggi)}.`
    : `Contiamo le visite da ${giornoConSettimana(dal)}: la media conta ${finiti === 1 ? 'il giorno finito' : `i ${num(finiti)} giorni finiti`}, oggi no.${max}`;
  const mancano = Math.max(1, 7 - contati);
  const quando = contati <= 1 ? 'domani il confronto con il giorno prima, fra sette giorni il grafico' : `il grafico ${FRA[Math.min(mancano, 7)]}`;
  return {
    media: finiti === 0 ? '—' : num(Math.round(v.visitorsPerDay.average)),
    etichetta: dal === null ? 'al giorno' : finiti === 0 ? 'al giorno, da domani' : 'al giorno, in media',
    sotto,
    da: `i numeri delle visite crescono da soli: ${quando}; cosa guardano e cosa cercano compaiono appena ci sono (le parole cercate quando le cercano almeno ${minVisitatori} persone).`,
    avvio: 'quando condividi Limbas aggiungi ?da=whatsapp o ?da=volantino al link, così qui vedi quante persone arrivano da lì.',
  };
}

// ---- 2. cosa guardano ---------------------------------------------------------------------------------------------------------
export const SEZIONI_SITO: Record<string, { nome: string; colore: string; soprattutto: string; sono: string }> = {
  parole: { nome: 'Parole', colore: '#A9522C', soprattutto: 'le parole', sono: 'parole' },
  frasi: { nome: 'Frasi e proverbi', colore: '#8A6520', soprattutto: 'frasi e proverbi', sono: 'frasi e proverbi' },
  atlante: { nome: 'Atlante', colore: '#2E6B66', soprattutto: "l'Atlante", sono: "dell'Atlante" },
  cultura: { nome: 'Cultura', colore: '#6E7331', soprattutto: 'la Cultura', sono: 'di Cultura' },
};
export function guardano(c: Consultazione): { titolo: string; sotto: string } {
  const prima = [...c.sections].sort((a, b) => b.count - a.count)[0];
  const s = prima ? SEZIONI_SITO[prima.section] : undefined;
  if (!prima || !s) return { titolo: 'Un po\' di tutto', sotto: 'Qui sotto, per ogni tipo, le tre più aperte.' };
  return { titolo: `Soprattutto ${s.soprattutto}`, sotto: `${proporzione(prima.share)} delle pagine viste sono ${s.sono}. Qui sotto, per ogni tipo, le tre più aperte.` };
}

// ---- 3. ricerche ---------------------------------------------------------------------------------------------------------------
export function cercano(r: Ricerche, giorniInizio: string | null): { titolo: string; sotto: string; nota: string; trovate: [string, string][] } {
  const totale = r.found + r.notFound;
  const su100 = totale ? Math.round((r.notFound / totale) * 100) : 0;
  const titolo = r.notFound === 0 ? 'Tutte le ricerche trovano qualcosa' : su100 === 0 ? 'Quasi tutte le ricerche trovano qualcosa' : `${su100} ricerche su 100 non trovano niente`;
  const sotto = `${num(totale)} ricerche in tutto, ${num(r.found)} trovano qualcosa.${r.notFoundTerms.length ? ' Le parole che mancano sono il primo lavoro da fare.' : ''}`;

  // La quota senza risultato nella prima e nell'ultima settimana (solo con almeno due settimane di ricerche).
  const g = r.daily;
  const quota = (righe: Ricerche['daily']) => { const t = righe.reduce((s, d) => s + d.searches, 0); return t > 0 ? Math.round((righe.reduce((s, d) => s + d.notFound, 0) / t) * 100) : null; };
  const attive = giorniInizio ? g.filter((d) => d.day >= giorniInizio) : g;
  let nota = 'Ricerche al giorno. La parte in terra sono quelle senza risultato';
  if (attive.length >= 14) {
    const a = quota(attive.slice(0, 7)), b = quota(attive.slice(-7));
    if (a !== null && b !== null) nota += `: erano ${a} su 100 ${quandoInizio(attive[0]!.day)}, oggi ${b}`;
  }
  nota += '.';

  // Come si trovano: in italiano, in una lingua o in più.
  const found = r.byMatched.reduce((s, m) => s + m.count, 0);
  const quote = (n: number) => `${found ? Math.round((n / found) * 100) : 0}%`;
  const it = r.byMatched.find((m) => m.matched === 'italiano')?.count ?? 0;
  const piu = r.byMatched.find((m) => m.matched === 'piu')?.count ?? 0;
  return { titolo, sotto, nota, trovate: [[quote(it), 'trovate in italiano'], [quote(found - it - piu), 'trovate in una lingua di Sardegna'], [quote(piu), 'in più lingue']] };
}
/** «all'inizio di novembre», «a metà novembre», «alla fine di novembre». */
function quandoInizio(ymd: string): string {
  const d = Number(ymd.split('-')[2]);
  const mese = meseLungo(ymd.slice(0, 7));
  return d <= 10 ? `all'inizio di ${mese}` : d <= 20 ? `a metà ${mese}` : `alla fine di ${mese}`;
}

// ---- 4. archivio ---------------------------------------------------------------------------------------------------------------
export const RIGHE_ARCHIVIO: Record<string, { nome: string; sotto?: string }> = {
  words: { nome: 'Parole italiane', sotto: "le voci dell'archivio" },
  forms: { nome: 'Forme nelle sette lingue', sotto: 'le traduzioni delle parole' },
  voices: { nome: 'Voci registrate', sotto: 'chi pronuncia una forma' },
  sayings: { nome: 'Proverbi e modi di dire', sotto: 'con le loro forme' },
  phrases: { nome: 'Frasi di tutti i giorni', sotto: 'forme nelle lingue' },
  course: { nome: 'Schede del corso' },
  poems: { nome: 'Poesie' },
  rhymes: { nome: 'Filastrocche, canti, ninne nanne' },
  riddles: { nome: 'Indovinelli' },
  curiosities: { nome: 'Curiosità' },
  authors: { nome: 'Autori' },
  readings: { nome: 'Letture di Cultura', sotto: 'poesie e filastrocche lette a voce' },
};
export const periodoDi = (p: Periodo) => `in ${NOME_PERIODO[p]}`;
export function archivioTesti(a: Archivio, p: Periodo): { titolo: string; sotto: string } {
  const nuove = (t: string) => a.rows.find((r) => r.type === t)?.new ?? 0;
  const cultura = nuove('poems') + nuove('rhymes') + nuove('riddles') + nuove('curiosities');
  const forme = nuove('forms');
  const titolo = a.newTotal === 0 ? `Niente di nuovo ${periodoDi(p)}` : `${pl(a.newTotal, 'cosa nuova', 'cose nuove')} ${periodoDi(p)}`;
  let dettaglio = '';
  if (cultura > 0 && forme > 0) dettaglio = ` La Cultura è cresciuta di ${pl(cultura, 'pezzo', 'pezzi')}, le forme nelle lingue di ${num(forme)}.`;
  else if (cultura > 0) dettaglio = ` La Cultura è cresciuta di ${pl(cultura, 'pezzo', 'pezzi')}.`;
  else if (forme > 0) dettaglio = ` Le forme nelle lingue sono cresciute di ${num(forme)}.`;
  return { titolo, sotto: `Contano quelle approvate nel periodo, non i caricamenti dalle fonti.${dettaglio}` };
}

/** Le lingue note vengono nell'ordine dell'elenco del mockup (non per numero); quelle che i dati portano e qui non sono scritte vanno in fondo, per nome. Solo un ordine: l'elenco viene dai dati. */
export const ORDINE_LINGUE = ['sdc', 'src', 'sro', 'sdn', 'nuorese', 'algherese', 'tabarchino'];
export const ordineLingua = (code: string): number => { const i = ORDINE_LINGUE.indexOf(code); return i < 0 ? ORDINE_LINGUE.length : i; };
/** I codici delle lingue che i dati portano (senza doppioni), nell'ordine di `ordineLingua`. */
export function lingueDaiDati(...gruppi: ({ code: string; name?: string }[] | null | undefined)[]): { code: string; name: string | null }[] {
  const viste = new Map<string, string | null>();
  for (const g of gruppi) for (const l of g ?? []) if (!viste.has(l.code) || (viste.get(l.code) === null && l.name)) viste.set(l.code, l.name ?? null);
  return [...viste].map(([code, name]) => ({ code, name })).sort((a, b) => ordineLingua(a.code) - ordineLingua(b.code) || (a.name ?? a.code).localeCompare(b.name ?? b.code, 'it'));
}
export const curatori = (n: number) => (n === 0 ? 'nessun curatore' : n === 1 ? '1 curatore' : `${n} curatori`);

// ---- 5. contributi -------------------------------------------------------------------------------------------------------------
export function contributiTesti(inviati: number, approvati: number, aperti: number | null, mediana: number | null, contaDa: string | null, oggi: string): { titolo: string; sotto: string } {
  const titolo = `${pl(inviati, 'contributo inviato', 'contributi inviati')}, ${approvati} ${approvati === 1 ? 'approvato' : 'approvati'}`;
  const decisa = mediana === null ? '' : `Una proposta di solito si decide in ${durata(mediana)}.`;
  if (aperti === null) {
    const dal = contaDa === null || contaDa === oggi ? 'da oggi' : `dal ${giornoLungo(contaDa)}`;
    return { titolo, sotto: [decisa, `Quanti moduli si aprono lo contiamo ${dal}.`].filter(Boolean).join(' ') };
  }
  const rapporto = inviati > 0 ? Math.max(1, Math.round(aperti / inviati)) : 0;
  const imbuto = inviati > 0 ? `Di ${num(rapporto)} ${rapporto === 1 ? 'modulo aperto' : 'moduli aperti'}, circa 1 arriva fino all'invio.` : 'Nessun modulo è arrivato fino all\'invio.';
  return { titolo, sotto: [imbuto, decisa].filter(Boolean).join(' ') };
}

export type Colonna = { da: string; a: string; etichetta: string; giorni: number; parziale: boolean };
/** Le colonne di un grafico: i giorni per 7 giorni, le settimane (da lunedì) per 30, i mesi per 12 mesi. L'ultima colonna è quella in corso. */
export function colonne(da: string, a: string, p: Periodo): Colonna[] {
  const fuori: Colonna[] = [];
  if (p === '7g') {
    for (let d = da; d <= a; d = aggiungiGiorni(d, 1)) fuori.push({ da: d, a: d, etichetta: giornoCorto(d), giorni: 1, parziale: false });
    return fuori;
  }
  if (p === '12m') {
    let inizio = da;
    while (inizio <= a) {
      const fineMese = comeYmd(Date.UTC(Number(inizio.slice(0, 4)), Number(inizio.slice(5, 7)), 0));
      const fine = fineMese < a ? fineMese : a;
      fuori.push({ da: inizio, a: fine, etichetta: inizio.slice(0, 7), giorni: Math.round((giornoUtc(fine) - giornoUtc(inizio)) / GIORNO_MS) + 1, parziale: inizio.slice(8) !== '01' || fine !== fineMese });
      inizio = aggiungiGiorni(fine, 1);
    }
    const nomi = etichetteMesi(fuori.map((c) => c.etichetta));
    fuori.forEach((c, i) => { c.etichetta = nomi[i]!; });
    return fuori;
  }
  let inizio = da;
  while (inizio <= a) {
    const lunedi = (new Date(giornoUtc(inizio)).getUTCDay() + 6) % 7;     // 0 = lunedì
    const domenica = aggiungiGiorni(inizio, 6 - lunedi);
    const fine = domenica < a ? domenica : a;
    const giorni = Math.round((giornoUtc(fine) - giornoUtc(inizio)) / GIORNO_MS) + 1;
    fuori.push({ da: inizio, a: fine, etichetta: intervalloBreve(inizio, fine), giorni, parziale: giorni < 7 });
    inizio = aggiungiGiorni(fine, 1);
  }
  return fuori;
}
/** «15 nov», «16–22 nov», «30 nov–6 dic». */
function intervalloBreve(da: string, a: string): string {
  if (da === a) return giornoCorto(da);
  const [dd, da2] = [giornoCorto(da).split(' '), giornoCorto(a).split(' ')];
  return dd[1] === da2[1] ? `${dd[0]}–${da2[0]} ${da2[1]}` : `${giornoCorto(da)}–${giornoCorto(a)}`;
}
/** Somma i giorni di ogni colonna. */
export const sommaPerColonna = (cols: Colonna[], giorni: Map<string, number>) => cols.map((c) => { let s = 0; for (let d = c.da; d <= c.a; d = aggiungiGiorni(d, 1)) s += giorni.get(d) ?? 0; return s; });

const UNO_SOLO = ['', 'un giorno solo', 'due giorni soli', 'tre giorni soli', 'quattro giorni soli', 'cinque giorni soli', 'sei giorni soli'];
/** «La prima colonna sono due giorni soli.» — solo per le settimane, che a un capo del periodo possono essere tagliate. */
export function notaColonne(cols: Colonna[], p: Periodo): string {
  if (p !== '30g' || cols.length === 0) return '';
  const parti: string[] = [];
  const prima = cols[0]!, ultima = cols[cols.length - 1]!;
  if (prima.giorni < 7) parti.push(`La prima colonna ${prima.giorni === 1 ? 'è' : 'sono'} ${UNO_SOLO[prima.giorni]}.`);
  if (ultima.giorni < 7 && cols.length > 1) parti.push("L'ultima è la settimana in corso.");
  return parti.join(' ');
}
/** «cresce di una decina a settimana», «cala di 4 a settimana» o «resta più o meno uguale». */
export function andamentoCoda(valori: number[], p: Periodo): string {
  if (valori.length < 2) return '';
  const unita = p === '7g' ? 'al giorno' : p === '12m' ? 'al mese' : 'a settimana';
  const passo = (valori[valori.length - 1]! - valori[0]!) / (valori.length - 1);
  const grande = Math.abs(passo);
  if (grande < 1) return `La linea è la coda: resta più o meno uguale.`;
  const circa = grande >= 8 ? (Math.round(grande / 10) === 1 ? 'una decina' : Math.round(grande / 10) === 2 ? 'una ventina' : num(Math.round(grande / 10) * 10)) : num(Math.round(grande));
  return `La linea è la coda: ${passo > 0 ? 'cresce' : 'cala'} di ${circa} ${unita}.`;
}

/** Il tipo di modulo come lo chiama la pagina. */
export const NOME_MODULO: Record<string, string> = { parole: 'Traduci le parole', parola: 'Aggiungi una parola', detti: 'Proverbi e modi di dire', cultura: 'Cultura', voci: 'Voci' };

/** Le lingue per attesa: le più veloci prima, chi non ha deciso niente in fondo. La più lenta si segna solo se aspetta almeno il doppio della media di tutte.
 *  Con le statistiche per persona spente il tempo di una lingua con un curatore solo non si mostra: sarebbe il ritmo di una persona. */
export function attesaPerLingua(m: Metriche, perPersona = true): { code: string; nome: string; secondi: number | null; curatori: number; lenta: boolean }[] {
  const righe = (m.languages ?? []).map((l) => ({ code: l.code, nome: l.name, secondi: !perPersona && l.curators === 1 ? null : l.medianSeconds, curatori: l.curators, lenta: false }));
  righe.sort((a, b) => (a.secondi === null ? 1 : 0) - (b.secondi === null ? 1 : 0) || (a.secondi ?? 0) - (b.secondi ?? 0) || a.nome.localeCompare(b.nome, 'it'));
  const ultima = [...righe].reverse().find((r) => r.secondi !== null);
  const generale = m.reviewTime.median.value;
  if (ultima && generale !== null && righe.filter((r) => r.secondi !== null).length > 1 && (ultima.secondi ?? 0) >= generale * 2) ultima.lenta = true;
  return righe;
}

/** La riga «In attesa adesso» e le altre della scheda Revisione. */
export function segnalazioni(m: Metriche, breve: boolean): { sotto: string; valore: string } {
  const r = m.reports;
  const nuove = r.opened.value;
  const valore = nuove === 0 ? 'nessuna nuova' : `${num(nuove)} ${nuove === 1 ? 'nuova' : 'nuove'}`;
  const aperte = `${num(r.openNow)} ${r.openNow === 1 ? 'ancora aperta' : 'ancora aperte'}`;
  if (breve || r.closed.value === 0) return { sotto: aperte, valore };
  return { sotto: `${num(r.closed.value)} ${r.closed.value === 1 ? 'chiusa' : 'chiuse'}: ${num(r.closedKept.value)} ${r.closedKept.value === 1 ? 'lasciata' : 'lasciate'}, ${pl(r.closedRemoved.value, 'forma tolta', 'forme tolte')} · ${aperte}`, valore };
}
export function codaAttesa(m: Metriche): string | null {
  const q = m.queue;
  if (q.pendingOverSevenDays === 0 || !q.oldestPendingAt) return null;
  const quando = giornoLungo(new Date(q.oldestPendingAt).toLocaleDateString('en-CA', { timeZone: 'Europe/Rome' }));
  return `${num(q.pendingOverSevenDays)} da più di 7 giorni, la più vecchia dal ${quando}`;
}
export function paroleSaltate(m: Metriche): string | null {
  const nomi = m.skippedWords.top.slice(0, 3).map((t) => `«${t.text}»`);
  return nomi.length ? `le più saltate: ${nomi.join(', ')}` : null;
}

// ---- 6. iscritti ---------------------------------------------------------------------------------------------------------------
export function iscrittiTesti(m: Metriche): { titolo: string; sotto: string } {
  const n = m.registrations.value;
  const titolo = n === 0 ? 'Nessuna nuova iscrizione' : n === 1 ? '1 nuova iscritta' : `${num(n)} nuove iscritte`;
  const parti = [`${num(m.confirmations.value)} ${m.confirmations.value === 1 ? 'ha confermato' : 'hanno confermato'} l'indirizzo.`];
  if (m.contributors.active.value > 0)
    parti.push(`${pl(m.contributors.active.value, 'persona ha contribuito', 'persone hanno contribuito')}, ${num(m.contributors.new.value)} per la prima volta.`);
  return { titolo, sotto: parti.join(' ') };
}
/** Gli iscritti in tutto a fine di ogni colonna: il totale di oggi meno chi si è iscritto dopo. */
export function iscrittiAFine(totale: number, cols: Colonna[], nuoviPerGiorno: Map<string, number>): number[] {
  const dopo = (ymd: string) => { let s = 0; for (const [g, n] of nuoviPerGiorno) if (g > ymd) s += n; return s; };
  return cols.map((c) => totale - dopo(c.a));
}

// ---- 7. da dove arrivano -------------------------------------------------------------------------------------------------------
export const PROVENIENZE: { chiave: string; nome: string; breve?: string; colore: string; di: string[] }[] = [
  { chiave: 'diretto', nome: "Scrivono l'indirizzo o usano un link salvato", breve: "Scrivono l'indirizzo", colore: '#1C1A17', di: ['diretto'] },
  { chiave: 'campagna', nome: 'Link condivisi', colore: '#A9522C', di: ['campagna'] },
  { chiave: 'ricerca', nome: 'Motori di ricerca', colore: '#2E6B66', di: ['ricerca'] },
  { chiave: 'social', nome: 'Social', colore: '#8A6520', di: ['social'] },
  { chiave: 'macondo', nome: 'Macondo', colore: '#6E7331', di: ['macondo'] },
  { chiave: 'altri', nome: 'Altri siti', colore: '#9A9184', di: ['wikipedia', 'scuola', 'altro'] },
];
export const NOME_CAMPAGNA: Record<string, string> = {
  whatsapp: 'WhatsApp', telegram: 'Telegram', facebook: 'Facebook', instagram: 'Instagram', email: 'Email', scuola: 'Scuole', 'macondo-post': 'Post su Macondo',
  volantino: 'Volantino', 'volantino-cagliari': 'Volantino di Cagliari', 'volantino-sassari': 'Volantino di Sassari', 'volantino-nuoro': 'Volantino di Nuoro',
  'volantino-oristano': 'Volantino di Oristano', condivisione: 'Condivisi dal sito', altra: 'Altri',
};
const FAMIGLIA: (nome: string) => string = (c) => (c.startsWith('volantino') ? 'volantini' : c === 'condivisione' ? 'condivisioni' : c === 'macondo-post' ? 'post su Macondo' : (NOME_CAMPAGNA[c] ?? c));

/** Le provenienze raggruppate come nella legenda, con la quota e le campagne («WhatsApp, volantini…»). */
export function provenienze(v: Visite, breve: boolean) {
  const gruppi = PROVENIENZE.map((g) => {
    const sue = v.sources.filter((s) => g.di.includes(s.source));
    return { ...g, count: sue.reduce((n, s) => n + s.count, 0), share: sue.reduce((n, s) => n + s.share, 0) };
  }).filter((g) => g.count > 0);
  const famiglie: string[] = [];
  for (const c of [...v.campaigns].filter((c) => c.name !== 'altra').sort((a, b) => b.count - a.count)) { const f = FAMIGLIA(c.name); if (!famiglie.includes(f)) famiglie.push(f); }
  return gruppi.map((g) => ({
    ...g,
    nome: g.chiave === 'campagna' && famiglie.length ? `Link condivisi (${famiglie.slice(0, 2).join(', ')}${famiglie.length > 2 ? '…' : ''})` : g.chiave === 'diretto' && breve ? g.breve! : g.nome,
  }));
}
export function arrivanoTesti(v: Visite, breve: boolean): { titolo: string; sotto: string } | null {
  const gruppi = provenienze(v, breve).sort((a, b) => b.share - a.share);
  const prima = gruppi[0];
  if (!prima) return null;
  const quota = Math.round(prima.share * 10) / 10;
  const primaCampagna = [...v.campaigns].sort((a, b) => b.count - a.count)[0]?.name;
  const dove: Record<string, [string, string, string]> = {
    diretto: ['vengono da soli', "scrivono l'indirizzo", "Scrivono l'indirizzo o usano un link salvato."],
    campagna: ['arrivano da un link condiviso', primaCampagna && primaCampagna !== 'altra' ? `dal link di ${NOME_CAMPAGNA[primaCampagna] ?? primaCampagna}` : 'da un link condiviso', 'Sono link condivisi con ?da= (WhatsApp, volantini…).'],
    ricerca: ['arrivano dai motori di ricerca', 'dai motori di ricerca', 'Cercano su Google e simili.'],
    social: ['arrivano dai social', 'dai social', 'Vengono da Facebook, Instagram e simili.'],
    macondo: ['arrivano da Macondo', 'da Macondo', 'Vengono dalle pagine di Macondo.'],
    altri: ['arrivano da altri siti', 'da altri siti', 'Arrivano da altri siti.'],
  };
  const [lungo, corto, frase] = dove[prima.chiave]!;
  const titolo = quota >= 70 ? `Quasi tutti ${corto}` : `${suDieci(quota)} ${lungo}`;
  const telefono = v.devices.find((d) => d.device === 'telefono')?.share ?? 0;
  const computer = v.devices.find((d) => d.device === 'computer')?.share ?? 0;
  const mezzo = telefono >= computer ? ['telefono', telefono] as const : ['computer', computer] as const;
  const n = Math.round(mezzo[1] / 10);
  const suMezzo = breve ? `${n} su 10 dal ${mezzo[0]}.` : `${n} su 10 sono ${mezzo[0] === 'telefono' ? 'al telefono' : 'al computer'}.`;
  return { titolo, sotto: breve ? suMezzo : `${frase} ${suMezzo}` };
}

// ---- 8. il sito ----------------------------------------------------------------------------------------------------------------
export const ROTTE_SITO: [string, string][] = [['/v1/search', 'Ricerca'], ['/v1/voices/{id:guid}/audio', 'Ascolto delle voci'], ['/v1/word', 'Scheda di una parola']];
export function sitoTesti(t: Tecnica): { titolo: string; sotto: string; righe: { nome: string; sotto: string; richieste: number }[] } | null {
  const rotte = ROTTE_SITO.map(([r, nome]) => ({ nome, r: t.main.find((x) => x.route === r) })).filter((x): x is { nome: string; r: Tecnica['main'][number] } => !!x.r && x.r.requests > 0);
  if (!rotte.length) return null;
  const richieste = rotte.reduce((s, x) => s + x.r.requests, 0);
  const errori = rotte.reduce((s, x) => s + x.r.errors5xx, 0);
  const titolo = errori === 0 ? 'Sì: nessun errore'
    : errori / richieste > 0.01 ? `Non sempre: ${pl(errori, 'errore', 'errori')} su ${num(richieste)} richieste`
      : `Sì: 1 errore ogni ${num(Math.round(richieste / errori))} richieste`;
  const fermate = t.rejected429.reduce((s, x) => s + x.count, 0);
  const sotto = fermate > 0 ? `${pl(fermate, 'richiesta fermata', 'richieste fermate')} perché troppo frequent${fermate === 1 ? 'e' : 'i'}.` : 'Nessuna richiesta è stata fermata perché troppo frequente.';
  let spiegata = false;
  const righe = rotte.map(({ nome, r }) => {
    const e = r.errors5xx === 0 ? 'nessun errore' : pl(r.errors5xx, 'errore', 'errori');
    let l = '';
    if (r.slow > 0) { l = `, ${r.slow} ${r.slow === 1 ? 'lenta' : 'lente'}${spiegata ? '' : ' (oltre 1 secondo)'}`; spiegata = true; }
    return { nome, sotto: e + l, richieste: r.requests };
  });
  return { titolo, sotto, righe };
}

/** Pagine del sito con il loro nome. */
export const PAGINE: Record<string, string> = {
  home: 'Home', parole: 'Traduci le parole', parola: 'Scheda di una parola', 'parole-aggiungi': 'Aggiungi una parola', frasi: 'Frasi e proverbi',
  frase: 'Scheda di una frase', modo: 'Scheda di un modo di dire', 'frasi-aggiungi': 'Aggiungi un proverbio', atlante: 'Atlante', archivio: 'Parole',
  cultura: 'Cultura', 'cultura-sezione': 'Cultura: le raccolte', 'cultura-pezzo': 'Cultura: un testo', 'cultura-autore': 'Cultura: un autore',
  'cultura-aggiungi': 'Aggiungi in Cultura', contribuisci: 'Contribuisci', traduci: 'Traduci Macondo', revisione: 'Revisione', 'chi-siamo': 'Chi siamo',
  contatti: 'Contatti', 'dati-aperti': 'Dati aperti', entra: 'Entra o registrati', profilo: 'Profilo', privacy: 'Privacy', invito: 'Invito',
  regole: 'Regole del sassarese', '404': 'Pagina non trovata', altro: 'Altre pagine',
};
export const LINGUE_BROWSER: Record<string, string> = { it: 'Italiano', en: 'Inglese' };
