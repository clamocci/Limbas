// SPDX-License-Identifier: AGPL-3.0-or-later
// La scheda «Numeri» dell'Amministrazione: una pagina sola a sezioni, una dopo l'altra, con un indice in cima.
// Niente seconda barra di linguette. Il periodo è uno per tutta la scheda e sta nell'indirizzo (`periodo=7g|30g|12m`);
// il dettaglio di una persona sta dentro «Revisori» (`revisore=<id>`). Per aggiungere una sezione (visite, ricerche, provenienza…)
// basta una voce in SEZIONI: una funzione che legge, una che disegna.
import { entra, mk } from './staff';
import { barraPeriodo, riga, periodoValido, type Letto, type Periodo } from './numeri';
import { disegnaContributi, leggiMetriche } from './numeri-contributi';
import { disegnaDettaglio, disegnaElenco, leggiDettaglio, leggiElenco } from './numeri-revisori';

const SPENTE = 'Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.';

/** Cosa può rispondere una sezione: i dati da disegnare, o il perché non c'è niente. */
type Esito = { ok: true; disegna: (corpo: HTMLElement) => void } | { ok: false; stato: number; spenta?: boolean; messaggio: string };
type Sezione = { id: string; titolo: string; carica: (p: Periodo) => Promise<Esito> };

type Fallimento = Extract<Letto<unknown>, { ok: false }>;
const guasto = (r: Fallimento): Esito => ({ ok: false, stato: r.stato, messaggio: 'Non riesco a leggere questi numeri. Riprova fra poco.', spenta: r.stato === 404 && r.errore === 'not_enabled' });

/** Le sezioni della scheda, nell'ordine in cui compaiono. */
const SEZIONI: Sezione[] = [
  {
    id: 'contributi', titolo: 'Contributi',
    async carica(p) {
      const r = await leggiMetriche(p);
      return r.ok ? { ok: true, disegna: (c) => disegnaContributi(c, r.dati, p) } : guasto(r);
    },
  },
  {
    id: 'revisori', titolo: 'Revisori',
    async carica(p) {
      const r = await leggiElenco(p);
      return r.ok ? { ok: true, disegna: (c) => disegnaElenco(c, r.dati, p) } : guasto(r);
    },
  },
];

/** Gli stati che valgono per tutta la scheda (non si può leggere niente): 401 va all'accesso, 403 dice che non si può. */
const fermaTutto = (r: Fallimento, fail: (m: string) => void): boolean => {
  if (r.stato === 401) { entra(); return true; }
  if (r.stato === 403) { fail('Questa pagina è solo per chi amministra.'); return true; }
  return false;
};

export async function avviaNumeri(radice: HTMLElement, fail: (m: string) => void): Promise<void> {
  const url = new URL(location.href);
  let periodo: Periodo = periodoValido(url.searchParams.get('periodo')) ? (url.searchParams.get('periodo') as Periodo) : '30g';
  const revisore = url.searchParams.get('revisore');
  let giro = 0;

  const aggiorna = (p: Periodo) => {
    periodo = p;
    url.searchParams.set('periodo', p);
    history.replaceState(null, '', url);
    void (revisore ? mostraPersona() : mostraTutto());
  };

  // ---- la vista di una persona, dentro «Revisori» ----------------------------------------------------------------------------
  async function mostraPersona() {
    const mio = ++giro;
    radice.textContent = '';
    const indietro = mk('a', 'nr-dietro', '← Tutti i revisori');
    indietro.setAttribute('href', `/amministrazione/?scheda=numeri&periodo=${periodo}#revisori`);
    const testa = mk('div', 'ad-cima', mk('div', '', mk('div', 'occhiello', 'Solo per chi amministra')));
    testa.style.paddingTop = '8px';
    const corpo = mk('div', '', riga('Carico…'));
    radice.append(indietro, testa, barraPeriodo(periodo, aggiorna), corpo);
    const r = await leggiDettaglio(revisore!, periodo);
    if (mio !== giro) return;
    if (!r.ok) {
      if (fermaTutto(r, fail)) return;
      corpo.textContent = '';
      corpo.append(mk('p', 'nm-nota-spenta', r.stato === 404 && r.errore === 'not_enabled' ? SPENTE : r.stato === 404 ? 'Questa persona non risulta fra i revisori.' : 'Non riesco a leggere questi numeri. Riprova fra poco.'));
      return;
    }
    testa.firstElementChild!.append(mk('h2', 'titolo', r.dati.person.displayName));
    corpo.textContent = '';
    disegnaDettaglio(corpo, r.dati, periodo);
  }

  // ---- le sezioni, una dopo l'altra ------------------------------------------------------------------------------------------
  async function mostraTutto() {
    const mio = ++giro;
    radice.textContent = '';
    const indice = mk('nav', 'nm-indice');
    indice.setAttribute('aria-label', 'Sezioni dei numeri');
    const corpi = new Map<string, HTMLElement>();
    const gruppi = SEZIONI.map((s, i) => {
      const g = mk('section', 'nm-gruppo');
      g.id = s.id;
      g.setAttribute('aria-labelledby', `${s.id}-gt`);
      const h = mk('h2', 'nm-gruppo-t', s.titolo);
      h.id = `${s.id}-gt`;
      if (i === 0) h.style.marginTop = '36px';
      const corpo = mk('div', '', riga('Carico…'));
      corpi.set(s.id, corpo);
      g.append(h, corpo);
      const a = mk('a', '', s.titolo);
      a.setAttribute('href', `#${s.id}`);
      indice.append(a);
      return g;
    });
    radice.append(barraPeriodo(periodo, aggiorna, indice), ...gruppi);

    const esiti = await Promise.all(SEZIONI.map((s) => s.carica(periodo)));
    if (mio !== giro) return;
    // un 401 o 403 vale per tutta la scheda
    const rifiuto = esiti.find((e) => !e.ok && (e.stato === 401 || e.stato === 403));
    if (rifiuto && !rifiuto.ok) { if (fermaTutto({ ok: false, stato: rifiuto.stato, errore: null }, fail)) return; }
    const spente: string[] = [];
    SEZIONI.forEach((s, i) => {
      const e = esiti[i];
      const g = gruppi[i];
      const corpo = corpi.get(s.id)!;
      if (e.ok) { corpo.textContent = ''; e.disegna(corpo); return; }
      if (e.spenta) {
        g.hidden = true;
        indice.querySelector<HTMLElement>(`a[href="#${s.id}"]`)!.hidden = true;
        spente.push(s.id);
        return;
      }
      corpo.textContent = '';
      corpo.append(riga(e.messaggio));
    });
    if (spente.length) radice.append(mk('p', 'nm-nota-spenta', SPENTE));
    if (location.hash) document.getElementById(location.hash.slice(1))?.scrollIntoView();
  }

  await (revisore ? mostraPersona() : mostraTutto());
}
