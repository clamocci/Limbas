// SPDX-License-Identifier: AGPL-3.0-or-later
// Ascoltare le voci: un solo audio alla volta in tutta la pagina. Il tondo con ▶ (mockup .ascolta) e il lettore
// grande della revisione (mockup .lettore). Solo createElement: niente HTML dal server.
import '../styles/ascolta.css';

const SVG = 'http://www.w3.org/2000/svg';
const ALTEZZE = [4, 9, 16, 22, 14, 8, 18, 24, 12, 6, 15, 21, 10, 5, 13, 19, 9, 4, 7, 3, 3, 3, 3, 3];
// Il disegno del lettore della revisione: non è la forma d'onda vera.
const ALTEZZE_REVISIONE = [6, 10, 16, 22, 14, 9, 18, 26, 20, 12, 7, 15, 21, 24, 13, 8, 17, 22, 11, 6, 4, 3, 3, 3];

export const indirizzoVoce = (id: string) => `/api/v1/voices/${id}/audio`;
export const indirizzoLettura = (id: string) => `/api/v1/culture/readings/${id}/audio`;
const orario = (secondi: number) => `${Math.floor(secondi / 60)}:${String(secondi % 60).padStart(2, '0')}`;
export const durata = (secondi: number) => orario(Math.max(1, Math.round(secondi)));
/** Il contatore mentre si registra: parte da 0:00. */
export const contatore = (secondi: number) => orario(Math.floor(secondi));

export function icona(tipo: 'play' | 'pausa') {
  const s = document.createElementNS(SVG, 'svg');
  for (const [k, v] of Object.entries({ width: '11', height: '11', viewBox: '0 0 12 12', 'aria-hidden': 'true' })) s.setAttribute(k, v);
  const forme = tipo === 'play' ? [['path', { d: 'M2.5 1v10l8-5z' }]] as const
    : [['rect', { x: '2', y: '1', width: '3', height: '10' }], ['rect', { x: '7', y: '1', width: '3', height: '10' }]] as const;
  for (const [tag, attr] of forme) {
    const e = document.createElementNS(SVG, tag);
    for (const [k, v] of Object.entries({ ...attr, fill: 'currentColor' })) e.setAttribute(k, v as string);
    s.append(e);
  }
  return s;
}

/** Le barrette del mockup: `accese` quante colorate, `alte` se disegnate o piatte. */
export function barre(accese: number, colore: string, alte = true, altezze = ALTEZZE) {
  const box = document.createElement('span');
  box.className = 'barre';
  box.setAttribute('aria-hidden', 'true');
  altezze.forEach((h, i) => {
    const b = document.createElement('i');
    b.style.height = `${alte ? h : 3}px`;
    b.style.background = i < accese ? colore : '#DFD8CD';
    box.append(b);
  });
  return box;
}

// ---- un solo suono alla volta -----------------------------------------------------------------
let corrente: { audio: HTMLAudioElement; spento: () => void } | null = null;

export function ferma() {
  const c = corrente;
  corrente = null;
  if (c) { c.audio.pause(); c.spento(); }
}

/** Suona `src`; se sta già suonando da questo tasto, ferma. `acceso(true|false)` aggiorna il disegno. */
export function suona(chi: HTMLElement, src: string, acceso: (si: boolean) => void, velocita = 1, guasto?: () => void) {
  if (chi.dataset.suona) { ferma(); return; }
  ferma();
  const audio = new Audio(src);
  audio.playbackRate = velocita;
  const spento = () => { delete chi.dataset.suona; acceso(false); };
  chi.dataset.suona = '1';
  acceso(true);
  corrente = { audio, spento };
  const fine = () => { if (corrente?.audio === audio) ferma(); };
  audio.addEventListener('ended', fine);
  audio.play().catch(() => { fine(); guasto?.(); });
}

/** «Ascolta la lettura · 1:24»: il tondo delle voci, per la registrazione di una poesia. */
export function tastoLettura(id: string, secondi: number) {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = 'ascolta';
  const tondo = document.createElement('span');
  tondo.className = 'tondo';
  tondo.append(icona('play'));
  b.append(tondo, `Ascolta la lettura · ${durata(secondi)}`);
  b.addEventListener('click', () => suona(b, indirizzoLettura(id), (si) => { b.classList.toggle('suona', si); tondo.replaceChildren(icona(si ? 'pausa' : 'play')); }));
  return b;
}

/** Il tondo con il paese accanto (mockup della pagina di una parola e della storia). */
export function tastoVoce(id: string, paese: string, testo: string = paese) {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = 'ascolta';
  b.setAttribute('aria-label', `Ascolta la voce da ${paese}`);
  const tondo = document.createElement('span');
  tondo.className = 'tondo';
  tondo.append(icona('play'));
  b.append(tondo);
  if (testo) b.append(testo);
  b.addEventListener('click', (e) => {
    e.stopPropagation();
    suona(b, indirizzoVoce(id), (si) => { b.classList.toggle('suona', si); tondo.replaceChildren(icona(si ? 'pausa' : 'play')); });
  });
  return b;
}

/** Il lettore della scheda di revisione: tasto grande, barrette, durata, «Normale»/«Lenta». */
export function lettore(id: string, secondi: number, paese: string) {
  const box = document.createElement('div');
  box.className = 'lettore';
  const play = document.createElement('button');
  play.type = 'button';
  play.className = 'play';
  play.setAttribute('aria-label', `Ascolta la voce da ${paese}`);
  play.append(icona('play'));
  const tempo = document.createElement('span');
  tempo.className = 'tempo';
  tempo.textContent = durata(secondi);
  const lenta = document.createElement('span');
  lenta.className = 'velocita';
  lenta.setAttribute('role', 'group');
  lenta.setAttribute('aria-label', 'Velocità');
  let velocita = 1;
  const tasti = ([['Normale', 1], ['Lenta', 0.7]] as const).map(([nome, v]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = nome;
    b.setAttribute('aria-pressed', String(v === 1));
    b.addEventListener('click', () => {
      velocita = v;
      tasti.forEach((t) => t.setAttribute('aria-pressed', String(t === b)));
      if (play.dataset.suona) { ferma(); play.click(); }
    });
    lenta.append(b);
    return b;
  });
  play.addEventListener('click', () => suona(play, indirizzoVoce(id), (si) => play.replaceChildren(icona(si ? 'pausa' : 'play')), velocita));
  box.append(play, barre(ALTEZZE_REVISIONE.length, '#3A362F', true, ALTEZZE_REVISIONE), tempo, lenta);
  return box;
}
