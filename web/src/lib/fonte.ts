// SPDX-License-Identifier: AGPL-3.0-or-later
// L'attribuzione delle forme importate (CC BY-SA 4.0): fonte con il collegamento alla voce, licenza, stato della revisione.
// Solo createElement e textContent.

export type Credito = { license: string; sources: { name: string; url: string | null }[]; reviewed: boolean };

export const LICENZA = 'CC BY-SA 4.0';
const LICENZA_URL = 'https://creativecommons.org/licenses/by-sa/4.0/deed.it';

export const libera = (c: Credito | null | undefined): c is Credito => c?.license === LICENZA;
/** «Wikizionario italiano, voce «abà» (…)» → «Wikizionario italiano». */
const corto = (nome: string) => nome.split(',')[0];
export const nomiFonti = (c: Credito) => [...new Set(c.sources.map((s) => corto(s.name)))].join(' e ');

function collegamento(testo: string, href: string) {
  const a = document.createElement('a');
  a.textContent = testo;
  a.href = href;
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
  riga.append(' · ', collegamento(c.license, LICENZA_URL), ` · ${c.reviewed ? 'corretta da un curatore' : 'non ancora rivista'}`);
  return riga;
}

/** Dove non c'è spazio per una riga a forma: un rimando solo, e solo se ci sono forme da Wikimedia. */
export function notaFonti(p: HTMLElement, forme: { credit?: Credito | null }[]) {
  const ci = forme.some((f) => libera(f.credit));
  p.hidden = !ci;
  if (!ci) return;
  p.replaceChildren(`Diverse forme vengono da Wikizionario (${LICENZA}) e non sono ancora riviste. La voce originale è nella pagina di ogni parola; fonti e licenze in `,
    collegamento('Dati aperti', '/dati-aperti/'), '.');
}

/** Materiale di un volume di proprietà riservata: si dice da dove viene e che non è sotto CC BY-SA. */
export const riservato = (forme: { credit?: Credito | null }[]) => forme.map((f) => f.credit).find((c) => c?.license === 'riservata') ?? null;
export const testoRiservato = (c: Credito) => `Fonte: ${c.sources.map((s) => s.name).join('; ')} · proprietà riservata, non CC BY-SA`;
