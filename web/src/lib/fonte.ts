// SPDX-License-Identifier: AGPL-3.0-or-later
// L'attribuzione delle forme importate (CC BY-SA 4.0): fonte con il collegamento alla voce, licenza, stato della revisione.
// Solo createElement e textContent.
import '../styles/fonte.css';
import { impostaHref } from './indirizzo-sicuro';

export type Credito = { license: string; sources: { name: string; url: string | null }[]; reviewed: boolean };

export const LICENZA = 'CC BY-SA 4.0';
const LICENZA_URL = 'https://creativecommons.org/licenses/by-sa/4.0/deed.it';

/** Lo stato della revisione, da scrivere: il volume (licenza riservata) è già rivisto alla fonte, nessun curatore l'ha «corretto». */
const stato = (c: Credito) => (!c.reviewed ? 'Non ancora rivista da un curatore.' : c.license === 'riservata' ? 'Rivista.' : 'Corretta da un curatore.');
export { stato as statoRevisione };

export const libera = (c: Credito | null | undefined): c is Credito => c?.license === LICENZA;
/** «Wikizionario italiano, voce «abà» (…)» → «Wikizionario italiano». */
const corto = (nome: string) => nome.split(',')[0];
export const nomiFonti = (c: Credito) => [...new Set(c.sources.map((s) => corto(s.name)))].join(' e ');

function collegamento(testo: string, href: string) {
  const a = document.createElement('a');
  a.textContent = testo;
  impostaHref(a, href);
  a.rel = 'noopener';
  return a;
}

/** «Fonte: Wikizionario italiano · CC BY-SA 4.0 · non ancora rivista». `estesa` scrive anche voce e senso. */
export function rigaFonte(c: Credito, estesa = false) {
  const riga = document.createElement('span');
  riga.className = 'credito';
  riga.append(c.sources.length > 1 ? 'Fonti: ' : 'Fonte: ');
  c.sources.forEach((s, i) => {
    if (i) riga.append(estesa ? '; ' : ', ');
    const nome = estesa ? s.name : corto(s.name);
    if (!s.url) return riga.append(nome);
    const a = collegamento(nome, s.url);
    a.title = s.name;
    riga.append(a);
  });
  riga.append(' · ', collegamento(c.license, LICENZA_URL), ` · ${!c.reviewed ? 'non ancora rivista' : c.license === 'riservata' ? 'rivista' : 'corretta da un curatore'}`);
  return riga;
}

/** Dove non c'è spazio per una riga a forma: un rimando solo, e solo se ci sono forme da Wikimedia. */
export function notaFonti(p: HTMLElement, forme: { credit?: Credito | null }[], opts: { libere?: boolean } = {}) {
  const ci = (opts.libere ?? true) && forme.some((f) => libera(f.credit));
  // Le forme del volume a licenza riservata si citano sempre, una riga per fonte (tre al massimo; oltre, il volume una volta sola).
  const testi = [...new Set(forme.flatMap((f) => (f.credit?.license === 'riservata' ? [testoRiservato(f.credit)] : [])))];
  const righe = testi.length > 3 ? [...new Set(forme.flatMap((f) => (f.credit?.license === 'riservata' ? [testoRiservato({ ...f.credit, sources: f.credit.sources.map((s) => ({ ...s, name: senzaPagina(s.name) })) })] : [])))] : testi;
  p.hidden = !ci && !righe.length;
  if (p.hidden) return;
  p.replaceChildren(...(ci ? [`Diverse forme vengono da Wikizionario (${LICENZA}) e non sono ancora riviste: la fonte di ognuna è nella pagina della parola. Fonti e licenze in `,
    collegamento('Dati aperti', '/dati-aperti/'), '.'] : []), ...righe.map((t) => elemento('span', 'fonte-r', t)));
}

/** Materiale di un volume di proprietà riservata: si dice da dove viene e che non è sotto CC BY-SA. */
export const riservato = (forme: { credit?: Credito | null }[]) => forme.map((f) => f.credit).find((c) => c?.license === 'riservata') ?? null;
/**
 * La forma breve di una riga: «Bellieni, p. 72». Il titolo, gli autori e il permesso stanno nella «i» e, una volta per pagina,
 * nella riga `.fonte-una` (rigaFonteUna): sulle righe ripetute non si scrivono mai.
 */
export function fonteBreve(c: Credito) {
  const pagine = [...new Set(c.sources.map((s) => /pagin[ae] (.+?)(?:,|$)/.exec(s.name)?.[1]).filter((x): x is string => !!x))];
  const nome = c.license === 'riservata' ? 'Bellieni' : nomiFonti(c);
  if (!pagine.length) return nome;
  return `${nome}, ${pagine.length > 1 || /\D/.test(pagine[0]) ? 'pp.' : 'p.'} ${pagine.join(' e ')}`;
}
export const PERMESSO = 'con il permesso dell’Istituto Bellieni, non CC BY-SA';
export const testoRiservato = (c: Credito) => `Fonte: ${c.sources.map((s) => s.name).join('; ')} · ${PERMESSO}`;

// ---- la fonte detta una volta, e la «i» di ogni riga -------------------------------------------------------------
// CC BY-SA chiede l'attribuzione «ragionevole per il mezzo»: una riga sopra l'elenco quando la fonte è la stessa per tutti, e per ogni
// riga la «i» col foglietto della fonte esatta. Per le fonti a licenza riservata (il volume del sassarese) la fonte resta anche su ogni riga.

export const NUMERI = ['', '', 'due', 'tre', 'quattro', 'cinque', 'sei', 'sette', 'otto', 'nove', 'dieci'];
const senzaCampo = (nome: string) => nome.replace(/, campo .*$/, '');
const senzaPagina = (nome: string) => senzaCampo(nome).replace(/, pagina .*$/, '');

function elemento<K extends keyof HTMLElementTagNameMap>(tag: K, cls = '', testo = '') {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (testo) e.textContent = testo;
  return e;
}

/** Il nome della fonte uguale per tutte le forme (senza il campo, e se serve senza la pagina), o null se le fonti sono diverse. */
export function fonteUguale(crediti: (Credito | null | undefined)[]): { nome: string; licenza: string } | null {
  if (!crediti.length || crediti.some((c) => !c || c.sources.length === 0)) return null;
  const tutti = crediti as Credito[];
  if (new Set(tutti.map((c) => c.license)).size !== 1) return null;
  for (const taglia of [senzaCampo, senzaPagina]) {
    const nomi = new Set(tutti.map((c) => c.sources.map((s) => taglia(s.name)).join('; ')));
    if (nomi.size === 1) return { nome: [...nomi][0], licenza: tutti[0].license };
  }
  return null;
}

/**
 * «Fonte delle tre forme: Wikizionario sardo in Incubator, pagina «domo» · CC BY-SA 4.0 · il paese non è indicato.»
 * Null se la fonte non è la stessa per tutte, o se non per tutte c'è una fonte: resta solo la «i» di ogni riga.
 */
export function rigaFonteUna(forme: { credit?: Credito | null; place?: string | null }[], opts: { intro?: string; aiuto?: string } = {}) {
  const { aiuto = 'La i di ogni riga dice il campo da cui viene.' } = opts;
  const u = fonteUguale(forme.map((f) => f.credit));
  if (!u) return null;
  const n = forme.length;
  const [primo, ...resto] = u.nome.split(', ');
  const p = elemento('p', 'fonte-una');
  p.append(opts.intro ?? (n === 1 ? 'Fonte della forma: ' : `Fonte delle ${NUMERI[n] || n} forme: `), Object.assign(elemento('b'), { textContent: primo }), resto.length ? `, ${resto.join(', ')}` : '');
  p.append(' · ', u.licenza === LICENZA ? collegamento(LICENZA, LICENZA_URL) : u.licenza === 'riservata' ? PERMESSO : u.licenza);
  if (forme.every((f) => !f.place)) p.append(' · il paese non è indicato');
  p.append('. ', aiuto);
  return p;
}

/**
 * Il ripiego di `rigaFonteUna`, e la regola che non ha eccezioni: dove compare una forma a licenza riservata (il volume del sassarese) la frase
 * del permesso sta almeno una volta nel testo visibile, mai solo nella «i» chiusa. Con licenze miste, forme senza credito o fonti diverse
 * dice: «Alcune forme: standard ortografico del sassarese, con il permesso dell’Istituto Bellieni, non CC BY-SA.»
 * Null se tra i crediti non ce n'è uno riservato.
 */
export function permessoSePresente(crediti: (Credito | null | undefined)[]) {
  const riservati = crediti.filter((c): c is Credito => c?.license === 'riservata');
  if (!riservati.length) return null;
  const nomi = [...new Set(riservati.flatMap((c) => c.sources.map((s) => senzaPagina(s.name))))];
  const p = elemento('p', 'fonte-una');
  p.append(`${riservati.length === crediti.length ? 'Fonte' : 'Alcune forme'}: ${nomi.join('; ') || 'standard ortografico del sassarese'}, ${PERMESSO}.`);
  return p;
}

/** `rigaFonteUna`, o il permesso se la riga unica non c'è (o non lo dice) e tra i crediti `tutti` (le forme, se non si dice altro) ce n'è uno riservato. */
export function rigaFonteUnaOPermesso(forme: { credit?: Credito | null; place?: string | null }[], opts: { intro?: string; aiuto?: string; tutti?: (Credito | null | undefined)[] } = {}) {
  const tutti = opts.tutti ?? forme.map((f) => f.credit);
  const una = rigaFonteUna(forme, opts);
  if (una && !(tutti.some((c) => c?.license === 'riservata') && !una.textContent?.includes(PERMESSO))) return una;
  return permessoSePresente(tutti);
}

let apertaInfo: { box: HTMLElement; btn: HTMLButtonElement; pop: HTMLElement } | null = null;
function chiudiInfo(rimetti = false) {
  const a = apertaInfo;
  apertaInfo = null;
  if (!a) return;
  a.pop.hidden = true;
  a.box.classList.remove('aperta');
  a.btn.setAttribute('aria-expanded', 'false');
  if (rimetti) a.btn.focus();
}
document.addEventListener('click', (e) => { if (apertaInfo && !apertaInfo.box.contains(e.target as Node)) chiudiInfo(); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && apertaInfo) { e.stopPropagation(); chiudiInfo(true); } });

/**
 * La «i» di una riga: un tasto che apre un foglietto con la fonte esatta (pagina del libro, campo e collegamento di Wikizionario).
 * `senzaPaese`: la fonte non dice il paese. Si chiude con Esc, con un clic fuori o con un secondo clic.
 */
export function infoFonte(da: Credito | Credito[], opts: { senzaPaese?: boolean; etichetta?: string } = {}) {
  const box = elemento('span', 'fonte-i');
  const btn = elemento('button', 'fonte-i-b', 'i');
  btn.type = 'button';
  btn.setAttribute('aria-expanded', 'false');
  btn.setAttribute('aria-label', opts.etichetta ?? 'Da dove viene');
  const pop = elemento('div', 'fonte-pop');
  pop.hidden = true;
  pop.setAttribute('role', 'group');
  pop.setAttribute('aria-label', 'Fonte');
  // Tutti i crediti della riga (una forma può averne più d'uno): se uno è riservato il foglietto dice il permesso.
  const crediti = (Array.isArray(da) ? da : [da]).filter((c, i, v) => v.findIndex((x) => JSON.stringify(x) === JSON.stringify(c)) === i);
  for (const c of crediti) {
    const licenza = c.license === LICENZA ? `Licenza ${LICENZA}.` : c.license === 'riservata' ? `Con il permesso dell’Istituto Bellieni, non CC BY-SA.` : `Licenza ${c.license}.`;
    pop.append(elemento('p', '', `${c.sources.map((s) => s.name).join('; ')}. ${licenza}${opts.senzaPaese ? ' Il paese non è indicato.' : ''}`));
    pop.append(elemento('p', '', stato(c)));
    for (const s of c.sources) {
      if (!s.url) continue;
      const a = collegamento('Apri la pagina originale ↗', s.url);
      a.target = '_blank';
      pop.append(a);
    }
  }
  btn.addEventListener('click', (e) => {
    e.stopPropagation();
    const era = apertaInfo?.btn === btn;
    chiudiInfo();
    if (era) return;
    pop.hidden = false;
    box.classList.add('aperta');
    btn.setAttribute('aria-expanded', 'true');
    apertaInfo = { box, btn, pop };
  });
  box.append(btn, pop);
  return box;
}

/** «Non ancora rivista»: segna l'eccezione, cioè una forma importata che nessun curatore ha ancora controllato. */
export const nonRivista = (c: Credito | null | undefined) => (c && !c.reviewed ? elemento('span', 'non-rivista', 'Non ancora rivista') : null);
