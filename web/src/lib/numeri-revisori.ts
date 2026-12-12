// SPDX-License-Identifier: AGPL-3.0-or-later
// Sezione «Revisori» della scheda Numeri: l'elenco (07) e il dettaglio di una persona (07b). Solo per chi amministra.
// Elenco in ordine alfabetico, mai per numero di decisioni; le barrette di ognuno sulla sua scala; nessun tempo online (non si misura).
import { mk } from './staff';
import { api } from './traduci';
import {
  barrette, cifra, domandaPeriodo, dal, durata, etichetteMesi, fila, graficoBarre, graficoSettimane, griglia, haUnNome, iconaInfo, iconaSpunta, ilGiorno, lingua, maiuscola,
  ETICHETTA_LASCIATO, meseConAnno, meseRoma, nomeVisibile, num, percento, primoNome, quandoConOra, quandoCorto, riga, sezione, sotto, variazione, ultimi,
  type Counted, type Letto, type Periodo, type PeriodoRisposta, type Settimana,
} from './numeri';

type LinguaPersona = { code: string; name: string; since: string };
type Persona = { userId: string; displayName: string; left: boolean; former: boolean; suspended: boolean; languages: LinguaPersona[] };
type DecisioniPersona = { total: number; approved: number; corrected: number; rejected: number; previousTotal: number; changePercent: number | null; medianAgeSeconds: number | null; p90AgeSeconds: number | null; previousMedianAgeSeconds: number | null };
type Elenco = {
  period: PeriodoRisposta;
  summary: { decisions: Counted; activeReviewers: number; totalReviewers: number; medianAgeSeconds: { value: number | null; previous: number | null }; p90AgeSeconds: { value: number | null }; pendingNow: number; oldestPendingAt: string | null };
  attention: {
    inactive: { userId: string; displayName: string; lastDecisionAt: string | null; daysSince: number | null; languages: { code: string; name: string; otherActiveCurators: number }[] }[];
    overloaded: { code: string; name: string; pending: number; pendingOverSevenDays: number; activeCurators: number; activeCuratorNames: { userId: string; displayName: string }[]; tooMuchWork: boolean; oldestOverSevenDays: boolean }[];
  };
  languagesWithoutCurator: { code: string; name: string; pending: number; oldestPendingAt: string | null }[];
  reviewers: { person: Persona; decisions: DecisioniPersona; activeDays: number; lastDecisionAt: string | null; pendingInTheirLanguages: number; weeks: Settimana[] }[];
  staffWeeks: Settimana[];
};
type Riga = { key: string; name: string | null; decisions: number; approved: number; corrected: number; rejected: number; medianAgeSeconds: number | null };
type Cambiata = { proposalId: string; language: string; languageName: string; type: string; unitText: string | null; text: string; approvedAt: string; change: string; changedAt: string; changedBy: string; reason: string | null; reportReason: string | null };
type Dettaglio = {
  period: PeriodoRisposta;
  person: Persona;
  decisions: DecisioniPersona;
  activeDays: number; lastDecisionAt: string | null; lastActivityAt: string | null;
  byMonth: { month: string; approved: number; corrected: number; rejected: number }[];
  byLanguage: Riga[]; byType: Riga[];
  other: { reportsClosed: { total: number; kept: number; removed: number }; formsCorrected: number; voices: { total: number; kept: number; notKept: number }; courseChoices: number; annulled: number };
  care: { rejectionsWithReadyReason: number; rejectionsWithWrittenReason: number; selfDecided: number };
  changedAfter: { count: number; approvals: number; percent: number | null; items: Cambiata[]; more: number };
  weeks: Settimana[];
};

async function leggi<T>(percorso: string): Promise<Letto<T>> {
  const r = await api<T>(percorso);
  return r.ok ? { ok: true, dati: r.data } : { ok: false, stato: r.status, errore: (r.data as { error?: string } | null)?.error ?? null };
}
export const leggiElenco = (p: Periodo) => leggi<Elenco>('/v1/admin/reviewers' + domandaPeriodo(p));
export const leggiDettaglio = (id: string, p: Periodo) => leggi<Dettaglio>(`/v1/admin/reviewers/${encodeURIComponent(id)}` + domandaPeriodo(p));

/** Il dettaglio si apre sempre su 12 mesi (`periodo`); `elenco` ricorda il periodo dell'elenco, a cui riporta «← Tutti i revisori». */
export const PERIODO_DETTAGLIO: Periodo = '12m';
export const indirizzoPersona = (id: string, elenco: Periodo) => `/amministrazione/?scheda=numeri&periodo=${PERIODO_DETTAGLIO}&elenco=${elenco}&revisore=${encodeURIComponent(id)}`;
/** Un id di persona è un guid: tutto il resto non si manda al server. */
export const idPersonaValido = (v: string | null): v is string => v !== null && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
/** La risposta del dettaglio ha la forma che il disegno si aspetta (un 200 con un altro corpo non deve rompere la pagina). */
export const dettaglioValido = (d: unknown): d is Dettaglio => {
  const x = d as Partial<Dettaglio> | null;
  return !!x && typeof x === 'object' && !!x.person && typeof x.person.displayName === 'string' && !!x.decisions && !!x.other && !!x.care && !!x.changedAfter && Array.isArray(x.byMonth);
};
const piu = (n: number, uno: string, molti: string) => (n === 1 ? `1 ${uno}` : `${num(n)} ${molti}`);
const esiti = (d: { approved: number; corrected: number; rejected: number }) => `${num(d.approved)} ${d.approved === 1 ? 'approvata' : 'approvate'} · ${num(d.corrected)} ${d.corrected === 1 ? 'corretta' : 'corrette'} · ${num(d.rejected)} ${d.rejected === 1 ? 'rifiutata' : 'rifiutate'}`;

// ---- elenco -----------------------------------------------------------------------------------------------------------------------
export function disegnaElenco(corpo: HTMLElement, e: Elenco, p: Periodo): void {
  corpo.textContent = '';
  const s = e.summary;
  const giorniPeriodo = e.period.days;
  corpo.append(mk('p', 'nr-intro', "Le decisioni prese da ciascuno: approvate, corrette, rifiutate, con le date. Non contiamo il tempo passato sul sito né i momenti in cui qualcuno si collega. Sono volontari: i numeri servono a distribuire il lavoro e a ringraziare, non a mettere in fila le persone. Ognuno vede i propri nella sua area."));

  const cime = [
    cifra('Decisioni', num(s.decisions.value), variazione(s.decisions, p)),
    cifra('Revisori attivi', mk('span', '', `${s.activeReviewers} `, mk('small', '', `di ${s.totalReviewers}`)), ['almeno una decisione nel periodo']),
    cifra('Di solito decise dopo', durata(s.medianAgeSeconds.value), s.p90AgeSeconds.value === null ? ["dall'invio"] : [`dall'invio · 9 su 10 entro ${durata(s.p90AgeSeconds.value)}`]),
    cifra('In attesa adesso', num(s.pendingNow), [`nelle lingue con un curatore${s.oldestPendingAt ? ` · la più vecchia dal ${dal(s.oldestPendingAt)}` : ''}`]),
  ];
  const piccolo = cime[1].querySelector('small') as HTMLElement | null;
  if (piccolo) { piccolo.style.fontSize = '18px'; piccolo.style.color = 'var(--grigio)'; }
  corpo.append(fila(cime));

  // ---- da guardare -------------------------------------------------------------------------------------------------------------
  const att = e.attention;
  const avvisi: HTMLElement[] = [];
  for (const i of att.inactive) {
    const quando = i.lastDecisionAt === null ? 'non ha ancora deciso' : `non decide dal ${dal(i.lastDecisionAt)}${i.daysSince !== null ? ` (${num(i.daysSince)} giorni)` : ''}`;
    const altri = i.languages.filter((l) => l.otherActiveCurators > 0).map((l) => l.name.toLowerCase());
    const mancano = i.languages.filter((l) => l.otherActiveCurators === 0).map((l) => l.name.toLowerCase());
    let nota = 'Può essere una pausa: chiedi come sta prima di toccare le sue lingue.';
    if (altri.length) nota += ` ${maiuscola(elenco(altri))} ${altri.length === 1 ? 'ha' : 'hanno'} comunque altri curatori attivi.`;
    if (mancano.length) nota += ` ${maiuscola(elenco(mancano))}: nessun altro curatore attivo.`;
    avvisi.push(mk('li', '', iconaInfo(), mk('span', 't', mk('b', '', nomeVisibile(i.displayName)), ` ${quando}.`, mk('small', '', nota))));
  }
  for (const o of att.overloaded) {
    const chi = o.activeCuratorNames.map((c) => nomeVisibile(c.displayName));
    const frase = o.activeCurators === 0 ? `${num(o.pending)} in attesa e nessuna persona attiva.` : `${num(o.pending)} in attesa e ${o.activeCurators === 1 ? 'una sola persona attiva' : `${num(o.activeCurators)} persone attive`}${chi.length ? `, ${elenco(chi)}` : ''}.`;
    const nota = o.pendingOverSevenDays ? `${piu(o.pendingOverSevenDays, 'aspetta', 'aspettano')} da più di 7 giorni. Un secondo curatore attivo dividerebbe la coda.` : 'Un secondo curatore attivo dividerebbe la coda.';
    const az = mk('a', 'az', 'Invita un curatore');
    az.setAttribute('href', '/amministrazione/');
    avvisi.push(mk('li', '', iconaInfo(), mk('span', 't', mk('b', '', o.name), `: ${frase}`, mk('small', '', nota)), az));
  }
  for (const l of e.languagesWithoutCurator) {
    const az = mk('a', 'az', 'Invita un curatore');
    az.setAttribute('href', '/amministrazione/');
    avvisi.push(mk('li', '', iconaInfo(), mk('span', 't', mk('b', '', l.name), `: ${piu(l.pending, 'proposta in attesa', 'proposte in attesa')} e nessun curatore che possa decidere.`, mk('small', '', l.oldestPendingAt ? `La più vecchia è del ${dal(l.oldestPendingAt)}.` : '')), az));
  }
  if (avvisi.length) {
    const sec = sezione('revisori-guardare', 'Da guardare', 'solo ciò che chiede un gesto', 'h3');
    sec.append(mk('ul', 'nr-att', ...avvisi));
    corpo.append(sec);
  }

  // ---- i revisori --------------------------------------------------------------------------------------------------------------
  const sec = sezione('revisori-elenco', 'I revisori', `in ordine alfabetico · ${ultimi(p)}`, 'h3');
  if (!e.reviewers.length) sec.append(riga('Nessun curatore ancora: quando ce ne saranno, comparirà una riga per ciascuno.'));
  else {
    const testa = mk('div', 'nr-riga testa', ...['PERSONA E LINGUE', 'DECISIONI', 'DI SOLITO DOPO', 'GIORNI ATTIVI', 'ULTIMA', 'IN ATTESA', '12 SETTIMANE'].map((t) => mk('span', '', t)));
    const righe: HTMLElement[] = [];
    const sovraccariche = new Map(att.overloaded.filter((o) => o.tooMuchWork).map((o) => [o.code, o]));
    for (const r of e.reviewers) {
      const pe = r.person;
      const nome = mk('a', '', nomeVisibile(pe.displayName));
      nome.setAttribute('href', indirizzoPersona(pe.userId, p));
      const lgs = mk('span', 'lgs', ...pe.languages.map((l) => lingua(l.code, l.name)));
      const chi = mk('span', 'nr-chi', nome, lgs);
      if (pe.suspended) chi.append(mk('span', 'nr-segno', 'Sospeso'));
      else if (pe.former) chi.append(mk('span', 'nr-segno', 'Non è più curatore'));
      const inattivo = att.inactive.find((i) => i.userId === pe.userId);
      if (inattivo?.daysSince != null) chi.append(mk('span', 'nr-segno', `Nessuna decisione da ${num(inattivo.daysSince)} giorni`));
      for (const l of pe.languages) {
        const o = sovraccariche.get(l.code);
        if (o?.activeCuratorNames.some((c) => c.userId === pe.userId)) chi.append(mk('span', 'nr-segno', `Tanto lavoro sul ${l.name.toLowerCase()}`));
      }
      const d = r.decisions;
      const nessuna = d.total === 0;
      const riga = mk('div', 'nr-riga', chi);
      riga.append(
        mk('span', nessuna ? 'nr-n poco' : 'nr-n', mk('i', 'tel', 'Decisioni'), mk('b', '', num(d.total)), mk('small', '', nessuna ? 'nel periodo' : esiti(d))),
        mk('span', nessuna ? 'poco' : '', mk('i', 'tel', 'Di solito decise dopo'), nessuna ? '—' : durata(d.medianAgeSeconds)),
        mk('span', '', mk('i', 'tel', 'Giorni attivi'), `${num(r.activeDays)} `, mk('span', 'poco', `di ${num(giorniPeriodo)}`)),
        mk('span', inattivo ? 'ocra' : '', mk('i', 'tel', 'Ultima decisione'), r.lastDecisionAt ? quandoCorto(r.lastDecisionAt) : '—'),
        mk('span', '', mk('i', 'tel', 'In attesa nelle sue lingue'), pe.languages.length ? num(r.pendingInTheirLanguages) : '—'),
        mk('span', 'nr-sp', barrette(`${nomeVisibile(pe.displayName)}: decisioni per settimana, ultime 12`, r.weeks)),
      );
      righe.push(riga);
    }
    sec.append(griglia('I revisori: decisioni, giorni attivi e coda', testa, righe));
    sec.append(sotto("«Di solito dopo» è la mediana dell'età delle proposte quando la persona le ha decise: dipende anche da quante ne trova in coda, non è una velocità. Le barrette sono le decisioni per settimana di quella persona, ciascuna sulla sua scala: mostrano l'andamento, non servono a confrontare. «In attesa» è la coda delle sue lingue, condivisa con gli altri curatori delle stesse lingue."
      + (e.languagesWithoutCurator.length ? ` Senza curatore: ${elenco(e.languagesWithoutCurator.map((l) => l.name.toLowerCase()))}.` : '')));
  }
  corpo.append(sec);

  const sett = sezione('revisori-settimane', 'Tutto lo staff, per settimana', 'ultime 12 settimane', 'h3');
  sett.append(graficoSettimane('Decisioni per settimana di tutto lo staff, ultime 12 settimane', e.staffWeeks, 'Decisioni di tutto lo staff'));
  corpo.append(sett);
}

/** «a, b e c» */
function elenco(voci: string[]): string {
  if (voci.length <= 1) return voci[0] ?? '';
  return `${voci.slice(0, -1).join(', ')} e ${voci[voci.length - 1]}`;
}

// ---- dettaglio di una persona -----------------------------------------------------------------------------------------------
const NOME_TIPO: Record<string, string> = { words: 'Parole', phrases: 'Modi di dire e frasi', course: 'Schede del corso', culture: 'Cultura' };
const TIPO_FRASE: Record<string, string> = { words: 'parola', phrases: 'modo di dire', course: 'scheda del corso', culture: 'cultura' };
const MOTIVO_SEGNALAZIONE: Record<string, string> = { spelling: 'Grafia sbagliata', place: 'Paese sbagliato', unwanted_voice: 'Voce di una persona che non vuole esserci', offensive: 'Contenuto offensivo', other: 'Altro' };

function tabella(titolo: string, id: string, prima: string, righe: Riga[], nota: string, p: Periodo, nomi: (r: Riga) => Node): HTMLElement {
  const sec = sezione(id, titolo, ultimi(p));
  const testa = mk('div', 'nr-tab testa', ...[prima, 'DECISIONI', 'APPROVATE', 'CORRETTE', 'RIFIUTATE', 'DI SOLITO DOPO'].map((t) => mk('span', '', t)));
  sec.append(griglia(titolo, testa, righe.map((r) => mk('div', 'nr-tab', mk('span', '', nomi(r)), mk('span', '', mk('b', '', num(r.decisions))), mk('span', '', mk('i', 'tel', 'Approvate'), num(r.approved)), mk('span', '', mk('i', 'tel', 'Corrette'), num(r.corrected)), mk('span', '', mk('i', 'tel', 'Rifiutate'), num(r.rejected)), mk('span', '', mk('i', 'tel', 'Di solito dopo'), durata(r.medianAgeSeconds))))));
  if (nota) sec.append(sotto(nota));
  return sec;
}

const DATA_INIZIO = new Intl.DateTimeFormat('it-IT', { timeZone: 'Europe/Rome', day: 'numeric', month: 'short', year: 'numeric' });
const voceLista = (testo: string, q: number, dettaglio?: string, cls = '') => mk('li', cls, mk('span', 't', testo, ...(dettaglio ? [mk('small', '', dettaglio)] : [])), mk('span'), mk('span', 'q', num(q)));

function cosaCambio(c: Cambiata): (Node | string)[] {
  const quando = ilGiorno(c.changedAt);
  const chi = c.changedBy;
  const base = c.change === 'corrected' ? `Corretta nella grafia da ${chi} ${quando}`
    : c.change === 'replaced' ? `Sostituita da un'altra forma approvata da ${chi} ${quando}`
    : `Tolta da ${chi} ${quando}${c.reportReason ? ', dopo una segnalazione' : ''}`;
  const out: (Node | string)[] = [base];
  if (c.reason) out.push(mk('small', '', `«${c.reason}»`));
  else if (c.reportReason) out.push(mk('small', '', `Motivo della segnalazione: «${MOTIVO_SEGNALAZIONE[c.reportReason] ?? c.reportReason}»`));
  return out;
}

export function disegnaDettaglio(corpo: HTMLElement, d: Dettaglio, p: Periodo): void {
  corpo.textContent = '';
  const pe = d.person;
  const dec = d.decisions;
  const cosa = cosaVede(pe);

  // testata: nome e lingue con la data di partenza
  const testa = mk('div', 'nr-chi-testa');
  if (pe.left) testa.append(mk('span', 'poco', 'Ha lasciato lo staff'));
  else if (pe.former) testa.append(mk('span', 'poco', 'Non è più curatore'));
  if (pe.suspended) testa.append(mk('span', 'ocra', 'Sospeso'));
  for (const l of pe.languages) testa.append(lingua(l.code, l.name), ' ', mk('span', 'poco', `dal ${DATA_INIZIO.format(new Date(l.since))}`));
  corpo.append(testa);

  const ultima = d.lastDecisionAt ? `ultima decisione ${quandoConOra(d.lastDecisionAt)}` : 'nessuna decisione ancora';
  const c = d.changedAfter;
  corpo.append(fila([
    cifra('Decisioni', num(dec.total), [esiti(dec)]),
    cifra('Di solito decise dopo', durata(dec.medianAgeSeconds), [dec.p90AgeSeconds === null ? "dall'invio" : `9 su 10 entro ${durata(dec.p90AgeSeconds)}`]),
    cifra('Giorni attivi', num(d.activeDays), [ultima]),
    cifra('Cambiate dopo da altri', num(c.count), [c.approvals > 0 ? `su ${num(c.approvals)} approvazioni${c.percent !== null ? ` (${percento(c.percent)})` : ''}` : 'nessuna approvazione di una forma nel periodo']),
  ]));

  if (dec.total === 0 && d.other.reportsClosed.total === 0 && d.other.formsCorrected === 0 && d.other.voices.total === 0 && d.other.courseChoices === 0) {
    corpo.append(riga(`${nomeVisibile(pe.displayName)} non ha ancora decisioni nel periodo scelto. Prova un periodo più lungo.`));
    if (cosa) corpo.append(cosa);
    return;
  }

  // ---- andamento per mese --------------------------------------------------------------------------------------------------------
  const andamento = sezione('revisore-andamento', 'Andamento', 'decisioni per mese');
  const adesso = meseRoma();
  const etichette = etichetteMesi(d.byMonth.map((m) => m.month));
  const barre = d.byMonth.map((m, i) => ({
    titolo: `${meseConAnno(m.month)}: ${m.approved + m.corrected + m.rejected} decisioni (${m.approved} approvate, ${m.corrected} corrette, ${m.rejected} rifiutate)${m.month === adesso ? ' (mese in corso)' : ''}`,
    parti: [{ v: m.approved, c: '#A9522C' }, { v: m.corrected, c: '#C98563' }, { v: m.rejected, c: '#E7C9B6' }],
    etichetta: etichette[i],
  }));
  andamento.append(graficoBarre({ aria: `Decisioni di ${nomeVisibile(pe.displayName)} per mese`, barre, ogni: barre.length > 12 ? 3 : 1, legenda: [['Approvate', '#A9522C'], ['Corrette e approvate', '#C98563'], ['Rifiutate', '#E7C9B6']] }));
  andamento.append(sotto(`${d.byMonth.some((m) => m.month === adesso) ? 'Il mese in corso è a metà. ' : ''}Nessun confronto con gli altri: l'altezza è solo di questa persona.`));
  corpo.append(andamento);

  if (d.byLanguage.length) corpo.append(tabella('Per lingua', 'revisore-lingue', 'LINGUA', d.byLanguage, '', p, (r) => lingua(r.key, r.name ?? r.key)));
  if (d.byType.length) corpo.append(tabella('Per tipo', 'revisore-tipi', 'TIPO', d.byType, "«Corrette» vuol dire che ha corretto la grafia e poi approvato: conta come una decisione sola. Le voci si decidono insieme alla forma e non contano a parte.", p, (r) => document.createTextNode(NOME_TIPO[r.key] ?? r.key)));

  // ---- altro lavoro e cura ------------------------------------------------------------------------------------------------------
  const o = d.other;
  const due = mk('div', 'nr-due');
  const altro = sezione('revisore-altro', 'Altro lavoro', ultimi(p));
  altro.append(mk('ul', 'nm-lista nr-l',
    voceLista('Segnalazioni chiuse', o.reportsClosed.total, o.reportsClosed.total ? `${num(o.reportsClosed.kept)} lasciate com'erano, ${num(o.reportsClosed.removed)} forme tolte` : undefined),
    voceLista('Forme già approvate che ha corretto', o.formsCorrected),
    voceLista('Voci decise insieme alle forme', o.voices.total, o.voices.total ? `${num(o.voices.kept)} tenute, ${num(o.voices.notKept)} non tenute` : undefined),
    voceLista('Scelte per il corso', o.courseChoices),
    voceLista('Annullate subito dopo dalla stessa persona', o.annulled, 'non contano fra le decisioni', 'altro')));
  const cura = sezione('revisore-cura', 'Con quanta cura', 'non solo quante');
  cura.append(mk('ul', 'nm-lista nr-l',
    voceLista('Rifiuti con un motivo pronto', d.care.rejectionsWithReadyReason, 'il motivo è sempre obbligatorio'),
    voceLista('Rifiuti con un motivo scritto a mano', d.care.rejectionsWithWrittenReason),
    voceLista("Approvazioni cambiate dopo da un'altra persona", c.count, c.count ? "corrette o tolte: l'elenco qui sotto" : undefined),
    voceLista('Proprie proposte decise da sé', d.care.selfDecided, "permesso solo a chi è l'unico curatore della lingua")));
  due.append(altro, cura);
  corpo.append(due);

  // ---- cambiate dopo -------------------------------------------------------------------------------------------------------------
  if (c.count > 0) {
    const sec = sezione('revisore-cambiate', 'Cambiate dopo', `${num(c.count)} ${ultimi(p).replace('ultimi', 'negli ultimi')}`);
    const ul = mk('ul', 'nr-cambi');
    for (const x of c.items) {
      const tipo = x.type === 'words' && x.unitText ? `parola «${x.unitText}»` : (TIPO_FRASE[x.type] ?? x.type);
      ul.append(mk('li', '',
        mk('span', '', mk('span', 'f', `«${x.text}»`), mk('small', '', `${x.languageName} · ${tipo} · approvata ${ilGiorno(x.approvedAt)}`)),
        mk('span', '', ...cosaCambio(x))));
    }
    sec.append(ul);
    if (c.more > 0) {
      const tutte = mk('a', '', 'Tutte nel registro →');
      tutte.setAttribute('href', '/amministrazione/?scheda=registro');
      sec.append(mk('p', 'nm-altre', `e altre ${num(c.more)} · `, tutte));
    }
    sec.append(sotto('Non è un voto sulla persona: anche chi lavora bene viene corretto, e una correzione è spesso un\'idea migliore arrivata dopo. Serve a vedere se su una lingua le regole di scrittura vanno chiarite insieme.'));
    corpo.append(sec);
  }
  if (cosa) corpo.append(cosa);
}

/**
 * L'unico riquadro: cosa vede la persona (decisione del titolare: lo sa, e vede solo i suoi).
 * Per chi ha lasciato lo staff o non è più curatore non ha senso (l'account può non esserci più, e «I tuoi numeri» non c'è): niente riquadro. Per chi non ha un nome, un titolo neutro.
 */
function cosaVede(pe: Persona): HTMLElement | null {
  if (pe.left || pe.former || pe.displayName === ETICHETTA_LASCIATO) return null;
  const voce = (ok: boolean, t: string) => mk('li', '', iconaSpunta(ok), mk('span', '', t));
  const titolo = haUnNome(pe) ? `Cosa vede ${primoNome(pe.displayName)}` : 'Cosa vede questa persona';
  const box = mk('div', 'nm-come', mk('h2', '', titolo), mk('ul', '',
    voce(true, 'Solo i propri numeri, nella sua area («I tuoi numeri», in Revisione).'),
    voce(false, 'Non vede questa pagina, né i numeri degli altri curatori: nessuna classifica, nessun confronto.'),
    voce(true, "Sa che tu li vedi: è scritto nelle regole che ha accettato con l'invito."),
    voce(false, 'Non misuriamo il tempo passato sul sito né i momenti in cui si collega: solo le decisioni, con la loro data.')));
  box.setAttribute('role', 'note');
  return box;
}
