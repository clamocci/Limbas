// SPDX-License-Identifier: AGPL-3.0-or-later
// Gestione degli utenti dell'accesso:
//   node utenti.mjs aggiungi <nome>    chiede la password due volte (senza mostrarla); con --genera la crea e la stampa una volta sola
//   node utenti.mjs cambia <nome>      stesso, per un utente che c'è (le sue sessioni aperte finiscono)
//   node utenti.mjs togli <nome>       l'utente perde la sessione entro un minuto
//   node utenti.mjs elenca
// Il file è GATE_UTENTI (predefinito /dati/utenti.json, il volume del servizio).
import { randomBytes } from 'node:crypto';
import * as u from './src/utenti.mjs';

const file = process.env.GATE_UTENTI ?? '/dati/utenti.json';
const [cmd, nome, ...opzioni] = process.argv.slice(2);

let righeStdin = null;   // senza terminale (una pipe) le righe si leggono tutte insieme, una per domanda

function chiediNascosta(domanda) {
  return new Promise((ok, no) => {
    if (!process.stdin.isTTY) {
      if (righeStdin) return ok(righeStdin.shift() ?? '');
      let dati = '';
      process.stdin.setEncoding('utf8');
      process.stdin.on('data', (c) => { dati += c; });
      process.stdin.on('end', () => { righeStdin = dati.split(/\r?\n/); ok(righeStdin.shift() ?? ''); });
      return;
    }
    process.stdout.write(domanda);
    process.stdin.setRawMode(true);
    process.stdin.resume();
    process.stdin.setEncoding('utf8');
    let testo = '';
    const su = (c) => {
      for (const ch of c) {
        if (ch === '\u0003') { process.stdin.setRawMode(false); process.stdout.write('\n'); return no(new Error('Interrotto.')); }
        if (ch === '\r' || ch === '\n') { process.stdin.setRawMode(false); process.stdin.pause(); process.stdin.off('data', su); process.stdout.write('\n'); return ok(testo); }
        if (ch === '\u007f' || ch === '\b') testo = testo.slice(0, -1); else testo += ch;
      }
    };
    process.stdin.on('data', su);
  });
}

async function scegliPassword() {
  if (opzioni.includes('--genera')) return { password: randomBytes(15).toString('base64url'), generata: true };   // 20 caratteri
  const a = await chiediNascosta('Password: ');
  if (a.length < 10) throw new Error('La password deve avere almeno 10 caratteri (meglio: --genera).');
  const b = await chiediNascosta('Ancora la password: ');
  if (a !== b) throw new Error('Le due password non coincidono.');
  return { password: a, generata: false };
}

try {
  if (cmd === 'aggiungi' || cmd === 'cambia') {
    if (!nome) throw new Error(`Uso: node utenti.mjs ${cmd} <nome> [--genera]`);
    const { password, generata } = await scegliPassword();
    await (cmd === 'aggiungi' ? u.aggiungi : u.cambia)(file, nome, password);
    console.log(`${cmd === 'aggiungi' ? 'Utente aggiunto' : 'Password cambiata'}: ${nome}`);
    if (generata) console.log(`Password (si vede una volta sola): ${password}`);
  } else if (cmd === 'togli') {
    if (!nome) throw new Error('Uso: node utenti.mjs togli <nome>');
    u.togli(file, nome);
    console.log(`Utente tolto: ${nome} (perde la sessione entro un minuto).`);
  } else if (cmd === 'elenca') {
    const l = u.elenca(file);
    if (!l.length) console.log('Nessun utente.');
    for (const x of l) console.log(`${x.nome}\t${x.creato}`);
  } else {
    throw new Error('Uso: node utenti.mjs aggiungi|cambia|togli|elenca [nome] [--genera]');
  }
} catch (e) {
  console.error(e.message);
  process.exit(1);
}
