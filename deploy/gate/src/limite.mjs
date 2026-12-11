// SPDX-License-Identifier: AGPL-3.0-or-later
// Limite dei tentativi di accesso. Due contatori indipendenti, ognuno su una finestra scorrevole di 10 minuti:
//  - per INDIRIZZO: 5 tentativi andati male (gli IPv6 si raggruppano per /64: una persona ne ha a milioni);
//  - per NOME UTENTE: 10 tentativi andati male, da qualunque indirizzo (esista l'utente o no: la risposta non lo dice).
// Soglie: 5 per chi sbaglia la password a casa propria è più che sufficiente; 10 per nome lascia spazio a più persone dietro lo stesso
// nome o a qualche errore da posti diversi, ma ferma chi prova password da molti indirizzi. Il prezzo del limite per nome è che chi
// sbaglia apposta può tenere fuori per dieci minuti un utente vero: i nomi sono pochi e il sito è riservato, e l'alternativa è la forza bruta.
//
// Il tentativo si conta all'INIZIO, prima di calcolare scrypt, nello stesso istante in cui si controlla il limite (niente `await` in mezzo):
// le richieste in parallelo non possono superarlo. Un accesso riuscito restituisce solo il PROPRIO posto: non azzera niente, né l'indirizzo
// né gli altri nomi, quindi alternare errori su un utente e accessi riusciti su un altro non evita mai il blocco.
// La memoria è limitata: le voci scadute si tolgono e le tabelle hanno un tetto (a tabella piena esce la più vecchia).
import { isIPv6, isIPv4 } from 'node:net';

/** La chiave di un indirizzo: l'IPv4 com'è, l'IPv6 per /64 (i primi quattro gruppi), l'IPv4 dentro un IPv6 come IPv4. */
export function chiaveIp(ip) {
  const grezzo = String(ip ?? '?').trim().toLowerCase().split('%')[0];   // senza l'ambito (fe80::1%eth0)
  if (isIPv4(grezzo)) return grezzo;
  if (!isIPv6(grezzo)) return `?${grezzo.slice(0, 64)}`;
  let testo = grezzo;
  const v4 = testo.match(/(\d+\.\d+\.\d+\.\d+)$/);
  if (v4) {                       // ::ffff:1.2.3.4 e simili: l'IPv4 è quello che conta
    if (/^(::ffff:|0:0:0:0:0:ffff:)/.test(testo)) return v4[1];
    const [a, b, c, d] = v4[1].split('.').map(Number);
    testo = testo.slice(0, v4.index) + ((a << 8) | b).toString(16) + ':' + ((c << 8) | d).toString(16);
  }
  const [testa, coda] = testo.split('::');
  const gruppiTesta = testa ? testa.split(':') : [];
  const gruppiCoda = coda === undefined ? [] : coda ? coda.split(':') : [];
  const tutti = coda === undefined ? gruppiTesta : [...gruppiTesta, ...Array(Math.max(0, 8 - gruppiTesta.length - gruppiCoda.length)).fill('0'), ...gruppiCoda];
  return tutti.slice(0, 4).map((g) => g.replace(/^0+(?=.)/, '')).join(':') + '::/64';
}

export function limite({ massimoIp = 5, massimoNome = 10, finestraMs = 10 * 60 * 1000, adesso = () => Date.now(), vociMax = 10000 } = {}) {
  const perIp = new Map();     // chiave dell'indirizzo -> [istanti dei tentativi non riusciti o in corso]
  const perNome = new Map();   // nome utente -> idem

  const recenti = (tabella, chiave, t) => {
    const l = (tabella.get(chiave) ?? []).filter((x) => t - x < finestraMs);
    if (l.length) tabella.set(chiave, l); else tabella.delete(chiave);
    return l;
  };
  const aggiungi = (tabella, chiave, t) => {
    if (!tabella.has(chiave) && tabella.size >= vociMax) {
      for (const k of [...tabella.keys()]) recenti(tabella, k, t);              // prima le scadute
      while (tabella.size >= vociMax) tabella.delete(tabella.keys().next().value);   // poi, se serve, la più vecchia
    }
    const l = recenti(tabella, chiave, t);
    l.push(t);
    tabella.set(chiave, l);
  };
  const togli = (tabella, chiave, t) => {
    const l = tabella.get(chiave);
    if (!l) return;
    const i = l.lastIndexOf(t);
    if (i >= 0) l.splice(i, 1);
    if (!l.length) tabella.delete(chiave);
  };
  const attesa = (l, massimo, t) => (l.length >= massimo ? finestraMs - (t - l[0]) : 0);

  return {
    /**
     * Comincia un tentativo (da chiamare prima di ogni calcolo): se l'indirizzo o il nome sono fermi ritorna `{ attesaMs }` (> 0) e non conta niente;
     * altrimenti conta il tentativo e ritorna `{ attesaMs: 0, riuscito() }`: se la password era giusta `riuscito()` restituisce quel posto.
     */
    inizia(ip, nome) {
      const t = adesso();
      const kIp = chiaveIp(ip);
      const kNome = String(nome ?? '').slice(0, 64);
      const fermo = Math.max(attesa(recenti(perIp, kIp, t), massimoIp, t), attesa(recenti(perNome, kNome, t), massimoNome, t));
      if (fermo > 0) return { attesaMs: fermo };
      aggiungi(perIp, kIp, t);
      aggiungi(perNome, kNome, t);
      let reso = false;
      return { attesaMs: 0, riuscito() { if (reso) return; reso = true; togli(perIp, kIp, t); togli(perNome, kNome, t); } };
    },
    /** Quante voci tengono le tabelle (per i test sulla memoria). */
    voci() { return { ip: perIp.size, nome: perNome.size }; },
  };
}
