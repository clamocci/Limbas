// SPDX-License-Identifier: AGPL-3.0-or-later
// La scheda «Numeri» dell'Amministrazione (mockup-v2/b3.html): una pagina sola, otto domande una dopo l'altra con un indice in cima.
// Il periodo è uno per tutta la scheda e sta nell'indirizzo (`periodo=7g|30g|12m`); il dettaglio di una persona sta dentro «Revisori»
// (`revisore=<id>`). Il primo giorno (meno di sette giorni di conteggio) le domande senza dati non compaiono. Una lettura che fallisce
// spegne solo la sua domanda.
import { entra, mk } from './staff';
import { barraPeriodo, domandaPeriodo, intervallo, nomeVisibile, oggiRoma, periodoValido, riga, PERIODI, type Letto, type Periodo } from './numeri';
import { leggiMetriche, leggiNumeri, pochiDati, type Archivio, type Consultazione, type Metriche, type Moduli, type Ricerche, type Tecnica, type Visite } from './numeri-dati';
import { archivioVoce, arrivanoVoce, contributiVoce, guardanoVoce, iscrittiVoce, persone, piede, ricercheVoce, sezioneGuasta, sitoVoce, type Contesto, type Voce } from './numeri-scheda';
import { dettaglioValido, disegnaDettaglio, disegnaElenco, idPersonaValido, leggiDettaglio, leggiElenco, PERIODO_DETTAGLIO } from './numeri-revisori';

const SPENTE = 'Le statistiche per persona sono spente: si accendono dopo aver avvisato i curatori.';
const NON_LEGGO = 'Non riesco a leggere questi numeri. Riprova fra poco.';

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

  // ---- le domande, una dopo l'altra ------------------------------------------------------------------------------------------
  async function mostraTutto() {
    const mio = ++giro;
    radice.textContent = '';
    const corpo = mk('div', '', riga('Carico…'));
    radice.append(barraNuova(periodo, aggiorna, []), corpo);

    const rotta = <T,>(nome: string) => leggiNumeri<T>(`/v1/admin/metrics/${nome}${domandaPeriodo(periodo)}`).catch((): Letto<T> => ({ ok: false, stato: 0, errore: null }));
    const [visite, ricerche, consultazione, moduli, tecnica, archivio, metriche, revisori] = await Promise.all([
      rotta<Visite>('visits'), rotta<Ricerche>('searches'), rotta<Consultazione>('consultation'), rotta<Moduli>('contributions'), rotta<Tecnica>('technical'),
      rotta<Archivio>('archive'), leggiMetriche(periodo).catch((): Letto<Metriche> => ({ ok: false, stato: 0, errore: null })), leggiElenco(periodo).catch(() => ({ ok: false as const, stato: 0, errore: null })),
    ]);
    if (mio !== giro) return;
    // un 401 o 403 vale per tutta la scheda
    const rifiuto = [visite, ricerche, consultazione, moduli, tecnica, archivio, metriche].find((r) => !r.ok && (r.stato === 401 || r.stato === 403));
    if (rifiuto && !rifiuto.ok && fermaTutto(rifiuto.stato)) return;

    const oggi = oggiRoma();
    const { from, to } = intervallo(periodo, oggi);
    const primo = visite.ok ? pochiDati(visite.dati, oggi) : false;
    const c: Contesto = { p: periodo, oggi, from, to, csv: `/api/v1/admin/metrics.csv?from=${from}&to=${to}`, pochiDati: primo, since: visite.ok ? visite.dati.countingSince : null };
    const revisoriAperti = revisori.ok;
    const voci: Voce[] = [];
    const aggiungi = (v: Voce | null) => { if (v) voci.push(v); };
    const guasto = (id: string, titolo: string) => voci.push(sezioneGuasta(id, titolo));
    try {
      if (visite.ok) aggiungi(persone(visite.dati, c, ricerche.ok ? ricerche.dati.minVisitors : 3)); else guasto('persone', 'Persone');
      if (!primo) {
        if (visite.ok && consultazione.ok) { if (consultazione.dati.sections.some((s) => s.count > 0)) aggiungi(guardanoVoce(consultazione.dati, visite.dati, c)); } else guasto('guardano', 'Cosa guardano');
        if (ricerche.ok) { if (ricerche.dati.total.value > 0) aggiungi(ricercheVoce(ricerche.dati, c)); } else guasto('cercano', 'Ricerche');
      }
      if (archivio.ok) aggiungi(archivioVoce(archivio.dati, metriche.ok ? metriche.dati : null, c)); else guasto('archivio', 'Archivio');
      if (metriche.ok) {
        const mod = !primo && moduli.ok && moduli.dati.opened && Array.isArray(moduli.dati.types) ? moduli.dati : null;
        aggiungi(contributiVoce(metriche.dati, mod, c));
        aggiungi(iscrittiVoce(metriche.dati, c, revisoriAperti));
      } else { guasto('contributi', 'Contributi e revisione'); guasto('iscritti', 'Iscritti e curatori'); }
      if (visite.ok) aggiungi(arrivanoVoce(visite.dati, c)); else guasto('arrivano', 'Da dove arrivano');
      if (!primo && tecnica.ok && Array.isArray(tecnica.dati.main)) aggiungi(sitoVoce(tecnica.dati));
    } catch { voci.length = 0; guasto('errore', 'Numeri'); }

    corpo.textContent = '';
    const sezioni = voci.map((v, i) => v.dom(i + 1, i === 0));
    const indice = voci.map((v, i) => [v.id, v.titolo, i + 1] as [string, string, number]);
    corpo.append(...sezioni);
    if (visite.ok && !visite.dati.enabled) corpo.prepend(mk('p', 'nz-nota nz-sopra', 'Il conteggio è spento: si vede solo quello che è stato contato prima.'));
    if (revisori.ok) {
      const g = mk('section', 'nm-gruppo');
      g.id = 'revisori';
      const h = mk('h2', 'nm-gruppo-t', 'Revisori');
      const cr = mk('div', '');
      g.append(h, cr);
      try { disegnaElenco(cr, revisori.dati, periodo); } catch { cr.append(riga(NON_LEGGO)); }
      corpo.append(g);
      indice.push(['revisori', 'Revisori', voci.length + 1]);
    }
    if (!revisori.ok && revisori.stato === 404 && revisori.errore === 'not_enabled') corpo.append(mk('p', 'nm-nota-spenta', SPENTE));
    corpo.append(piede(c.csv));
    radice.firstElementChild!.replaceWith(barraNuova(periodo, aggiorna, indice));
    if (location.hash) document.getElementById(location.hash.slice(1))?.scrollIntoView();
  }

  /** L'indice delle domande a sinistra e il periodo a destra (mockup b3: stessa riga). */
  function barraNuova(attuale: Periodo, scelto: (p: Periodo) => void, voci: [string, string, number][]): HTMLElement {
    const nav = mk('nav', 'nz-indice', ...voci.map(([id, titolo, n]) => { const a = mk('a', '', mk('b', '', String(n)), titolo); a.setAttribute('href', `#${id}`); return a; }));
    nav.setAttribute('aria-label', 'Sezioni dei numeri');
    const g = mk('div', 'nz-periodo');
    g.setAttribute('role', 'group');
    g.setAttribute('aria-label', 'Periodo');
    for (const [p, nome] of PERIODI) {
      const b = mk('button', '', nome);
      b.type = 'button';
      b.setAttribute('aria-pressed', String(p === attuale));
      b.addEventListener('click', () => scelto(p));
      g.append(b);
    }
    return mk('div', 'nz-barra', nav, g);
  }

  await (doDettaglio ? mostraPersona() : mostraTutto());
}
