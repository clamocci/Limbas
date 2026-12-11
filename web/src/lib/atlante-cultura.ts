// SPDX-License-Identifier: AGPL-3.0-or-later
// Atlante: la «Cultura» di un paese (filastrocche, indovinelli, poesie, curiosità segnate in quel paese), sotto le sue parole.
// Una lettura per sezione, ognuna indipendente: se una non va, le altre si vedono lo stesso. Solo createElement e textContent.
import { api } from './traduci';
import { mk } from './staff';
import { indirizzoPezzo } from './cultura';
import { SEZIONI, conto, indirizzoFiltri, queryElenco, FILTRI_VUOTI, type RispostaItems } from './cultura-sezioni';

const ANTEPRIMA = 4;

/** Il blocco «Cultura di …»: vuoto finché le letture non tornano, e senza niente (nessun titolo) se il paese non ha nulla. */
export function culturaDelPaese(nome: string): HTMLElement {
  const blocco = mk('div', 'cultura-paese');
  void Promise.all(SEZIONI.map(async (s) => {
    const r = await api<RispostaItems>(queryElenco(s.chiave, { ...FILTRI_VUOTI, paese: nome }, 0, ANTEPRIMA));
    return { s, risposta: r.ok && r.data ? r.data : null };
  })).then((parti) => {
    const con = parti.filter((p) => p.risposta && p.risposta.total > 0);
    if (!con.length) return;
    const totale = con.reduce((n, p) => n + p.risposta!.total, 0);
    blocco.append(mk('h3', 'sez-t gr', `Cultura di ${nome} · ${totale}`));
    for (const { s, risposta } of con) {
      const ul = mk('ul', 'detti');
      for (const i of risposta!.items) {
        const link = mk('a', '', i.title);
        link.href = indirizzoPezzo(i.id);
        ul.append(mk('li', '', link, ' ', mk('small', 'cat', i.language.name)));
      }
      const tutte = mk('a', 'vai', `${s.nome}: ${conto(risposta!.total, 'pezzo', 'pezzi')}${risposta!.total > risposta!.items.length ? ', vedi tutti' : ''}`);
      tutte.href = indirizzoFiltri(s.href, { paese: nome });
      blocco.append(mk('h4', 'sez-t', s.nome), ul, tutte);
    }
  });
  return blocco;
}
