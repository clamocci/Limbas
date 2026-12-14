// SPDX-License-Identifier: AGPL-3.0-or-later
// Sezione «Contributi» della scheda Numeri: dal modulo all'approvazione, iscrizioni e contributori, tempi di revisione per lingua.
// Mockup approvato: 04-contributi.html. Dati: GET /v1/admin/metrics e, per i moduli aperti, GET /v1/admin/metrics/contributions.
// Nessun nome di persona, solo totali.
import { mk } from './staff';
import { api } from './traduci';
import { cifra, domandaPeriodo, dal, durata, fila, griglia, lingua, num, riga, sezione, sotto, variazione, type Counted, type Letto, type Measure, type Periodo, type PeriodoRisposta } from './numeri';
import { giornoLungo, type Intestazione } from './numeri-visite';

/** Moduli aperti e invii contati dal server (contratto-fasi1-2.md, §5.4). */
export type Moduli = Intestazione & {
  opened: Counted;
  submitted: Counted;
  approved: number;
  types: { type: string; opened: number; submitted: number; approved: number; failed: number }[];
};
const NOME_MODULO: Record<string, string> = { parole: 'Traduci le parole', parola: 'Aggiungi una parola', detti: 'Proverbi e modi di dire', cultura: 'Cultura', voci: 'Voci' };

type Tipo = { type: string; value: number; previous: number };
type LinguaMetrica = { code: string; name: string; curators: number; decisions: number; medianSeconds: number | null; p90Seconds: number | null; pending: number; oldestPendingAt: string | null; pendingOverSevenDays: number; oldestOverSevenDaysAt: string | null };
export type Metriche = {
  period: PeriodoRisposta;
  confirmations: Counted;
  submissions: { total: Counted; byType: Tipo[] };
  decisions: { total: Counted; corrected: Counted; rejected: Counted; byType: Tipo[] };
  reviewTime: { median: Measure; p90: Measure };
  languages: LinguaMetrica[];
  contributors: { active: Counted; new: Counted };
  voices: { submitted: Counted; approved: Counted; rejected: Counted };
};

export async function leggiMetriche(p: Periodo): Promise<Letto<Metriche>> {
  const r = await api<Metriche>('/v1/admin/metrics' + domandaPeriodo(p));
  return r.ok ? { ok: true, dati: r.data } : { ok: false, stato: r.status, errore: (r.data as { error?: string } | null)?.error ?? null };
}

const NOME_TIPO: Record<string, string> = { words: 'Parole', phrases: 'Modi di dire e frasi', course: 'Schede del corso', culture: 'Cultura' };
const ORDINE_TIPI = ['words', 'phrases', 'course', 'culture'];

const passo = (nome: string, colore: string, quota: number, valore: number, resto?: string) => {
  const b = mk('i');
  b.style.width = `${Math.max(0, Math.min(100, quota))}%`;
  b.style.setProperty('--c', colore);
  return mk('div', 'nm-passo', mk('span', 'e', nome), mk('span', 'b', b), mk('span', 'q', mk('b', '', num(valore)), ...(resto ? [resto] : [])));
};
const quanto = (parte: number, tutto: number) => (tutto > 0 ? `${Math.round((parte / tutto) * 100)}%` : '');

/** «dal 3 dic» per le proposte che aspettano da più di 7 giorni. */
function attesaLunga(l: LinguaMetrica): (Node | string)[] {
  if (l.pendingOverSevenDays === 0) return [mk('i', 'tel', 'in attesa da più di 7 giorni: '), 'nessuna'];
  return [mk('i', 'tel', 'in attesa da più di 7 giorni: '), `${num(l.pendingOverSevenDays)}${l.oldestOverSevenDaysAt ? ` · dal ${dal(l.oldestOverSevenDaysAt)}` : ''}`];
}

/** Senza moduli aperti (conteggio non ancora cominciato): inviati e approvati dal database. */
function soloDatabase(m: Metriche, inviati: number, approvati: number): Node[] {
  const imbuto = mk('div', 'nm-imbuto');
  const scala = Math.max(inviati, approvati, 1);
  imbuto.append(
    passo('Inviati', '#E7C9B6', (inviati / scala) * 100, inviati),
    passo('Approvati', '#A9522C', (approvati / scala) * 100, approvati, inviati > 0 ? `${quanto(approvati, inviati)} degli inviati` : undefined),
  );
  const nota = sotto('Sono due totali dello stesso periodo, non le stesse proposte seguite una per una: una proposta può essere decisa nel periodo dopo.');

  const tipi = new Map<string, { inviati: number; approvati: number }>();
  for (const k of ORDINE_TIPI) tipi.set(k, { inviati: 0, approvati: 0 });
  for (const t of m.submissions.byType) tipi.set(t.type, { ...(tipi.get(t.type) ?? { inviati: 0, approvati: 0 }), inviati: t.value });
  for (const t of m.decisions.byType) tipi.set(t.type, { ...(tipi.get(t.type) ?? { inviati: 0, approvati: 0 }), approvati: t.value });
  const testa = mk('div', 'nm-tipi testa', mk('span', '', 'TIPO'), mk('span', '', 'INVIATI'), mk('span', '', 'APPROVATI'));
  const righe: [string, { inviati: number; approvati: number }][] = [...tipi.entries()].map(([k, v]) => [NOME_TIPO[k] ?? k, v]);
  righe.push(['Voci', { inviati: m.voices.submitted.value, approvati: m.voices.approved.value }]);
  const celle: HTMLElement[] = [];
  for (const [nome, v] of righe) {
    if (v.inviati === 0 && v.approvati === 0) continue;
    celle.push(mk('div', 'nm-tipi', mk('span', '', nome), mk('span', '', num(v.inviati)), mk('span', '', num(v.approvati), ...(v.inviati > 0 ? [mk('small', '', quanto(v.approvati, v.inviati))] : []))));
  }
  return [imbuto, nota, griglia('Contributi per tipo: inviati e approvati', testa, celle)];
}

/** Dal modulo all'approvazione (mockup 04). Se il conteggio è cominciato dentro il periodo non si fanno rapporti: mancano dei giorni. */
function conModuli(a: Moduli): Node[] {
  const intero = a.countingSince !== null && a.countingSince <= a.period.from;
  const { value: aperti } = a.opened, { value: inviati } = a.submitted, approvati = a.approved;
  const scala = Math.max(aperti, inviati, approvati, 1);
  const imbuto = mk('div', 'nm-imbuto');
  const primo = passo('Modulo aperto', '#E7C9B6', (aperti / scala) * 100, aperti);
  primo.firstElementChild!.append(mk('small', '', 'chi ha iniziato'));
  imbuto.append(primo,
    passo('Inviato', '#C98563', (inviati / scala) * 100, inviati, intero && aperti > 0 ? quanto(inviati, aperti) : undefined),
    passo('Approvato', '#A9522C', (approvati / scala) * 100, approvati, intero && inviati > 0 ? `${quanto(approvati, inviati)} degli inviati` : undefined));
  const nota = intero || a.countingSince === null ? 'Sono tre totali, non le stesse persone seguite una per una.'
    : `Moduli aperti e invii si contano dal ${giornoLungo(a.countingSince)}: per i giorni prima non ci sono, quindi niente percentuali.`;
  const testa = mk('div', 'nm-tipi quattro testa', mk('span', '', 'TIPO'), mk('span', '', 'APERTI'), mk('span', '', 'INVIATI'), mk('span', '', 'APPROVATI'));
  const cella = (n: number, parte: number, tutto: number) => mk('span', '', num(n), ...(intero && tutto > 0 ? [mk('small', '', quanto(parte, tutto))] : []));
  const righe = a.types.map((t) => mk('div', 'nm-tipi quattro', mk('span', '', NOME_MODULO[t.type] ?? t.type), mk('span', '', num(t.opened)),
    cella(t.submitted, t.submitted, t.opened), cella(t.approved, t.approved, t.submitted)));
  return [imbuto, sotto(nota), griglia('Contributi per tipo: moduli aperti, inviati e approvati', testa, righe)];
}

export function disegnaContributi(corpo: HTMLElement, m: Metriche, p: Periodo, moduli: Moduli | null = null): void {
  corpo.textContent = '';
  const aperti = moduli && moduli.opened.value > 0 ? moduli : null;
  const inviati = m.submissions.total.value;
  const approvati = m.decisions.total.value;
  // «Vuoto» riguarda solo le parti del periodo (invii, approvazioni, iscrizioni, contributori): la coda di adesso e i tempi non dipendono dal periodo scelto.
  const periodoVuoto = !aperti && inviati === 0 && approvati === 0 && m.confirmations.value === 0 && m.contributors.active.value === 0 && m.voices.submitted.value === 0 && m.voices.approved.value === 0;
  const inCoda = m.languages.some((l) => l.pending > 0 || l.pendingOverSevenDays > 0);

  if (periodoVuoto) {
    corpo.append(riga('Nel periodo scelto nessuno ha mandato un contributo e nessuna proposta è stata decisa: da qui in poi i numeri crescono giorno per giorno. Prova un periodo più lungo.'));
    if (inCoda) corpo.append(tempiDiRevisione(m, true));
    return;
  }

  // ---- dal modulo all'approvazione ----------------------------------------------------------------------------------------
  if (aperti) corpo.append(...conModuli(aperti));
  else corpo.append(...soloDatabase(m, inviati, approvati));

  // ---- iscrizioni e contributori ---------------------------------------------------------------------------------------
  const tre = fila([
    cifra('Iscrizioni confermate', num(m.confirmations.value), variazione(m.confirmations, p)),
    cifra('Contributori attivi', num(m.contributors.active.value), ['hanno mandato almeno un contributo']),
    cifra('Nuovi contributori', num(m.contributors.new.value), ['primo contributo nel periodo']),
  ], true);
  tre.style.marginTop = '48px';
  corpo.append(tre);

  corpo.append(tempiDiRevisione(m, false));
}

/** Tempi di revisione e coda arretrata per lingua. `soloCoda`: il periodo è vuoto, resta ciò che aspetta adesso. */
function tempiDiRevisione(m: Metriche, soloCoda: boolean): HTMLElement {
  const rev = sezione('contributi-tempi', 'Tempi di revisione', soloCoda ? 'la coda di adesso' : "dall'invio alla decisione", 'h3');
  const lingue = m.languages;
  if (!lingue.length) { rev.append(riga('Nessuna lingua con proposte o curatori in questo periodo.')); return rev; }
  const testa = mk('div', 'nm-rev testa', mk('span', '', 'LINGUA'), mk('span', '', 'DI SOLITO'), mk('span', '', '9 SU 10 ENTRO'), mk('span', '', 'IN ATTESA DA PIÙ DI 7 GIORNI'));
  const righe: HTMLElement[] = [];
  for (const l of lingue) {
    const senza = l.curators === 0;
    const dec = l.medianSeconds === null;
    const r = mk('div', 'nm-rev', mk('span', '', lingua(l.code, l.name)));
    if (senza) r.append(mk('span', 'nessuno', 'nessun curatore'), mk('span'));
    else if (dec) r.append(mk('span', 'nessuno', 'nessuna decisione'), mk('span'));
    else r.append(mk('span', '', mk('i', 'tel', 'di solito '), durata(l.medianSeconds)), mk('span', '', mk('i', 'tel', '9 su 10 entro '), durata(l.p90Seconds)));
    r.append(mk('span', l.pendingOverSevenDays ? 'ocra' : 'nessuno', ...attesaLunga(l)));
    righe.push(r);
  }
  rev.append(griglia('Tempi di revisione per lingua', testa, righe));
  rev.append(sotto('«Di solito» è la mediana: metà delle proposte è decisa prima. Solo totali per lingua, nessun nome di curatore.'));
  return rev;
}
