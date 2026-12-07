// SPDX-License-Identifier: AGPL-3.0-or-later
// Doppio locale di Google e Apple per provare l'accesso senza account veri. Solo in locale, mai in produzione.
// Solo node:http e node:crypto. Su ogni provider (`/google`, `/apple`, `/macondo`): discovery, JWKS, authorize (una paginetta con
// un modulo «email»), decide, token (id_token RS256). Variabili: PORT (8080), PUBLIC_BASE (http://accesso.limbas.localhost).
import { createServer } from 'node:http';
import { createHash, createSign, generateKeyPairSync, randomBytes } from 'node:crypto';

const PORT = Number(process.env.PORT ?? 8080);
const BASE = (process.env.PUBLIC_BASE ?? 'http://accesso.limbas.localhost').replace(/\/$/, '');
const PROVIDERS = new Set(['google', 'apple', 'macondo']);
const { publicKey, privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
const KID = 'finto-1';
const b64u = (b) => Buffer.from(b).toString('base64url');
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const codes = new Map();   // code → richiesta approvata (si usa una volta, vale 2 minuti)

const issuer = (p) => `${BASE}/${p}`;

function idToken(p, { clientId, sub, email, verified, nonce }) {
  const now = Math.floor(Date.now() / 1000);
  const payload = { iss: issuer(p), aud: clientId, sub, iat: now, exp: now + 3600, nonce };
  if (email) {
    payload.email = email;
    payload.email_verified = p === 'apple' ? String(verified) : verified;   // Apple lo manda come stringa "true"
  }
  const head = b64u(JSON.stringify({ alg: 'RS256', kid: KID, typ: 'JWT' }));
  const body = b64u(JSON.stringify(payload));
  const sig = createSign('RSA-SHA256').update(`${head}.${body}`).sign(privateKey);
  return `${head}.${body}.${b64u(sig)}`;
}

const readBody = (req) => new Promise((res) => { const c = []; req.on('data', (d) => c.push(d)); req.on('end', () => res(Buffer.concat(c).toString())); });
const send = (res, status, body, type = 'application/json') => { res.writeHead(status, { 'content-type': type, 'cache-control': 'no-store' }); res.end(typeof body === 'string' ? body : JSON.stringify(body)); };
const localUri = (u) => { try { const h = new URL(u).hostname; return h === 'localhost' || h.endsWith('.localhost'); } catch { return false; } };

function page(p, q) {
  const hidden = ['client_id', 'redirect_uri', 'state', 'nonce', 'code_challenge', 'response_mode']
    .map((k) => `<input type="hidden" name="${k}" value="${esc(q.get(k))}">`).join('');
  return `<!doctype html><meta charset="utf-8"><title>Accesso finto — ${esc(p)}</title>
<style>body{font:16px/1.5 system-ui,sans-serif;max-width:28rem;margin:4rem auto;padding:0 1rem}input[type=email]{width:100%;padding:.5rem;margin:.25rem 0 1rem}button{padding:.5rem 1rem;margin-right:.5rem}</style>
<h1>Accesso finto: ${esc(p)}</h1><p>Doppio locale: non è ${p === 'google' ? 'Google' : p === 'apple' ? 'Apple' : 'Macondo'}. Scrivi l'email con cui vuoi entrare.</p>
<form method="post" action="${esc(issuer(p))}/decide">${hidden}
<label>Email<input type="email" name="email" data-testid="finto-email" value="persona@esempio.it" required></label>
<label><input type="checkbox" name="verificata" value="1" checked data-testid="finto-verificata"> email verificata</label><br>
${p === 'apple' ? '<label><input type="checkbox" name="senza_email" value="1" data-testid="finto-senza-email"> come il secondo accesso di Apple (senza email)</label><br>' : ''}
<p><button type="submit" name="azione" value="entra" data-testid="finto-entra">Entra</button>
<button type="submit" name="azione" value="annulla" data-testid="finto-annulla" formnovalidate>Annulla</button></p></form>`;
}

// Come risponde il provider al sito: Google con un redirect GET, Apple con un modulo POST automatico (response_mode=form_post).
function reply(res, p, redirectUri, fields) {
  if (p === 'google') {
    const u = new URL(redirectUri);
    for (const [k, v] of Object.entries(fields)) u.searchParams.set(k, v);
    res.writeHead(302, { location: u.toString(), 'cache-control': 'no-store' });
    return res.end();
  }
  const inputs = Object.entries(fields).map(([k, v]) => `<input type="hidden" name="${esc(k)}" value="${esc(v)}">`).join('');
  send(res, 200, `<!doctype html><meta charset="utf-8"><form id="f" method="post" action="${esc(redirectUri)}">${inputs}<noscript><button>Continua</button></noscript></form><script>document.getElementById('f').submit()</script>`, 'text/html; charset=utf-8');
}

createServer(async (req, res) => {
  try {
    const url = new URL(req.url, BASE);
    const [, p, what] = url.pathname.split('/');
    if (!PROVIDERS.has(p)) return send(res, 404, { error: 'not_found' });

    if (req.method === 'GET' && url.pathname === `/${p}/.well-known/openid-configuration`) {
      return send(res, 200, {
        issuer: issuer(p), authorization_endpoint: `${issuer(p)}/authorize`, token_endpoint: `${issuer(p)}/token`, jwks_uri: `${issuer(p)}/jwks`,
        response_types_supported: ['code'], subject_types_supported: ['public'], id_token_signing_alg_values_supported: ['RS256'],
      });
    }
    if (req.method === 'GET' && what === 'jwks') {
      return send(res, 200, { keys: [{ ...publicKey.export({ format: 'jwk' }), use: 'sig', alg: 'RS256', kid: KID }] });
    }
    if (req.method === 'GET' && what === 'authorize') {
      if (!localUri(url.searchParams.get('redirect_uri'))) return send(res, 400, { error: 'redirect_uri_non_locale' });
      return send(res, 200, page(p, url.searchParams), 'text/html; charset=utf-8');
    }
    if (req.method === 'POST' && what === 'decide') {
      const f = new URLSearchParams(await readBody(req));
      const redirectUri = f.get('redirect_uri');
      if (!localUri(redirectUri)) return send(res, 400, { error: 'redirect_uri_non_locale' });
      const state = f.get('state') ?? '';
      if (f.get('azione') !== 'entra') return reply(res, p, redirectUri, { error: p === 'apple' ? 'user_cancelled_authorize' : 'access_denied', state });
      const email = (f.get('email') ?? '').trim().toLowerCase();
      const code = randomBytes(24).toString('base64url');
      codes.set(code, {
        provider: p, clientId: f.get('client_id'), redirectUri, nonce: f.get('nonce'), challenge: f.get('code_challenge'),
        sub: createHash('sha256').update(`${p}:${email}`).digest('hex').slice(0, 24),    // lo stesso indirizzo dà sempre lo stesso subject
        email: f.get('senza_email') ? null : email, verified: f.get('verificata') === '1', expires: Date.now() + 120_000,
      });
      return reply(res, p, redirectUri, { code, state });
    }
    if (req.method === 'POST' && what === 'token') {
      const f = new URLSearchParams(await readBody(req));
      const c = codes.get(f.get('code') ?? '');
      codes.delete(f.get('code') ?? '');                                 // un uso solo
      const bad = !c || c.provider !== p || c.expires < Date.now() || c.clientId !== f.get('client_id') || c.redirectUri !== f.get('redirect_uri')
        || !f.get('client_secret')
        || (c.challenge && createHash('sha256').update(f.get('code_verifier') ?? '').digest('base64url') !== c.challenge);
      if (bad) return send(res, 400, { error: 'invalid_grant' });
      return send(res, 200, { access_token: randomBytes(16).toString('hex'), token_type: 'Bearer', expires_in: 3600, id_token: idToken(p, c) });
    }
    send(res, 404, { error: 'not_found' });
  } catch (e) {
    send(res, 500, { error: 'errore', tipo: e?.name });
  }
}).listen(PORT, () => console.log(`oidc-finto in ascolto su :${PORT}, issuer ${BASE}/{google,apple,macondo}`));
