// SPDX-License-Identifier: AGPL-3.0-or-later
// Le sette lingue di Sardegna: chiave del server, nome, colori e paese di riferimento. Un posto solo per mappa, elenchi e moduli.
// `colore` è il pieno (punto, legenda, righe, testo delle forme: almeno 4,5:1 sul crema); `zona` il suo tono chiaro sulla mappa
// (tavolozza C, campidanese C1: docs/Da fare/2026-12-09-atlante-paesi-di-riferimento/).
// `sigla`: tre lettere (SAS per non confondere con «SAR») che stanno in cornice accanto alle forme: `sigla()` in lib/sigla.ts.
// `riferimento` è il paese dove l'Atlante mette le parole e i modi di dire senza paese: un comune di quella lingua (lo controlla l'E2E).
export const LINGUE = [
  { code: 'sdc', sigla: 'SAS', nome: 'Sassarese', colore: '#1B7055', zona: '#8DD0B5', riferimento: 'Sassari' },
  { code: 'algherese', sigla: 'ALG', nome: 'Algherese', colore: '#A23735', zona: '#F09E9C', riferimento: 'Alghero' },
  { code: 'src', sigla: 'LOG', nome: 'Sardo logudorese', colore: '#9A520A', zona: '#F5B66B', riferimento: 'Ozieri' },
  { code: 'tabarchino', sigla: 'TAB', nome: 'Tabarchino', colore: '#CC1470', zona: '#F4B39A', riferimento: 'Carloforte' },
  { code: 'sdn', sigla: 'GAL', nome: 'Gallurese', colore: '#4E6B12', zona: '#B9DB7E', riferimento: 'Tempio Pausania' },
  { code: 'nuorese', sigla: 'NUO', nome: 'Sardo nuorese', colore: '#7E3577', zona: '#D6A0D0', riferimento: 'Nuoro' },
  { code: 'sro', sigla: 'CAM', nome: 'Sardo campidanese', colore: '#6E5F00', zona: '#E8D838', riferimento: 'Cagliari' },
] as const;

/** Il nome corto della mappa della home sul telefono: senza «Sardo». */
export const NOME_BREVE: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.nome.replace(/^Sardo /, '').replace(/^./, (c) => c.toUpperCase())]));
/** Tre lettere nel colore della lingua, in cornice: chi non distingue i colori sa lo stesso di che lingua è una forma. */
export const SIGLA_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.sigla]));
export const COLORE_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.colore]));
export const ZONA_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.zona]));
export const NOME_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.nome]));
export const RIFERIMENTO_LINGUA: Record<string, string> = Object.fromEntries(LINGUE.map((l) => [l.code, l.riferimento]));
