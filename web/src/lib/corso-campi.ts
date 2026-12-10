// SPDX-License-Identifier: AGPL-3.0-or-later
// Le schede dei corsi con più forme (verbo, nome, aggettivo): un solo componente a caselle, usato da chi traduce (UnaAllaVolta)
// e dal curatore che corregge (revisione). Solo createElement e textContent: niente di ciò che arriva dal server passa da innerHTML.
import { checkWord, errorMessage } from './traduci';

/** Il verbo usato, all'infinito: sta fra le forme con questa chiave. */
export const INF = 'inf';
/** L'errore che non riguarda una casella sola (nessuna casella piena). */
export const INTERA = '_';

export type CampoCorso = { key: string; label: string; hint: string | null; example: string | null };
export type FormaScritta = { key: string; label: string; text: string };
export type SchedaCorso = {
  unitId: string; wordUnitId: string | null; kind: string; theme: string; lesson: number; tense: string | null; situation: string | null;
  fields: CampoCorso[]; base?: string | null; known?: { text: string; place: string | null }[];
};

/** Una scheda ha più caselle: verbi, nomi e aggettivi. Le parole che non cambiano e le frasi usano la casella unica di sempre. */
export const haCampi = (c: Pick<SchedaCorso, 'fields'> | null | undefined): c is SchedaCorso => !!c && c.fields.length > 0;

const NUMERI = ['', 'una', 'due', 'tre', 'quattro', 'cinque', 'sei', 'sette', 'otto', 'nove', 'dieci'];
/** «Approva», o «Approva tutte e sei» col numero delle forme piene. */
export const approvaTutte = (n: number) => (n <= 1 ? 'Approva' : `Approva tutte e ${NUMERI[n] || n}`);
export const approvaTutteMin = (n: number) => approvaTutte(n).toLowerCase();

function mk<K extends keyof HTMLElementTagNameMap>(tag: K, cls?: string, text?: string): HTMLElementTagNameMap[K] {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
}

/** Un testo con `*verbo*` in grassetto: l'esempio di una persona. */
function conGrassetto(el: HTMLElement, testo: string) {
  el.textContent = '';
  testo.split(/\*([^*]+)\*/).forEach((pezzo, i) => { if (!pezzo) return; if (i % 2) el.append(mk('b', undefined, pezzo)); else el.append(pezzo); });
}

/** La frase per un errore di una casella. */
export function messaggioCasella(key: string, codice: string, parolaIt: string, testo: string): string {
  if (key === INF && codice === 'empty') return 'Scrivi il verbo, all\'infinito.';
  if (key === INTERA && codice === 'empty') return 'Scrivi almeno una forma: le altre possono restare vuote.';
  if (codice === 'empty') return 'Scrivi la forma, oppure lasciala vuota.';
  return errorMessage(codice, parolaIt, testo, true);
}

export type OpzioniCampi = {
  scheda: SchedaCorso;
  /** L'italiano della scheda, per i messaggi. */
  parolaIt: string;
  /** Le forme già scritte (la correzione del curatore). */
  iniziali?: Record<string, string>;
  /** Il verbo usato: se manca (o dopo «Io uso un altro verbo») compare la casella del verbo. */
  verbo?: string | null;
  /** Il verbo si vede subito (correzione). */
  verboAperto?: boolean;
  aiuto?: string;
  cambiato?: () => void;
  /** Invio sull'ultima casella. */
  fine?: () => void;
};

export type Campi = {
  /** Il verbo (se serve), le caselle e il suggerimento: sta a destra, dov'era la casella unica. */
  radice: HTMLElement;
  /** Le forme scritte (spazi tolti), vuote comprese; `inf` solo per i verbi. */
  leggi(): Record<string, string>;
  /** Quante caselle dei campi sono piene. */
  piene(): number;
  /** C'è almeno una casella piena e nessun errore sulle piene. */
  valido(): boolean;
  /** Mostra gli errori del server (chiave → codici). */
  mostra(errori: Record<string, string[]>): void;
  primo(): void;
};

/** Le caselle di una scheda: una riga per forma, con la persona o l'articolo e un esempio o un suggerimento. */
export function creaCampi(o: OpzioniCampi): Campi {
  const { scheda } = o;
  const verbo = scheda.kind === 'verb';
  const radice = mk('div', 'co-campi');
  const inputs = new Map<string, HTMLInputElement>();
  const errori = new Map<string, HTMLElement>();

  const casella = (key: string, nome: string, valore: string) => {
    const i = mk('input');
    i.type = 'text';
    i.autocomplete = 'off';
    i.spellcheck = false;
    i.maxLength = 80;
    i.setAttribute('autocapitalize', 'none');
    i.setAttribute('autocorrect', 'off');
    i.setAttribute('enterkeyhint', 'next');
    i.setAttribute('aria-label', nome);
    i.dataset.chiave = key;
    i.value = valore;
    inputs.set(key, i);
    return i;
  };

  // La casella del verbo: subito se non c'è un verbo della lingua, oppure dopo «Io uso un altro verbo».
  let verboBox: HTMLElement | null = null;
  if (verbo) {
    verboBox = mk('div', 'co-verbo');
    const et = mk('label', 'etichetta', 'Il verbo, all\'infinito');
    const inf = casella(INF, 'Il verbo, all\'infinito', o.iniziali?.[INF] ?? o.verbo ?? '');
    inf.className = 'campo';
    inf.placeholder = 'es. mandigare';
    inf.id = 'co-verbo-casella';
    et.htmlFor = inf.id;
    const err = mk('p', 'co-err');
    err.hidden = true;
    errori.set(INF, err);
    verboBox.append(et, inf, err);
    verboBox.hidden = !(o.verboAperto || !o.verbo);
    radice.append(verboBox);
  }

  const lista = mk('ul', 'co-righe');
  for (const c of scheda.fields) {
    const li = mk('li');
    const it = mk('span', 'co-it', c.label);
    const sotto = c.example ?? c.hint;
    if (sotto) { const s = mk('small'); conGrassetto(s, sotto); it.append(s); }
    const i = casella(c.key, c.hint ? `${c.label}, ${c.hint}` : c.label, o.iniziali?.[c.key] ?? '');
    const err = mk('p', 'co-err');
    err.hidden = true;
    errori.set(c.key, err);
    li.append(it, i, err);
    lista.append(li);
  }
  radice.append(lista);
  const generale = mk('p', 'co-err');
  generale.hidden = true;
  errori.set(INTERA, generale);
  radice.append(generale);
  if (o.aiuto) radice.append(mk('p', 'co-sotto', o.aiuto));

  const ordine = [...scheda.fields.map((f) => f.key)];
  const valoreDi = (k: string) => (inputs.get(k)?.value ?? '').trim();
  const mostraUno = (k: string, msg: string) => {
    const e = errori.get(k);
    if (e) { e.textContent = msg; e.hidden = !msg; }
    inputs.get(k)?.classList.toggle('sbagliata', !!msg);
    inputs.get(k)?.setAttribute('aria-invalid', String(!!msg));
  };
  /** Gli errori che si vedono mentre si scrive: solo sulle caselle piene. */
  const controlla = () => {
    let ok = true;
    for (const k of [...ordine, ...(verbo ? [INF] : [])]) {
      const v = valoreDi(k);
      const codici = v ? checkWord(v) : [];
      mostraUno(k, codici.length ? messaggioCasella(k, codici[0], o.parolaIt, v) : '');
      if (codici.length) ok = false;
    }
    mostraUno(INTERA, '');
    return ok;
  };
  const dopo = () => { const ok = controlla(); void ok; o.cambiato?.(); };
  for (const [k, i] of inputs) {
    i.addEventListener('input', dopo);
    i.addEventListener('keydown', (e) => {
      if (e.key !== 'Enter' || e.ctrlKey || e.metaKey || e.altKey || e.isComposing) return;
      e.preventDefault();
      const tutte = [...(verbo && !verboBox?.hidden ? [INF] : []), ...ordine];
      const n = tutte.indexOf(k);
      const prossima = inputs.get(tutte[n + 1]);
      if (prossima) prossima.focus(); else o.fine?.();
    });
  }

  return {
    radice,
    leggi() {
      const r: Record<string, string> = {};
      for (const k of ordine) r[k] = valoreDi(k);
      if (verbo) r[INF] = valoreDi(INF);
      return r;
    },
    piene: () => ordine.filter((k) => valoreDi(k)).length,
    valido() {
      return ordine.some((k) => valoreDi(k)) && [...ordine, ...(verbo ? [INF] : [])].every((k) => !valoreDi(k) || checkWord(valoreDi(k)).length === 0);
    },
    mostra(e) {
      for (const k of [...ordine, INF, INTERA]) mostraUno(k, '');
      let primo: string | null = null;
      for (const [k, codici] of Object.entries(e)) {
        if (!codici.length) continue;
        mostraUno(k, messaggioCasella(k, codici[0], o.parolaIt, valoreDi(k)));
        if (k === INF && verboBox) verboBox.hidden = false;
        primo ??= k;
      }
      if (primo && primo !== INTERA) inputs.get(primo)?.focus();
    },
    primo() { (inputs.get(verbo && !verboBox!.hidden && !valoreDi(INF) ? INF : ordine[0]))?.focus(); },
  };
}

/** Il pulsante «Io uso un altro verbo» apre la casella del verbo: la riga di sinistra sa dove sta. */
export function mostraCasellaVerbo(c: Campi) {
  const box = c.radice.querySelector<HTMLElement>('.co-verbo');
  if (!box) return;
  box.hidden = false;
  box.querySelector<HTMLInputElement>('input')?.focus();
}

/** «Una persona: forma»: le forme di una proposta, a righe (chi traduce le legge, il curatore le decide). */
export function righeForme(forme: FormaScritta[], verboDellaLingua: string | null): HTMLElement {
  const box = mk('div');
  const inf = forme.find((f) => f.key === INF);
  // Se il verbo usato non è quello della lingua si deve leggere.
  if (inf && inf.text.toLowerCase() !== (verboDellaLingua ?? '').toLowerCase()) {
    const p = mk('p', 'co-verbo-usato', 'Verbo: ');
    p.append(mk('i', undefined, inf.text));
    box.append(p);
  }
  const ul = mk('ul', 'co-righe co-forme-prop');
  for (const f of forme.filter((x) => x.key !== INF)) {
    const li = mk('li');
    li.append(mk('span', 'co-it', f.label), mk('span', 'co-forma', f.text));
    ul.append(li);
  }
  box.append(ul);
  return box;
}
