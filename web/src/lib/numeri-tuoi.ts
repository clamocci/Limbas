// SPDX-License-Identifier: AGPL-3.0-or-later
// «I tuoi numeri» (07c): solo i numeri di chi chiede, più i totali delle sue lingue senza nomi. Mai i numeri di un altro.
// Dati: GET /v1/review/me/numbers. 404 `not_enabled` o 403: non si mostra niente.
import { mk } from './staff';
import { api, initChrome } from './traduci';
import {
  barraPeriodo, cifra, domandaPeriodo, durata, fila, graficoSettimane, griglia, iconaInfo, iconaSpunta, ilGiorno, lingua, num, periodoValido, quandoCorto, riga, sezione, sotto, ultimi,
  type Letto, type Periodo, type PeriodoRisposta, type Settimana,
} from './numeri';

type Mie = {
  period: PeriodoRisposta;
  decisions: { total: number; approved: number; corrected: number; rejected: number; previousTotal: number; changePercent: number | null; medianAgeSeconds: number | null; p90AgeSeconds: number | null };
  activeDays: number; lastDecisionAt: string | null;
  byLanguage: { key: string; name: string | null; decisions: number; approved: number; corrected: number; rejected: number; medianAgeSeconds: number | null }[];
  weeks: Settimana[];
  languages: { code: string; name: string; pending: number; oldestPendingAt: string | null; curators: number; decisionsByStaff: number | null }[];
  changedAfter: { count: number; approvals: number; items: { language: string; languageName: string; type: string; unitText: string | null; text: string; approvedAt: string; change: string; changedAt: string }[]; more: number };
  annulled: number;
};

export async function leggiMieiNumeri(p: Periodo): Promise<Letto<Mie>> {
  const r = await api<Mie>('/v1/review/me/numbers' + domandaPeriodo(p));
  return r.ok ? { ok: true, dati: r.data } : { ok: false, stato: r.status, errore: (r.data as { error?: string } | null)?.error ?? null };
}

const esiti = (d: { approved: number; corrected: number; rejected: number }) => `${num(d.approved)} ${d.approved === 1 ? 'approvata' : 'approvate'} · ${num(d.corrected)} ${d.corrected === 1 ? 'corretta' : 'corrette'} · ${num(d.rejected)} ${d.rejected === 1 ? 'rifiutata' : 'rifiutate'}`;

export function disegnaMieiNumeri(corpo: HTMLElement, m: Mie, p: Periodo): void {
  corpo.textContent = '';
  const d = m.decisions;
  const inAttesa = m.languages.reduce((s, l) => s + l.pending, 0);
  const dove = m.languages.filter((l) => l.pending > 0).map((l) => `${num(l.pending)} ${l.name.toLowerCase()}`);
  corpo.append(fila([
    cifra('Ne hai decise', num(d.total), [d.total ? esiti(d) : 'nel periodo scelto']),
    cifra('Giorni in cui hai deciso', num(m.activeDays), [m.lastDecisionAt ? `l'ultima volta ${quandoCorto(m.lastDecisionAt)}` : 'non hai ancora deciso']),
    cifra('Di solito le hai decise dopo', durata(d.medianAgeSeconds), ["dall'invio"]),
    cifra('In attesa nelle tue lingue', num(inAttesa), [dove.length ? dove.join(' · ') : 'niente in coda']),
  ]));

  // Niente grafico di dodici settimane a zero: finché non c'è una decisione resta una riga «da qui in poi».
  if (m.weeks.every((w) => w.decisions === 0)) {
    corpo.append(mk('p', 'nm-inizio', iconaInfo(), mk('span', '', "Da qui in poi i numeri crescono decisione dopo decisione: l'andamento delle tue settimane compare dopo la tua prima decisione.")));
  } else {
    const sett = sezione('tuoi-settimane', 'Le tue settimane', 'ultime 12 settimane');
    sett.append(graficoSettimane('Le tue decisioni per settimana, ultime 12 settimane', m.weeks, 'Le tue decisioni'));
    corpo.append(sett);
  }

  const per = sezione('tuoi-lingue', 'Per lingua', ultimi(p));
  if (!m.byLanguage.length) per.append(riga('Nel periodo scelto non hai ancora deciso niente: le lingue compaiono qui appena ne decidi una proposta.'));
  else {
    const testa = mk('div', 'nr-tab testa', ...['LINGUA', 'DECISIONI', 'APPROVATE', 'CORRETTE', 'RIFIUTATE', 'DI SOLITO DOPO'].map((t) => mk('span', '', t)));
    per.append(griglia('Le tue decisioni per lingua', testa, m.byLanguage.map((r) => {
      return mk('div', 'nr-tab', mk('span', '', lingua(r.key, r.name ?? r.key)), mk('span', '', mk('b', '', num(r.decisions))),
        mk('span', '', mk('i', 'tel', 'Approvate'), num(r.approved)), mk('span', '', mk('i', 'tel', 'Corrette'), num(r.corrected)),
        mk('span', '', mk('i', 'tel', 'Rifiutate'), num(r.rejected)), mk('span', '', mk('i', 'tel', 'Di solito dopo'), durata(r.medianAgeSeconds)));
    })));
  }
  const c = m.changedAfter;
  if (c.count > 0) {
    const forme = c.items.slice(0, 3).map((x) => `«${x.text}», ${ilGiorno(x.changedAt)}`);
    const resto = c.count - forme.length;
    per.append(sotto(`${c.count === 1 ? "Una tua approvazione è stata cambiata dopo da un'altra persona" : `${num(c.count)} tue approvazioni sono state cambiate dopo da altre persone`}: ${forme.join('; ')}${resto > 0 ? ` e altre ${resto}` : ''}. Succede a tutti, ed è scritto nella storia della parola.`));
  }
  // i totali delle lingue, senza nomi: con meno di tre curatori il totale dello staff non si dice (si leggerebbero le decisioni dell'altro)
  for (const l of m.languages) {
    if (l.decisionsByStaff === null) continue;
    per.append(sotto(`${l.name}: ${l.curators} curatori, ${num(l.decisionsByStaff)} ${l.decisionsByStaff === 1 ? 'decisione' : 'decisioni'} di tutto lo staff nel periodo.`));
  }
  corpo.append(per);
  corpo.append(cosaContiamo());
}

function cosaContiamo(): HTMLElement {
  const voce = (ok: boolean, t: string) => mk('li', '', iconaSpunta(ok), mk('span', '', t));
  const due = mk('div', 'nr-due');
  due.style.gap = '0 40px';
  due.append(
    mk('div', '', mk('p', 'nr-come-t', 'Contiamo'), mk('ul', 'nr-misura si',
      voce(true, 'Le decisioni che prendi: quando, su quale lingua, con quale esito.'),
      voce(true, 'Le segnalazioni che chiudi e le forme che correggi.'),
      voce(true, 'Quanto aspettavano le proposte quando le hai decise.'))),
    mk('div', '', mk('p', 'nr-come-t', 'Non contiamo'), mk('ul', 'nr-misura no',
      voce(false, 'Quanto tempo passi qui, né i momenti in cui ti colleghi.'),
      voce(false, "Quello che guardi o salti senza decidere. Il primo ascolto di una voce resta nel registro dello staff, come oggi, ma qui non conta."),
      voce(false, 'Nessuna classifica e nessun confronto con gli altri curatori.'))));
  const box = mk('div', 'nm-come', mk('h2', '', 'Cosa contiamo, e cosa no'), due,
    mk('p', '', 'Questi numeri li vedi tu e chi amministra Limbas, nessun altro. Servono a capire dove manca una mano, non a giudicare: se hai bisogno di una pausa, dillo, e le tue lingue restano tue.'));
  box.setAttribute('role', 'note');
  return box;
}

/** Avvio della pagina «I tuoi numeri». Se non c'è niente da mostrare (spento, non curatore) la pagina resta vuota e rimanda a Revisione. */
export async function avviaTuoiNumeri(radice: HTMLElement): Promise<void> {
  const me = await initChrome();
  const accesso = () => { location.href = '/entra/?next=' + encodeURIComponent(location.pathname + location.search); };
  if (!me) { accesso(); return; }
  const url = new URL(location.href);
  let periodo: Periodo = periodoValido(url.searchParams.get('periodo')) ? (url.searchParams.get('periodo') as Periodo) : '30g';
  const barra = mk('div');
  const corpo = mk('div');
  radice.append(barra, corpo);
  let giro = 0;

  const scelto = (p: Periodo) => {
    periodo = p;
    url.searchParams.set('periodo', p);
    history.replaceState(null, '', url);
    disegnaBarra();
    void carica();
  };
  const disegnaBarra = () => { barra.textContent = ''; barra.append(barraPeriodo(periodo, scelto)); };
  /** Un errore che passa: il selettore resta e c'è «Riprova». */
  const errore = () => {
    corpo.textContent = '';
    const b = mk('button', 'btn btn-vuoto', 'Riprova');
    b.type = 'button';
    b.addEventListener('click', () => { void carica(); });
    corpo.append(riga('Non riesco a leggere i tuoi numeri. Riprova fra poco.'), b);
  };

  const carica = async () => {
    const mio = ++giro;
    corpo.textContent = '';
    corpo.append(riga('Carico…'));
    let r: Letto<Mie>;
    try { r = await leggiMieiNumeri(periodo); } catch { r = { ok: false, stato: 0, errore: null }; }
    if (mio !== giro) return;
    if (!r.ok) {
      if (r.stato === 401) { accesso(); return; }
      if (r.stato === 404 || r.stato === 403) {
        barra.textContent = '';
        corpo.textContent = '';
        corpo.append(riga('Qui non c\'è ancora niente da mostrare.'));
        return;
      }
      disegnaBarra();
      errore();
      return;
    }
    disegnaBarra();
    try { disegnaMieiNumeri(corpo, r.dati, periodo); } catch { errore(); }
  };
  await carica();
}
