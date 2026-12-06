// SPDX-License-Identifier: AGPL-3.0-or-later
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

// __DEMO_DIR__ is injected by astro.config.mjs as a build-time constant,
// resolved from the config file's own location — stable regardless of the
// working directory the CLI is invoked from, unlike a path derived from
// process.cwd() or from this module's own (possibly bundle-relocated) URL.
declare const __DEMO_DIR__: string;

function readJson<T>(name: string): T {
  return JSON.parse(readFileSync(join(__DEMO_DIR__, name), 'utf-8')) as T;
}

export interface Comune {
  slug: string;
  nome: string;
  area: string;
  lat: number;
  lon: number;
  lingua: string;
  varieta: string;
  colore: string;
}

export interface Forma {
  comune: string;
  forma: string;
  audio: string;
  durata: string;
}

export interface Voce {
  slug: string;
  italiano: string;
  categoria: string;
  definizione: string;
  forme: Forma[];
}

export function getComuni(): Comune[] {
  return readJson<Comune[]>('comuni.json');
}

export function getVoci(): Voce[] {
  return readJson<Voce[]>('voci.json');
}

export const DEMO_DISCLAIMER =
  "Dati di dimostrazione: comuni, classificazione dialettale, forme scritte e audio sono " +
  'segnaposto per collaudare l\'interfaccia. Non sono stati verificati da un curatore della ' +
  'lingua e non vanno letti come un\'attribuzione reale.';
