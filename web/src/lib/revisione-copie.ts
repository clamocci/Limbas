// SPDX-License-Identifier: AGPL-3.0-or-later
// Le copie nella coda del curatore: «Uguale a…», «Approva e unisci le copie», «Aggiungi la voce a…», «Chiudi come copia».
// Mockup approvati: docs/Da fare/2026-12-12-doppioni-e-voci/ (B1, B2, B3). Funzioni pure: le regole di cosa si può fare le dà il server
// con `copyOf`, `copies` e `sameAs` (GET /v1/review); qui si scrivono solo i testi e si sceglie il gesto.

import { prepA } from './paese-lingua.ts';

export type VoceProposta = { id: string; place: string; seconds: number; otherSpeaker?: boolean };
export type VoceSostegno = VoceProposta & { by: string };
export type ProposteCopie = {
  id: string; text: string; place: string | null; author: string; own?: boolean;
  voice: VoceProposta | null; supporterVoices?: VoceSostegno[];
  copyOf?: number | null; copies?: number[]; sameAs?: { id: string; text: string; place: string | null; voices: number } | null;
  near?: string[];
};

/** «2», «2 e 3», «2, 3 e 4»: i numeri (da 1) delle schede. */
export function numeri(indici: number[]): string {
  const n = indici.map((i) => String(i + 1));
  return n.length < 2 ? n.join('') : `${n.slice(0, -1).join(', ')} e ${n[n.length - 1]}`;
}

/** Gli indici del gruppo di copie di una scheda (lei compresa), o [] se non ne ha. */
export function gruppoDi(ps: ProposteCopie[], i: number): number[] {
  const p = ps[i];
  if (!p || p.sameAs) return [];
  const capo = p.copyOf ?? (p.copies?.length ? i : null);
  if (capo === null || capo === undefined) return [];
  const testa = ps[capo];
  return [capo, ...(testa?.copies ?? [])];
}

/** Le altre schede del gruppo: sono le copie che l'unione chiude. */
export const copieDi = (ps: ProposteCopie[], i: number) => gruppoDi(ps, i).filter((j) => j !== i);

/** Le voci in attesa di una scheda: la sua e quelle di chi la sostiene. */
export const vociDi = (p: ProposteCopie): VoceProposta[] => [...(p.voice ? [p.voice] : []), ...(p.supporterVoices ?? [])];

/** Tutte le voci che l'unione porta con sé: quelle del gruppo, della scelta e delle copie. */
export const vociDelGruppo = (ps: ProposteCopie[], i: number): VoceProposta[] => gruppoDi(ps, i).flatMap((j) => vociDi(ps[j]));

/** Il posto per le voci di un paese su una forma: tre. */
const POSTI = 3;
/** Quante voci entrano con l'unione: quelle del gruppo che il curatore non ha tolto, mai più del posto rimasto. */
export const vociCheEntrano = (ps: ProposteCopie[], i: number, tolta: (id: string) => boolean = () => false): number =>
  Math.min(POSTI, vociDelGruppo(ps, i).filter((v) => !tolta(v.id)).length);
/** Una scheda ha voci da ascoltare? (la sua o di chi la sostiene) */
export const haVoci = (p: ProposteCopie) => !!p.voice || (p.supporterVoices?.length ?? 0) > 0;

const NUMERO: Record<number, string> = { 1: 'una', 2: 'due', 3: 'tre' };
export const quanteVoci = (n: number) => (n === 1 ? '1 voce' : `${n} voci`);
const conLeVoci = (n: number) => (n <= 0 ? 'senza voce' : n === 1 ? 'con una voce' : `con ${NUMERO[n] ?? n} voci`);
const tutti = (n: number) => (n === 2 ? 'Tutti e due' : n === 3 ? 'Tutti e tre' : `Tutti e ${n}`);
const elenco = (v: string[]) => (v.length < 2 ? v.join('') : `${v.slice(0, -1).join(', ')} e ${v[v.length - 1]}`);
const perPaese = (p: string | null) => (p ? ` per ${p}` : '');

export type RigaUguale = { testo: string; gesto: 'aggiungi' | 'chiudi' | null };

/**
 * La riga «= Uguale…» di una scheda, o null se non c'è niente da dire. `altrove`: nella coda ci sono altre schede con copie o con una forma già
 * approvata, e allora una scheda diversa dice che «si decide da sola».
 */
export function rigaUguale(ps: ProposteCopie[], i: number): RigaUguale | null {
  const p = ps[i];
  if (p.sameAs) {
    const tre = p.sameAs.voices >= 3;
    const dove = `${p.sameAs.text}${p.sameAs.place ? `, ${p.sameAs.place}` : ''}`;
    return { testo: `Uguale a una forma già approvata: ${dove}${tre ? ' · ha già 3 voci' : ''}`, gesto: !haVoci(p) || tre ? 'chiudi' : 'aggiungi' };
  }
  const g = gruppoDi(ps, i);
  if (g.length > 1) {
    if (g[0] === i) {
      const altre = g.slice(1);
      return { testo: altre.length === 1 ? `Uguale a un'altra proposta qui sotto (${numeri(altre)})` : `Uguale ad altre ${altre.length} proposte qui sotto (${numeri(altre)})`, gesto: null };
    }
    const maiuscola = p.text !== ps[g[0]].text ? ' (cambia solo la maiuscola)' : '';
    return { testo: `Uguale alla proposta ${g[0] + 1}${maiuscola} · entra con l'unione`, gesto: null };
  }
  if (ps.some((x, j) => j !== i && (x.sameAs || gruppoDi(ps, j).length > 1))) return { testo: 'Grafia diversa: si decide da sola', gesto: null };
  return null;
}

/** Cosa fa il pulsante pieno per la scheda scelta. */
export type Gesto =
  | { tipo: 'unisci'; voci: number; copie: number[] }
  | { tipo: 'aggiungi' }
  | { tipo: 'chiudi' }
  | null;

export function gestoDi(ps: ProposteCopie[], i: number, tolta: (id: string) => boolean = () => false): Gesto {
  const p = ps[i];
  if (p.sameAs) return rigaUguale(ps, i)?.gesto === 'aggiungi' ? { tipo: 'aggiungi' } : { tipo: 'chiudi' };
  const copie = copieDi(ps, i);
  if (copie.length) return { tipo: 'unisci', voci: vociCheEntrano(ps, i, tolta), copie };
  return null;
}

/** Il testo del pulsante pieno di un'unione. */
export const testoUnisci = (voci: number) => (voci ? `Approva e unisci le copie (${quanteVoci(voci)})` : 'Approva e unisci le copie');

/** Sotto i pulsanti: cosa succede all'unione, in parole. */
export function spiegaUnione(ps: ProposteCopie[], i: number, tolta: (id: string) => boolean = () => false): { testo: string; forte: string }[] {
  const p = ps[i];
  const g = gruppoDi(ps, i);
  const chi = [...new Set(g.flatMap((j) => [ps[j].voice ? ps[j].author : null, ...(ps[j].supporterVoices ?? []).filter((v) => !tolta(v.id)).map((v) => v.by)]).filter((x): x is string => !!x))];
  return [
    { testo: 'Con l\'unione ', forte: '' }, { testo: p.text, forte: 'b' },
    { testo: ` entra${perPaese(p.place)}${chi.length ? ` con le voci di ${elenco(chi)}` : ''}, nella grafia della proposta scelta. ${tutti(g.length)} la vedono approvata.`, forte: '' },
  ];
}

/** Sotto i pulsanti di una copia di una forma già approvata. */
export function spiegaChiudi(p: ProposteCopie): { testo: string; forte: string }[] {
  const tre = (p.sameAs?.voices ?? 0) >= 3;
  return [
    { testo: `Con «Chiudi come copia» non serve un motivo: ${prepA(p.author)} `, forte: '' }, { testo: p.author, forte: '' },
    { testo: ' diciamo che ', forte: '' }, { testo: p.sameAs?.text ?? p.text, forte: 'b' },
    { testo: `${perPaese(p.sameAs?.place ?? p.place)} c'era già${tre ? ', con tre voci' : ''}, e la voce non entra.`, forte: '' },
  ];
}

/** L'avviso sopra i pulsanti per una scheda che è una forma già approvata. */
export function avvisoForma(p: ProposteCopie): { testo: string; forte: string }[] | null {
  const s = p.sameAs;
  if (!s) return null;
  const tre = s.voices >= 3;
  const dove = perPaese(s.place);
  if (tre) {
    return [{ testo: s.text, forte: 'b' }, { testo: `${dove} ha già tre voci, il massimo per un paese.${p.voice ? ` La voce di ${p.author} non può entrare in più.` : ''}`, forte: '' }];
  }
  return [{ testo: s.text, forte: 'b' },
    { testo: `${dove} c'è già, ${conLeVoci(s.voices)}. ${p.voice ? `${p.author} manda la sua: va con quella forma, e la sua proposta si chiude come copia.`
      : haVoci(p) ? `Le voci di chi sostiene la proposta di ${p.author} vanno con quella forma, e la proposta si chiude come copia.` : `La proposta di ${p.author} è un doppione: si chiude come copia.`}`, forte: '' }];
}

/** La riga del riquadro «Fatto» dopo un'unione. */
export function fraseUnione(r: { text: string; place: string | null; voicesAdded: number; voicesOver: number; people: string[] }): string {
  const voci = r.voicesAdded === 0 ? 'senza voci' : r.voicesAdded === 1 ? 'con una voce' : `con ${r.voicesAdded} voci`;
  const fuori = r.voicesOver ? ` ${r.voicesOver === 1 ? 'Una voce non è entrata' : `${r.voicesOver} voci non sono entrate`}: ci sono già tre voci.` : '';
  return `${r.text} approvata${perPaese(r.place)} ${voci}: le proposte di ${elenco(r.people)}.${fuori}`;
}
