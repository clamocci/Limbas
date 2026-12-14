// SPDX-License-Identifier: AGPL-3.0-or-later
// «Chi decide?»: la nona domanda della scheda Numeri, solo per chi amministra e solo con le statistiche per persona accese. Lo stesso stile
// delle altre (domanda e risposta a sinistra, prova a destra, righe piatte); il dettaglio di una persona resta la sua pagina (`revisore=`).
import { mk } from './staff';
import { dal, durata, nomeVisibile, num, quandoCorto, type Periodo } from './numeri';
import { ancora, assi, blocco, cifre, colonneSemplici, dominio, elenco, h3, nota } from './numeri-grafici';
import { indirizzoPersona, type Elenco } from './numeri-revisori';
import type { Voce } from './numeri-scheda';

const lista = (voci: string[]): string => (voci.length <= 1 ? (voci[0] ?? '') : `${voci.slice(0, -1).join(', ')} e ${voci[voci.length - 1]}`);
const piu = (n: number, uno: string, molti: string) => (n === 1 ? `1 ${uno}` : `${num(n)} ${molti}`);

export function revisoriVoce(e: Elenco, p: Periodo): Voce {
  const id = 'revisori';
  return {
    id, titolo: 'Revisori',
    dom(n, primo) {
      const s = e.summary;
      const att = e.attention;
      const sovraccariche = new Map(att.overloaded.filter((o) => o.tooMuchWork).map((o) => [o.code, o]));
      const cime = cifre([
        [num(s.decisions.value), s.decisions.value === 1 ? 'decisione' : 'decisioni'],
        [num(s.activeReviewers), s.activeReviewers === 1 ? 'revisore attivo' : 'revisori attivi'],
        [durata(s.medianAgeSeconds.value), s.p90AgeSeconds.value === null ? 'di solito decise dopo' : `di solito decise dopo · 9 su 10 entro ${durata(s.p90AgeSeconds.value)}`],
        [num(s.pendingNow), `in attesa adesso${s.oldestPendingAt ? ` · la più vecchia dal ${dal(s.oldestPendingAt)}` : ''}`],
      ], true);
      const corpo: Node[] = [cime];

      // da guardare: solo ciò che chiede un gesto
      const invita = () => ancora('nz-agg', 'Invita un curatore', '/amministrazione/');
      const avvisi: { nome: string; sotto: Node | string; valore: string }[] = [];
      for (const i of att.inactive) {
        const altri = i.languages.filter((l) => l.otherActiveCurators > 0).map((l) => l.name.toLowerCase());
        const mancano = i.languages.filter((l) => l.otherActiveCurators === 0).map((l) => l.name.toLowerCase());
        let sotto = 'Può essere una pausa: chiedi come sta prima di toccare le sue lingue.';
        if (altri.length) sotto += ` ${lista(altri)}: altri curatori attivi.`;
        if (mancano.length) sotto += ` ${lista(mancano)}: nessun altro curatore attivo.`;
        avvisi.push({ nome: nomeVisibile(i.displayName), sotto, valore: i.daysSince === null ? 'mai' : `${num(i.daysSince)} giorni` });
      }
      for (const o of att.overloaded) {
        const chi = o.activeCuratorNames.map((c) => nomeVisibile(c.displayName));
        const frase = o.activeCurators === 0 ? 'nessuna persona attiva' : `${o.activeCurators === 1 ? 'una sola persona attiva' : `${num(o.activeCurators)} persone attive`}${chi.length ? `, ${lista(chi)}` : ''}`;
        avvisi.push({ nome: o.name, sotto: mk('span', '', `${frase}${o.pendingOverSevenDays ? ` · ${piu(o.pendingOverSevenDays, 'aspetta', 'aspettano')} da più di 7 giorni` : ''} `, invita()), valore: `${num(o.pending)} in attesa` });
      }
      for (const l of e.languagesWithoutCurator) {
        avvisi.push({ nome: l.name, sotto: mk('span', '', `nessun curatore che possa decidere${l.oldestPendingAt ? ` · la più vecchia è del ${dal(l.oldestPendingAt)}` : ''} `, invita()), valore: `${num(l.pending)} in attesa` });
      }
      if (avvisi.length) corpo.push(blocco(h3('Da guardare'), elenco(avvisi.map((a) => ({ nome: a.nome, grassetto: true, sotto: a.sotto, valore: a.valore })))));

      // l'elenco, in ordine alfabetico: mai per numero di decisioni
      if (!e.reviewers.length) corpo.push(blocco(h3('I revisori'), nota('Nessun curatore ancora: quando ce ne saranno, comparirà una riga per ciascuno.', 'nz-dopo')));
      else {
        const righe = e.reviewers.map((r) => {
          const pe = r.person;
          const nome = mk('a', '', nomeVisibile(pe.displayName));
          nome.setAttribute('href', indirizzoPersona(pe.userId, p));
          const segni: string[] = [];
          if (pe.suspended) segni.push('Sospeso'); else if (pe.former) segni.push('Non è più curatore');
          const inattivo = att.inactive.find((i) => i.userId === pe.userId);
          if (inattivo?.daysSince != null) segni.push(`nessuna decisione da ${num(inattivo.daysSince)} giorni`);
          for (const l of pe.languages) if (sovraccariche.get(l.code)?.activeCuratorNames.some((c) => c.userId === pe.userId)) segni.push(`tanto lavoro sul ${l.name.toLowerCase()}`);
          const d = r.decisions;
          const dettaglio = [pe.languages.map((l) => l.name).join(', '), d.total > 0 ? `${num(d.approved)} ${d.approved === 1 ? 'approvata' : 'approvate'} · ${num(d.corrected)} ${d.corrected === 1 ? 'corretta' : 'corrette'} · ${num(d.rejected)} ${d.rejected === 1 ? 'rifiutata' : 'rifiutate'}` : 'nessuna decisione nel periodo',
            `${num(r.activeDays)} ${r.activeDays === 1 ? "giorno attivo" : "giorni attivi"} di ${num(e.period.days)}`, r.lastDecisionAt ? `ultima ${quandoCorto(r.lastDecisionAt)}` : '', ...segni].filter(Boolean).join(' · ');
          return { nome, grassetto: true, sotto: dettaglio, valore: num(d.total) };
        });
        corpo.push(blocco(h3('I revisori, in ordine alfabetico'), elenco(righe),
          nota("Il numero è quante proposte ha deciso nel periodo. Non è una velocità né una classifica: dipende anche da quante ne ha trovate in coda. Si apre la pagina di ognuno toccando il nome.", 'nz-dopo')));
      }

      // tutto lo staff, per settimana
      if (e.staffWeeks.length) {
        const valori = e.staffWeeks.map((w) => w.decisions);
        const media = valori.reduce((a, b) => a + b, 0) / valori.length;
        corpo.push(blocco(h3('Tutto lo staff, per settimana'),
          colonneSemplici(valori, media, e.staffWeeks.map((w) => `Settimana dal ${dal(w.start)}: ${num(w.decisions)} ${w.decisions === 1 ? 'decisione' : 'decisioni'}`)),
          assi(`dal ${dal(e.staffWeeks[0]!.start)}`, 'questa settimana'),
          nota('Decisioni per settimana, ultime 12 settimane.', 'nz-sotto')));
      }
      const attivi = s.activeReviewers === 1 ? 'un revisore attivo' : `${num(s.activeReviewers)} revisori attivi`;
      return dominio(n, id, 'Chi decide?', [`${attivi} su ${num(s.totalReviewers)}`],
        ["Sono volontari: le decisioni di ciascuno, con le date, servono a distribuire il lavoro e a ringraziare. Non contiamo il tempo passato sul sito. Solo per chi amministra."], corpo, primo);
    },
  };
}
