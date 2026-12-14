// SPDX-License-Identifier: AGPL-3.0-or-later
// Le cose che si possono fare su Limbas: un elenco solo, per la home («Partecipa») e per /contribuisci/.
import { SEZIONI } from './cultura-sezioni';

const sez = (chiave: string) => SEZIONI.find((c) => c.chiave === chiave)?.icona ?? '';
export type Azione = { href: string; titolo: string; testo: string; d?: string; logo?: string };
export const gruppi: { nome: string; azioni: Azione[] }[] = [
  { nome: 'Parole e frasi', azioni: [
    { href: '/parole/', titolo: 'Traduci le parole', testo: 'Ti proponiamo le parole italiane più usate, una alla volta. Tu scrivi come si dicono da te.', d: '<path d="m5 8 6 6"/><path d="m4 14 6-6 2-3"/><path d="M2 5h12"/><path d="M7 2h1"/><path d="m22 22-5-10-5 10"/><path d="M14 18h6"/>' },
    { href: '/parole/aggiungi/', titolo: 'Aggiungi una parola', testo: "Una parola che su Limbas non c'è, anche se in italiano non esiste.", d: '<path d="M12 6.5C10 5 7 4.5 3 4.5v14c4 0 7 .5 9 2 2-1.5 5-2 9-2V13"/><path d="M12 6.5v14"/><path d="M18 3v6M15 6h6"/>' },
    { href: '/frasi/aggiungi/', titolo: 'Aggiungi un proverbio', testo: 'O un modo di dire del tuo paese, con la voce di chi lo dice.', d: '<path d="M21 14a2 2 0 0 1-2 2H8l-5 4.5V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/><path d="M8.5 11.5c1.2-.6 1.7-1.6 1.7-3.5H8v2h2M14 11.5c1.2-.6 1.7-1.6 1.7-3.5h-2.2v2h2"/>' },
  ] },
  { nome: 'Cultura', azioni: [
    { href: '/cultura/aggiungi/poesia/', titolo: 'Aggiungi una poesia', testo: "Tua o di una persona della tua famiglia, con il nome di chi l'ha scritta.", d: sez('poesie') },
    { href: '/cultura/aggiungi/filastrocca/', titolo: 'Aggiungi una filastrocca o un canto', testo: 'Anche una ninna nanna: scrivila come la dicevano a casa tua.', d: sez('filastrocche') },
    { href: '/cultura/aggiungi/indovinello/', titolo: 'Aggiungi un indovinello', testo: 'Uno che si faceva a casa tua, con la domanda e la risposta.', d: sez('indovinelli') },
  ] },
  { nome: "Un'app da tradurre", azioni: [
    { href: '/traduci/', titolo: 'Traduci Macondo', testo: 'Le frasi di un’app vera, una alla volta, anche dal telefono.', logo: '/macondo-logo.svg' },
  ] },
];
