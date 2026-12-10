// SPDX-License-Identifier: AGPL-3.0-or-later
// Il file degli utenti dell'accesso: JSON su un volume, scritto in modo atomico (file temporaneo e rinomina).
// Ogni utente ha un numero di versione: il cookie lo porta, e togliere l'utente o cambiargli la password invalida le sessioni.
import { readFileSync, writeFileSync, renameSync, mkdirSync, statSync, existsSync } from 'node:fs';
import { dirname } from 'node:path';
import { cifra } from './password.mjs';

const NOME_VALIDO = /^[a-z0-9][a-z0-9._-]{1,31}$/;

export function nomeValido(nome) { return typeof nome === 'string' && NOME_VALIDO.test(nome); }

export const RUOLI = ['pieno', 'lettura'];

/** Il ruolo di un utente: `pieno` se il campo manca (i file di prima), `lettura` per ogni altro valore (nel dubbio, chiuso). */
export function ruoloDi(utente) {
  return utente?.ruolo === undefined || utente.ruolo === 'pieno' ? 'pieno' : 'lettura';
}

export function leggi(percorso) {
  if (!existsSync(percorso)) return { prossimaVersione: 1, utenti: {} };
  const dati = JSON.parse(readFileSync(percorso, 'utf8'));
  return { prossimaVersione: dati.prossimaVersione ?? 1, utenti: dati.utenti ?? {} };
}

function scrivi(percorso, dati) {
  mkdirSync(dirname(percorso), { recursive: true });
  const tmp = `${percorso}.${process.pid}.tmp`;
  writeFileSync(tmp, JSON.stringify(dati, null, 2) + '\n', { mode: 0o600 });
  renameSync(tmp, percorso);
}

export async function aggiungi(percorso, nome, password, ruolo = 'pieno') {
  if (!RUOLI.includes(ruolo)) throw new Error('Il ruolo è «pieno» o «lettura».');
  if (!nomeValido(nome)) throw new Error('Il nome utente va scritto in minuscolo: lettere, cifre, punto, trattino e trattino basso (da 2 a 32 caratteri).');
  const dati = leggi(percorso);
  if (dati.utenti[nome]) throw new Error(`L'utente «${nome}» esiste già: per cambiare la password usare «cambia».`);
  dati.utenti[nome] = { ...(await cifra(password)), versione: dati.prossimaVersione++, ruolo, creato: new Date().toISOString() };
  scrivi(percorso, dati);
}

export async function cambia(percorso, nome, password) {
  const dati = leggi(percorso);
  if (!dati.utenti[nome]) throw new Error(`L'utente «${nome}» non esiste.`);
  // Nuova versione: le sessioni aperte con la password di prima finiscono.
  dati.utenti[nome] = { ...(await cifra(password)), versione: dati.prossimaVersione++, ...(dati.utenti[nome].ruolo ? { ruolo: dati.utenti[nome].ruolo } : {}), creato: dati.utenti[nome].creato };
  scrivi(percorso, dati);
}

/** Cambia solo il ruolo: la versione resta, la sessione aperta non finisce (il ruolo si rilegge dal file a ogni verifica). */
export function impostaRuolo(percorso, nome, ruolo) {
  if (!RUOLI.includes(ruolo)) throw new Error('Il ruolo è «pieno» o «lettura».');
  const dati = leggi(percorso);
  if (!dati.utenti[nome]) throw new Error(`L'utente «${nome}» non esiste.`);
  dati.utenti[nome] = { ...dati.utenti[nome], ruolo };
  scrivi(percorso, dati);
}

export function togli(percorso, nome) {
  const dati = leggi(percorso);
  if (!dati.utenti[nome]) throw new Error(`L'utente «${nome}» non esiste.`);
  delete dati.utenti[nome];
  scrivi(percorso, dati);
}

export function elenca(percorso) {
  return Object.entries(leggi(percorso).utenti).map(([nome, u]) => ({ nome, ruolo: ruoloDi(u), creato: u.creato ?? '' }));
}

/** Lettura per il server: rilegge il file solo se è cambiato (controllo al massimo ogni `ogniMs`). */
export function archivio(percorso, ogniMs = 5000, adesso = () => Date.now()) {
  let dati = { prossimaVersione: 1, utenti: {} };
  let firma = '';
  let controllatoA = -Infinity;
  return {
    /** Alla prossima lettura il file si guarda comunque (un utente appena aggiunto non deve aspettare). */
    ricarica() { controllatoA = -Infinity; },
    ottieni(nome) {
      const t = adesso();
      if (t - controllatoA >= ogniMs) {
        controllatoA = t;
        let nuova = 'assente';
        try { const s = statSync(percorso); nuova = `${s.mtimeMs}:${s.size}:${s.ino}`; } catch { /* nessun file: nessun utente */ }
        if (nuova !== firma) {
          firma = nuova;
          try { dati = leggi(percorso); } catch { dati = { prossimaVersione: 1, utenti: {} }; }
        }
      }
      return Object.hasOwn(dati.utenti, nome) ? dati.utenti[nome] : undefined;
    },
  };
}
