// SPDX-License-Identifier: AGPL-3.0-or-later
// La scheda «Corso» della revisione: per ogni scheda delle lezioni le forme approvate, e il curatore sceglie con un tocco quella che il corso
// insegna (di nuovo = la toglie). Le altre restano nell'archivio e nell'Atlante. Solo createElement e textContent.
import { api } from './traduci';
import { $, mk, bottone } from './staff';

type Opzione = { unitId: string; proposalId: string; text: string; place: string | null; chosen: boolean; level: 'word' | 'card'; forms: { key: string; label: string; text: string }[] };
type Scheda = {
  card: { unitId: string; kind: string; theme: string; lesson: number; fields: { key: string }[] };
  text: string; options: Opzione[]; toChoose: boolean;
};
type Risposta = { language: string; lesson: number | null; toChoose: number; cards: Scheda[] };

type Filtro = 'tutte' | 'da-scegliere' | 'scelte' | 'senza';
const FILTRI: [Filtro, string][] = [['tutte', 'Tutte'], ['da-scegliere', 'Da scegliere'], ['scelte', 'Scelte'], ['senza', 'Senza forme']];

/** Da scegliere: c'è una forma approvata e nessuna è la scelta del corso (come lo dice il server). */
const daScegliere = (c: Scheda) => [...new Set(c.options.map((o) => o.unitId))].some((u) => !c.options.some((o) => o.unitId === u && o.chosen));
const scelta = (c: Scheda) => c.options.some((o) => o.chosen);
const passa = (c: Scheda, f: Filtro) => f === 'tutte' || (f === 'da-scegliere' ? daScegliere(c) : f === 'scelte' ? scelta(c) : c.options.length === 0);

const SVG = 'http://www.w3.org/2000/svg';
function spunta() {
  const s = document.createElementNS(SVG, 'svg');
  for (const [k, v] of Object.entries({ width: '14', height: '14', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '2.6', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' })) s.setAttribute(k, v);
  const p = document.createElementNS(SVG, 'path');
  p.setAttribute('d', 'm5 12.5 4.5 4.5L19 7.5');
  s.append(p);
  return s;
}

export async function vistaCorso(o: { lingua: string; lezione: string | null; fail: (m: string) => void; entra: () => void; avviso?: string }) {
  const box = $('v-corso');
  const p = new URLSearchParams({ language: o.lingua });
  if (o.lezione) p.set('lesson', o.lezione);
  const r = await api<Risposta>('/v1/review/course?' + p);
  if (r.status === 401) { o.entra(); return; }
  if (r.status === 403) { o.fail('Questa pagina è per i curatori di questa lingua.'); return; }
  if (!r.ok) { o.fail('Non riesco a leggere le schede del corso. Riprova fra poco.'); return; }
  o.fail(o.avviso ?? '');          // dopo un ricaricamento l'avviso che l'ha causato resta leggibile
  box.hidden = false;
  const schede = r.data.cards;
  let filtro: Filtro = 'tutte';
  const lezioni = [...new Set(schede.map((c) => c.card.lesson))].sort((a, b) => a - b);

  async function scegli(c: Scheda, opz: Opzione) {
    // Di nuovo sulla forma scelta = toglie la scelta.
    const proposalId = opz.chosen ? null : opz.proposalId;
    const r2 = await api('/v1/review/course/choice', { method: 'PUT', body: { language: o.lingua, unitId: opz.unitId, proposalId } });
    if (!r2.ok) {
      const dati = r2.data as { error?: string } | null;
      if (dati?.error === 'not_approved') {
        void vistaCorso({ ...o, avviso: 'Questa forma non è più approvata: la scelta non vale. Ho ricaricato l\'elenco.' });
      } else o.fail('Non sono riuscito a salvare la scelta. Riprova.');
      return;
    }
    o.fail('');
    for (const x of c.options) if (x.unitId === opz.unitId) x.chosen = proposalId !== null && x.proposalId === proposalId;
    c.toChoose = daScegliere(c);
    disegna();
  }

  function chip(c: Scheda, opz: Opzione, doppio: boolean) {
    const tabella = opz.level === 'card' && c.card.fields.length > 0;
    const b = mk('button', 'co-chip' + (opz.chosen ? ' si' : '') + (tabella ? ' tab' : ''));
    b.type = 'button';
    b.setAttribute('aria-pressed', String(opz.chosen));
    if (opz.chosen) b.append(spunta());
    b.append(opz.text);
    if (doppio && opz.place) b.append(mk('small', '', ` · ${opz.place}`));
    b.addEventListener('click', () => void scegli(c, opz));
    return b;
  }

  function riga(c: Scheda) {
    const li = mk('li', '', mk('span', 'it', c.text));
    if (!c.options.length) { li.append(mk('span', 'co-manca', 'Nessuna forma ancora')); return li; }
    const celle = mk('div');
    const gruppi = [c.options.filter((x) => x.level === 'word'), c.options.filter((x) => x.level === 'card')];
    for (const g of gruppi) {
      if (!g.length) continue;
      const chips = mk('span', 'co-chips');
      for (const opz of g) chips.append(chip(c, opz, g.filter((x) => x.text.toLowerCase() === opz.text.toLowerCase()).length > 1));
      celle.append(chips);
    }
    celle.style.display = 'flex';
    celle.style.flexDirection = 'column';
    celle.style.gap = '8px';
    li.append(celle);
    return li;
  }

  function disegna() {
    box.textContent = '';
    const filtri = mk('div', 'filtri');
    filtri.style.marginTop = '20px';
    filtri.setAttribute('role', 'group');
    filtri.setAttribute('aria-label', 'Mostra');
    for (const [k, t] of FILTRI) {
      const b = bottone('filtro', t, () => { filtro = k; disegna(); });
      b.setAttribute('aria-pressed', String(k === filtro));
      b.append(mk('b', '', String(schede.filter((c) => passa(c, k)).length)));
      filtri.append(b);
    }
    box.append(filtri, mk('p', 'co-sotto', `${lezioni.length === 1 ? `Lezione ${lezioni[0]}` : `Lezioni ${lezioni.join(', ')}`}. Tocca la forma che il corso deve insegnare. Le altre restano nell'archivio.`));
    const viste = schede.filter((c) => passa(c, filtro));
    if (!viste.length) { box.append(mk('p', 'piccolo', 'Niente da mostrare con questo filtro.')); return; }
    // I temi nell'ordine della lezione; i verbi in cima, le frasi in fondo.
    const temi = [...new Set(viste.map((c) => c.card.theme))];
    const peso = (t: string) => { const k = viste.find((c) => c.card.theme === t)!.card.kind; return k === 'verb' ? 0 : k === 'phrase' ? 2 : 1; };
    temi.sort((a, b) => peso(a) - peso(b));
    for (const t of temi) {
      box.append(mk('h2', 'co-tema', t));
      const ul = mk('ul', 'co-scelte');
      for (const c of viste.filter((x) => x.card.theme === t)) ul.append(riga(c));
      box.append(ul);
    }
  }
  disegna();
}
