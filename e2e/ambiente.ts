// SPDX-License-Identifier: AGPL-3.0-or-later
// L'ambiente delle prove: un cluster separato (deploy/docker-compose.prove.yml) con database, cartelle dei file, posta e
// indirizzo propri. Gli E2E non parlano mai con altro: i nomi stanno qui, scritti, e una variabile che li cambia fa fermare tutto.
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';

export const HOST = 'prove.limbas.localhost:8090';
export const BASE = `http://${HOST}`;
export const MAIL = `http://mail.${HOST}`;
export const DB_CONTAINER = 'limbas-prove-db';
export const DB_NAME = 'limbas_prove';
/** Il ruolo di amministrazione del database delle prove (superutente): l'API entra con `limbas_app`, i test devono poter preparare i dati e leggere tutto. */
export const DB_USER = 'limbas_admin';
export const ADMIN = 'admin@limbas.localhost';
/** Il sito dell'ambiente delle prove sta dietro l'accesso riservato, come sulla VM di Macondo: serve un cookie del gate (global-setup). */
export const GATE_CONTAINER = 'limbas-prove-gate';
export const GATE_STATO = resolve(__dirname, '.gate-stato.json');

/** Rifiuta di partire se qualcosa punta altrove: il sito vero, limbas_dev, il contenitore del database di sviluppo. */
export function rifiutaSeNonProve(): void {
  const atteso: Record<string, string> = {
    LIMBAS_URL: BASE, LIMBAS_MAIL: MAIL, LIMBAS_DB_CONTAINER: DB_CONTAINER, POSTGRES_DB: DB_NAME,
  };
  for (const [nome, valore] of Object.entries(atteso)) {
    const dato = process.env[nome];
    if (dato !== undefined && dato !== '' && dato !== valore)
      throw new Error(`Rifiuto di partire: ${nome}=${dato}, ma gli E2E girano solo sull'ambiente delle prove (${valore}). Non tocco il cluster di sviluppo.`);
  }
  if (process.env.AMBIENTE && process.env.AMBIENTE !== 'prove')
    throw new Error(`Rifiuto di partire: AMBIENTE=${process.env.AMBIENTE}. Gli E2E girano solo con AMBIENTE=prove.`);
}

/** Il database interrogato davvero deve essere quello delle prove (e non limbas_dev). */
export function verificaDatabase(): void {
  let nome = '';
  try { nome = psql('select current_database()'); } catch { /* sotto */ }
  if (nome !== DB_NAME) throw new Error(`Rifiuto di partire: il database delle prove risponde «${nome || 'niente'}», atteso ${DB_NAME}.`);
}

/** SQL sul database delle prove, sempre e solo quello. */
export function psql(sql: string): string {
  return execFileSync('docker', ['exec', DB_CONTAINER, 'psql', '-U', DB_USER, '-d', DB_NAME, '-At', '-c', sql], { encoding: 'utf8' }).trim();
}

/** Gestione degli utenti dell'accesso riservato, dentro il contenitore del gate delle prove (mai altro). */
export function gateUtenti(...args: string[]): string {
  return execFileSync('docker', ['exec', '-u', 'node', GATE_CONTAINER, 'node', 'utenti.mjs', ...args], { encoding: 'utf8' }).trim();
}

/** Crea (o ricrea) un utente dell'accesso con una password nuova e la ritorna. */
export function gateNuovoUtente(nome: string, soloLettura = false): string {
  try { gateUtenti('togli', nome); } catch { /* non c'era */ }
  const out = gateUtenti('aggiungi', nome, '--genera', ...(soloLettura ? ['--solo-lettura'] : []));
  const m = out.match(/Password \(si vede una volta sola\): (\S+)/);
  if (!m) throw new Error('Password dell\'accesso non ottenuta: ' + out);
  Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 1200);   // il gate rilegge il file degli utenti ogni secondo
  return m[1];
}
