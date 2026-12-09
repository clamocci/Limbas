// SPDX-License-Identifier: AGPL-3.0-or-later
// Le sette lingue di Sardegna: chiave del server, nome, colori e paese di riferimento. Un posto solo per mappa, elenchi e moduli.
// `colore` è il pieno (punto, legenda, righe, testo delle forme: almeno 4,5:1 sul crema); `zona` il suo tono chiaro sulla mappa
// (tavolozza C, campidanese C1: docs/Da fare/2026-12-09-atlante-paesi-di-riferimento/).
// `riferimento` è il paese dove l'Atlante mette le parole e i modi di dire senza paese: un comune di quella lingua (lo controlla l'E2E).
export const LINGUE = [
  { code: 'sdc', nome: 'Sassarese', colore: '#1B7055', zona: '#8DD0B5', riferimento: 'Sassari' },
  { code: 'algherese', nome: 'Algherese', colore: '#A23735', zona: '#F09E9C', riferimento: 'Alghero' },
  { code: 'src', nome: 'Sardo logudorese', colore: '#9A520A', zona: '#F5B66B', riferimento: 'Ozieri' },
  { code: 'tabarchino', nome: 'Tabarchino', colore: '#A84A00', zona: '#F4B39A', riferimento: 'Carloforte' },
  { code: 'sdn', nome: 'Gallurese', colore: '#4E6B12', zona: '#B9DB7E', riferimento: 'Tempio Pausania' },
  { code: 'nuorese', nome: 'Sardo nuorese', colore: '#7E3577', zona: '#D6A0D0', riferimento: 'Nuoro' },
  { code: 'sro', nome: 'Sardo campidanese', colore: '#6E5F00', zona: '#E8D838', riferimento: 'Cagliari' },
] as const;

export const COLORE_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.colore]));
export const ZONA_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.zona]));
export const NOME_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.nome]));
export const RIFERIMENTO_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.riferimento]));
