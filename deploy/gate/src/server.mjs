// SPDX-License-Identifier: AGPL-3.0-or-later
// Il servizio dell'accesso: pagina «Entra», cookie firmato, endpoint di verifica per Caddy (forward_auth).
// Tutto vive sotto /_accesso/; Caddy lo lascia passare senza verifica e chiede /_accesso/verifica prima di ogni altra richiesta.
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { join } from 'node:path';
import * as password from './password.mjs';
import * as sessione from './sessione.mjs';
import { archivio, ruoloDi } from './utenti.mjs';
import { limite as creaLimite } from './limite.mjs';
import { prossimoSicuro } from './prossimo.mjs';
import { paginaEntra, paginaGiaDentro, paginaEsci, paginaErrore } from './pagina.mjs';

const MAX_CORPO = 4096;
const MAX_CODA = 20;

/** Il segreto deve essere lungo e vero: senza, il servizio non parte (mai un valore di ripiego). */
export function controllaSegreto(segreto) {
  if (typeof segreto !== 'string' || segreto.length < 32) throw new Error('GATE_SECRET manca o è troppo corto (almeno 32 caratteri): generarlo con «openssl rand -base64 32».');
}

export function creaGate({
  segreto, fileUtenti, fontDir, cookieSicuro = true, limite = creaLimite(), adesso = () => Date.now(),
  riletturaMs = 1000, log = (riga) => process.stdout.write(JSON.stringify(riga) + '\n'),
}) {
  controllaSegreto(segreto);
  const utenti = archivio(fileUtenti, riletturaMs, adesso);
  const nomeCookie = cookieSicuro ? sessione.NOME_COOKIE : sessione.NOME_COOKIE.replace('__Host-', '');
  const registra = (evento, campi = {}) => log({ t: new Date(adesso()).toISOString(), evento, ...campi });
  const adessoS = () => Math.floor(adesso() / 1000);

  // Una sola cifratura alla volta: scrypt usa 16 MB, e così il tetto di memoria del servizio è noto.
  let coda = Promise.resolve();
  let inCoda = 0;
  const inSerie = (lavoro) => {
    if (inCoda >= MAX_CODA) return Promise.resolve(null);
    inCoda++;
    const esito = coda.then(lavoro, lavoro);
    coda = esito.then(() => {}, () => {});
    return esito.finally(() => { inCoda--; });
  };

  const ipDi = (req) => {
    const xff = req.headers['x-forwarded-for'];
    if (typeof xff === 'string' && xff.trim()) return xff.split(',').pop().trim().slice(0, 64);
    return req.socket.remoteAddress ?? '?';
  };

  /** Chi è entrato e con che ruolo, se il cookie è buono e l'utente c'è ancora con la stessa versione. Il ruolo è sempre quello del file, mai del cookie. */
  function chiE(req) {
    const valore = sessione.daIntestazione(req.headers.cookie, nomeCookie);
    const s = sessione.leggi(segreto, valore, adessoS());
    if (!s) return null;
    const u = utenti.ottieni(s.utente);
    return u && u.versione === s.versione ? { utente: s.utente, ruolo: ruoloDi(u) } : null;
  }

  const intestazioniBase = {
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff',
    'X-Robots-Tag': 'noindex, nofollow',
    'Referrer-Policy': 'same-origin',
  };
  const html = (res, stato, corpo, extra = {}) => {
    res.writeHead(stato, { ...intestazioniBase, 'Content-Type': 'text/html; charset=utf-8', 'Content-Security-Policy': "default-src 'none'; style-src 'unsafe-inline'; font-src 'self'; img-src data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'", ...extra });
    res.end(corpo);
  };
  const rinvia = (res, dove, extra = {}) => { res.writeHead(303, { ...intestazioniBase, Location: dove, ...extra }); res.end(); };

  async function corpoModulo(req) {
    let tot = 0;
    const pezzi = [];
    for await (const p of req) { tot += p.length; if (tot > MAX_CORPO) return null; pezzi.push(p); }
    return new URLSearchParams(Buffer.concat(pezzi).toString('utf8'));
  }

  async function entra(req, res, url) {
    const ip = ipDi(req);
    if (req.method === 'GET' || req.method === 'HEAD') {
      const prossimo = prossimoSicuro(url.searchParams.get('next'));
      const dentro = chiE(req);
      return html(res, 200, dentro ? paginaGiaDentro({ utente: dentro.utente, prossimo }) : paginaEntra({ prossimo }));
    }
    if (req.method !== 'POST') return html(res, 405, paginaErrore('Non si può', 'Questa richiesta non è ammessa.'), { Allow: 'GET, HEAD, POST' });
    if (req.headers['sec-fetch-site'] === 'cross-site') return html(res, 403, paginaErrore('Non si può', 'La richiesta viene da un altro sito.'));
    const m = await corpoModulo(req);
    if (!m) return html(res, 413, paginaErrore('Troppo lungo', 'Quello che hai scritto è troppo lungo.'));
    const prossimo = prossimoSicuro(m.get('next'));
    const nome = (m.get('utente') ?? '').trim().toLowerCase().slice(0, 64);
    const pw = (m.get('password') ?? '').slice(0, 256);

    // Il tentativo si conta ORA, prima di calcolare scrypt e senza attese in mezzo: le richieste in parallelo non superano il limite.
    const tentativo = limite.inizia(ip, nome);
    if (tentativo.attesaMs > 0) {
      const attesa = tentativo.attesaMs;
      registra('accesso_fermato', { ip });
      const minuti = Math.max(1, Math.ceil(attesa / 60000));
      return html(res, 429, paginaEntra({ prossimo, errore: `Troppi tentativi. Riprova fra ${minuti} ${minuti === 1 ? 'minuto' : 'minuti'}.`, utente: nome }), { 'Retry-After': String(Math.ceil(attesa / 1000)) });
    }
    let voce = nome && utenti.ottieni(nome);
    if (!voce && nome) { utenti.ricarica(); voce = utenti.ottieni(nome); }   // un utente appena aggiunto si vede subito
    // Utente inesistente e password sbagliata fanno lo stesso lavoro, contano allo stesso modo e danno la stessa risposta.
    const ok = await inSerie(() => password.verifica(pw, voce || undefined));
    if (ok === null) { tentativo.riuscito(); registra('accesso_occupato', { ip }); return html(res, 503, paginaErrore('Un attimo', 'Ci sono troppe persone che provano a entrare. Riprova fra poco.'), { 'Retry-After': '5' }); }
    if (!ok || !voce) {
      registra('accesso_rifiutato', { ip, utente_noto: Boolean(voce) });
      return html(res, 401, paginaEntra({ prossimo, errore: 'Nome utente o password non corretti.', utente: nome }));
    }
    tentativo.riuscito();   // restituisce solo il posto di questo tentativo: non azzera i conteggi
    registra('accesso_riuscito', { ip, utente: nome });
    const cookie = sessione.crea(segreto, nome, voce.versione, adessoS());
    const set = [sessione.intestazioneSet(cookie, { sicuro: cookieSicuro }), sessione.cookieLettura({ attivo: ruoloDi(voce) === 'lettura', sicuro: cookieSicuro })];
    return rinvia(res, prossimo, { 'Set-Cookie': set });
  }

  function esci(req, res) {
    if (req.method === 'GET' || req.method === 'HEAD') return html(res, 200, paginaEsci());
    if (req.method !== 'POST') return html(res, 405, paginaErrore('Non si può', 'Questa richiesta non è ammessa.'), { Allow: 'GET, HEAD, POST' });
    const chi = chiE(req);
    registra('uscita', { ip: ipDi(req), utente: chi?.utente });
    return rinvia(res, '/_accesso/entra', { 'Set-Cookie': [sessione.intestazioneSet('', { sicuro: cookieSicuro, durataS: 0 }), sessione.cookieLettura({ attivo: false, sicuro: cookieSicuro })] });
  }

  /** Per Caddy: 200 (con il nome in X-Utente e il ruolo in X-Accesso-Ruolo) o 401. In X-Accesso-Vai dice dove mandare chi sta navigando (una pagina, con GET o HEAD), e «no» a chi chiama l'API. */
  function verifica(req, res) {
    const chi = chiE(req);
    if (chi) {
      // Il cookie di cortesia lo mette il proxy (copy_headers non porta Set-Cookie al browser): il gate dice solo quale riga scrivere, e solo se serve.
      const haCookie = sessione.daIntestazione(req.headers.cookie, sessione.NOME_COOKIE_LETTURA) === '1';
      const lettura = chi.ruolo === 'lettura';
      const extra = lettura !== haCookie ? { 'X-Accesso-Cookie': sessione.cookieLettura({ attivo: lettura, sicuro: cookieSicuro }) } : {};
      res.writeHead(200, { ...intestazioniBase, 'X-Utente': chi.utente, 'X-Accesso-Ruolo': chi.ruolo, ...extra });
      return res.end();
    }
    const metodo = String(req.headers['x-forwarded-method'] ?? '').toUpperCase();
    const navigazione = (metodo === 'GET' || metodo === 'HEAD') && String(req.headers.accept ?? '').includes('text/html');
    const vai = navigazione ? '/_accesso/entra?next=' + encodeURIComponent(prossimoSicuro(String(req.headers['x-forwarded-uri'] ?? '/'))) : 'no';
    res.writeHead(401, { ...intestazioniBase, 'X-Accesso-Vai': vai });
    res.end();
  }

  let cssFont = null;
  async function fontCss(res) {
    cssFont ??= (await readFile(join(fontDir, 'fonts.css'), 'utf8')).replaceAll("url('/fonts/", "url('/_accesso/fonts/");
    res.writeHead(200, { ...intestazioniBase, 'Content-Type': 'text/css; charset=utf-8', 'Cache-Control': 'public, max-age=86400' });
    res.end(cssFont);
  }
  async function fontFile(res, nome) {
    if (!/^[A-Za-z0-9_-]+\.woff2$/.test(nome)) return html(res, 404, paginaErrore('Non c\'è', 'Pagina non trovata.'));
    try {
      const dati = await readFile(join(fontDir, nome));
      res.writeHead(200, { ...intestazioniBase, 'Content-Type': 'font/woff2', 'Cache-Control': 'public, max-age=604800' });
      res.end(dati);
    } catch { html(res, 404, paginaErrore('Non c\'è', 'Pagina non trovata.')); }
  }

  const server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url ?? '/', 'http://gate');
      const p = url.pathname;
      if (p === '/_accesso/verifica') return verifica(req, res);
      if (p === '/_accesso/salute') { res.writeHead(200, { 'Content-Type': 'text/plain' }); return res.end('ok'); }
      if (p === '/_accesso/entra') return await entra(req, res, url);
      if (p === '/_accesso/esci') return esci(req, res);
      if (p === '/_accesso/fonts.css') return await fontCss(res);
      if (p.startsWith('/_accesso/fonts/')) return await fontFile(res, p.slice('/_accesso/fonts/'.length));
      return html(res, 404, paginaErrore('Non c\'è', 'Pagina non trovata.'));
    } catch (e) {
      registra('errore', { messaggio: String(e?.message ?? e).slice(0, 200) });
      if (!res.headersSent) res.writeHead(500, { 'Content-Type': 'text/plain' });
      res.end('Errore');
    }
  });
  server.headersTimeout = 10_000;
  server.requestTimeout = 15_000;
  return server;
}
