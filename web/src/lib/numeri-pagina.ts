// SPDX-License-Identifier: AGPL-3.0-or-later
// La scheda «Numeri» dell'Amministrazione: una pagina sola a sezioni, una dopo l'altra, con un indice in cima.
// Niente seconda barra di linguette. Il periodo è uno per tutta la scheda e sta nell'indirizzo (`periodo=7g|30g|12m`);
// il dettaglio di una persona sta dentro «Revisori» (`revisore=<id>`). Per aggiungere una sezione basta una voce in SEZIONI:
// una funzione che legge, una che disegna. Una sezione senza dati non compare.
import { entra, mk } from './staff';
import { barraPeriodo, domandaPeriodo, nomeVisibile, riga, periodoValido, type Letto, type Periodo } from './numeri';
import { disegnaContributi, leggiMetriche, type Moduli } from './numeri-contributi';
import { disegnaPanoramica, disegnaProvenienza, leggiNumeri, provenienzaVuota, type Tecnica, type Visite } from './numeri-visite';
import { consultazioneVuota, disegnaConsultazione, disegnaRicerche, type Consultazione, type Ricerche } from './numeri-uso';
import { dettaglioValido, disegnaDettaglio, disegnaElenco, idPersonaValido, leggiDettaglio, leggiElenco, PERIODO_DETTAGLIO } from './numeri-revisori';

const SPENTE = 'Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.';
const NON_LEGGO = 'Non riesco a leggere questi numeri. Riprova fra poco.';

/** Cosa può rispondere una sezione: i dati da disegnare (o niente da mostrare), o il perché non si leggono. */
type Esito = { ok: true; vuota?: boolean; disegna: (corpo: HTMLElement) => void } | { ok: false; stato: number; spenta?: boolean; messaggio: string };
/** `perPersona`: la sezione dipende dall'interruttore delle statistiche per persona (un 404 `not_enabled` la spegne). */
type Sezione = { id: string; titolo: string; perPersona: boolean; carica: (p: Periodo, leggi: Lettore) => Promise<Esito> };
/** Le letture nuove di un giro: la stessa rotta, chiesta da due sezioni, parte una volta sola. */
type Lettore = <T>(rotta: 'visits' | 'searches' | 'consultation' | 'contributions' | 'technical') => Promise<Letto<T>>;
function lettore(p: Periodo): Lettore {
  const fatte = new Map<string, Promise<Letto<unknown>>>();
  return <T>(rotta: string) => {
    let r = fatte.get(rotta);
    if (!r) fatte.set(rotta, (r = leggiNumeri<T>(`/v1/admin/metrics/${rotta}${domandaPeriodo(p)}`)));
    return r as Promise<Letto<T>>;
  };
}

type Fallimento = Extract<Letto<unknown>, { ok: false }>;
const guasto = (r: Fallimento, perPersona: boolean): Esito => ({ ok: false, stato: r.stato, messaggio: NON_LEGGO, spenta: perPersona && r.stato === 404 && r.errore === 'not_enabled' });

/** Le sezioni della scheda, nell'ordine in cui compaiono. */
const SEZIONI: Sezione[] = [
  {
    id: 'panoramica', titolo: 'Panoramica', perPersona: false,
    async carica(p, leggi) {
      const r = await leggi<Visite>('visits');
      return r.ok ? { ok: true, disegna: (c) => disegnaPanoramica(c, r.dati, p) } : guasto(r, false);
    },
  },
  {
    id: 'ricerche', titolo: 'Ricerche', perPersona: false,
    async carica(p, leggi) {
      const r = await leggi<Ricerche>('searches');
      return r.ok ? { ok: true, vuota: r.dati.total.value === 0, disegna: (c) => disegnaRicerche(c, r.dati, p) } : guasto(r, false);
    },
  },
  {
    id: 'consultazione', titolo: 'Consultazione', perPersona: false,
    async carica(_p, leggi) {
      const r = await leggi<Consultazione>('consultation');
      return r.ok ? { ok: true, vuota: consultazioneVuota(r.dati), disegna: (c) => disegnaConsultazione(c, r.dati) } : guasto(r, false);
    },
  },
  {
    id: 'contributi', titolo: 'Contributi', perPersona: false,
    async carica(p, leggi) {
      // I moduli aperti si aggiungono se ci sono: se non si leggono, la sezione resta quella di prima.
      const [r, a] = await Promise.all([leggiMetriche(p), leggi<Moduli>('contributions').catch(() => null)]);
      if (!r.ok) return guasto(r, false);
      const moduli = a?.ok && a.dati.opened && Array.isArray(a.dati.types) ? a.dati : null;
      return { ok: true, disegna: (c) => disegnaContributi(c, r.dati, p, moduli) };
    },
  },
  {
    id: 'provenienza', titolo: 'Provenienza', perPersona: false,
    async carica(_p, leggi) {
      const [r, t] = await Promise.all([leggi<Visite>('visits'), leggi<Tecnica>('technical').catch(() => null)]);
      if (!r.ok) return guasto(r, false);
      const tecnica = t?.ok && Array.isArray(t.dati.routes) && Array.isArray(t.dati.rejected429) ? t.dati : null;
      return { ok: true, vuota: provenienzaVuota(r.dati, tecnica), disegna: (c) => disegnaProvenienza(c, r.dati, tecnica) };
    },
  },
  {
    id: 'revisori', titolo: 'Revisori', perPersona: true,
    async carica(p) {
      const r = await leggiElenco(p);
      return r.ok ? { ok: true, disegna: (c) => disegnaElenco(c, r.dati, p) } : guasto(r, true);
    },
  },
];

/** Una sezione non deve mai portarsi dietro le altre: una risposta storta (un 200 non JSON, un campo che manca) diventa il suo messaggio. */
async function caricaSicura(s: Sezione, p: Periodo, leggi: Lettore): Promise<Esito> {
  try { return await s.carica(p, leggi); } catch { return { ok: false, stato: 0, messaggio: NON_LEGGO }; }
}

export async function avviaNumeri(radice: HTMLElement, fail: (m: string) => void): Promise<void> {
  const url = new URL(location.href);
  const revisore = url.searchParams.get('revisore');
  const doDettaglio = revisore !== null;
  const letto = periodoValido(url.searchParams.get('periodo')) ? (url.searchParams.get('periodo') as Periodo) : null;
  // L'elenco parte da 30 giorni; il dettaglio di una persona da 12 mesi, qualunque periodo avesse l'elenco.
  let periodo: Periodo = letto ?? (doDettaglio ? PERIODO_DETTAGLIO : '30g');
  const elencoLetto = url.searchParams.get('elenco');
  const periodoElenco: Periodo = periodoValido(elencoLetto) ? elencoLetto : '30g';
  let giro = 0;

  /** Gli stati che valgono per tutta la scheda (non si può leggere niente): 401 va all'accesso, 403 dice che non si può e lascia la pagina vuota (niente selettore, niente «Carico…»). */
  const fermaTutto = (stato: number): boolean => {
    if (stato === 401) { entra(); return true; }
    if (stato === 403) { radice.textContent = ''; fail('Questa pagina è solo per chi amministra.'); return true; }
    return false;
  };

  const aggiorna = (p: Periodo) => {
    periodo = p;
    url.searchParams.set('periodo', p);
    history.replaceState(null, '', url);
    void (doDettaglio ? mostraPersona() : mostraTutto());
  };

  // ---- la vista di una persona, dentro «Revisori» ----------------------------------------------------------------------------
  async function mostraPersona() {
    const mio = ++giro;
    radice.textContent = '';
    const indietro = mk('a', 'nr-dietro', '← Tutti i revisori');
    indietro.setAttribute('href', `/amministrazione/?scheda=numeri&periodo=${periodoElenco}#revisori`);
    const testa = mk('div', 'ad-cima', mk('div', '', mk('div', 'occhiello', 'Solo per chi amministra')));
    testa.style.paddingTop = '8px';
    const corpo = mk('div', '', riga('Carico…'));
    radice.append(indietro, testa, barraPeriodo(periodo, aggiorna), corpo);
    const messaggio = (t: string) => { corpo.textContent = ''; corpo.append(mk('p', 'nm-nota-spenta', t)); };
    if (!idPersonaValido(revisore)) { messaggio('Questa persona non risulta fra i revisori.'); return; }
    let r: Awaited<ReturnType<typeof leggiDettaglio>>;
    try { r = await leggiDettaglio(revisore, periodo); } catch { r = { ok: false, stato: 0, errore: null }; }
    if (mio !== giro) return;
    if (!r.ok) {
      if (fermaTutto(r.stato)) return;
      messaggio(r.stato === 404 && r.errore === 'not_enabled' ? SPENTE : r.stato === 404 ? 'Questa persona non risulta fra i revisori.' : NON_LEGGO);
      return;
    }
    if (!dettaglioValido(r.dati)) { messaggio(NON_LEGGO); return; }
    try {
      const h = mk('h1', 'titolo', nomeVisibile(r.dati.person.displayName));
      corpo.textContent = '';
      disegnaDettaglio(corpo, r.dati, periodo);
      testa.firstElementChild!.append(h);
    } catch { messaggio(NON_LEGGO); }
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

    const leggi = lettore(periodo);
    const esiti = await Promise.all(SEZIONI.map((s) => caricaSicura(s, periodo, leggi)));
    if (mio !== giro) return;
    // un 401 o 403 vale per tutta la scheda
    const rifiuto = esiti.find((e) => !e.ok && (e.stato === 401 || e.stato === 403));
    if (rifiuto && !rifiuto.ok && fermaTutto(rifiuto.stato)) return;
    let spente = false;
    SEZIONI.forEach((s, i) => {
      const e = esiti[i];
      const g = gruppi[i];
      const corpo = corpi.get(s.id)!;
      const nascondi = () => {
        g.hidden = true;
        indice.querySelector<HTMLElement>(`a[href="#${s.id}"]`)!.hidden = true;
      };
      if (e.ok) {
        if (e.vuota) return nascondi();
        try { corpo.textContent = ''; e.disegna(corpo); } catch { corpo.textContent = ''; corpo.append(riga(NON_LEGGO)); }
        return;
      }
      if (e.spenta) {
        nascondi();
        spente = true;
        return;
      }
      corpo.textContent = '';
      corpo.append(riga(e.messaggio));
    });
    // Un rimando a una sezione che non c'è si toglie.
    for (const a of radice.querySelectorAll<HTMLAnchorElement>('a.nm-tutto[href^="#"]')) if (document.getElementById(a.hash.slice(1))?.hidden) a.remove();
    if (spente) radice.append(mk('p', 'nm-nota-spenta', SPENTE));
    if (location.hash) document.getElementById(location.hash.slice(1))?.scrollIntoView();
  }

  await (doDettaglio ? mostraPersona() : mostraTutto());
}
