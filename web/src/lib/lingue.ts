// SPDX-License-Identifier: AGPL-3.0-or-later
// Le sette lingue di Sardegna: chiave del server, nome e colore. Un posto solo per mappa, elenchi e moduli.
export const LINGUE = [
  { code: 'sdc', nome: 'Sassarese', colore: '#6E7331' },
  { code: 'algherese', nome: 'Algherese', colore: '#2E6B66' },
  { code: 'src', nome: 'Sardo logudorese', colore: '#A9522C' },
  { code: 'tabarchino', nome: 'Tabarchino', colore: '#34557F' },
  { code: 'sdn', nome: 'Gallurese', colore: '#9A7526' },
  { code: 'nuorese', nome: 'Sardo nuorese', colore: '#6B3FA0' },
  { code: 'sro', nome: 'Sardo campidanese', colore: '#7A4257' },
] as const;

export const COLORE_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.colore]));
export const NOME_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.nome]));
