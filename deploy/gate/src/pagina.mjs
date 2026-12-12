// SPDX-License-Identifier: AGPL-3.0-or-later
// La pagina «Entra» dell'accesso riservato: stessi colori, stessi caratteri e stesso tono del sito (web/src/layouts/Base.astro,
// web/src/styles/traduci.css). Nessuno script: un modulo e basta.
export const esc = (t) => String(t).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

const LOGO = `<svg width="34" height="34" viewBox="0 0 260 260" aria-hidden="true"><circle cx="130" cy="130" r="128" fill="#FCFAF5"/><g transform="translate(34,34) scale(1.6)"><rect x="50" y="2" width="20" height="116" fill="#A9522C"/><rect x="2" y="50" width="116" height="20" fill="#A9522C"/>${[[7.8, 1.2], [75.8, 1.2], [7.8, 69.2], [75.8, 69.2]].map(([x, y]) => `<g transform="translate(${x},${y}) scale(0.34)"><circle cx="60" cy="50" r="34" fill="#1C1A17"/><path d="M 26 44 Q 60 28 94 44 L 94 54 Q 60 40 26 54 Z" fill="#FCFAF5"/></g>`).join('')}</g></svg>`;

const FAVICON = 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 260 260"><circle cx="130" cy="130" r="128" fill="#FCFAF5"/><rect x="90" y="36" width="32" height="188" fill="#A9522C"/><rect x="36" y="90" width="188" height="32" fill="#A9522C"/></svg>');

const CSS = `
:root{--carta:#F7F4EE;--carta-chiara:#FCFAF5;--inchiostro:#1C1A17;--testo:#3A362F;--grigio:#6B655C;--grigio-chiaro:#9A9184;--linea:#DFD8CD;--linea-chiara:#E4DED4;--terra:#A9522C;--terra-scura:#7E3B1E;
--serif:'Bodoni Moda',Didot,Georgia,serif;--sans:'Archivo','Helvetica Neue',Arial,sans-serif;--mono:'IBM Plex Mono',ui-monospace,Menlo,monospace}
*{box-sizing:border-box}
html{scrollbar-gutter:stable}
body{margin:0;background:var(--carta);color:var(--inchiostro);font-family:var(--sans)}
a{color:var(--terra);text-decoration:none}a:hover{color:var(--terra-scura)}
:focus-visible{outline:2px solid var(--terra);outline-offset:2px}
.testata{border-bottom:1px solid var(--linea);background:var(--carta)}
.wrap{max-width:1240px;margin:0 auto;padding:0 32px}
.testata .wrap{display:flex;align-items:center;gap:12px;padding-top:20px;padding-bottom:20px}
.marchio{font-family:var(--serif);font-size:17px;font-weight:600;letter-spacing:.28em;color:var(--inchiostro)}
.sotto{font-size:9px;letter-spacing:.1em;text-transform:uppercase;color:var(--grigio-chiaro);margin-top:1px}
.passo{max-width:440px;padding-top:64px;display:flex;flex-direction:column}
.occhiello{font-family:var(--mono);font-size:11px;letter-spacing:.14em;text-transform:uppercase;color:var(--grigio-chiaro)}
h1{font-family:var(--serif);font-weight:600;font-size:clamp(30px,4.5vw,42px);line-height:1.15;margin:12px 0 12px}
.intro{font-size:15px;line-height:1.6;color:var(--grigio);margin:0 0 28px}
label{display:block;font-size:11px;letter-spacing:.08em;text-transform:uppercase;color:var(--grigio-chiaro);margin-bottom:10px}
input{width:100%;border:none;border-bottom:1.5px solid var(--inchiostro);background:transparent;outline:none;font-size:18px;padding:8px 0 12px;color:var(--inchiostro);font-family:var(--sans);margin-bottom:24px;border-radius:0}
input:focus{border-bottom-color:var(--terra)}
.btn{display:inline-flex;align-items:center;justify-content:center;gap:8px;width:100%;min-height:48px;padding:14px 22px;border-radius:8px;font:inherit;font-size:15px;font-weight:600;cursor:pointer;border:none;text-align:center;background:var(--terra);color:var(--carta)}
.btn:hover{background:var(--terra-scura)}
.btn.vuoto{background:transparent;color:var(--testo);border:1.5px solid var(--linea);font-weight:400;font-size:14px;margin-top:10px}
.btn.vuoto:hover{border-color:var(--grigio-chiaro);color:var(--inchiostro)}
.errore{font-size:14px;line-height:1.5;color:var(--terra-scura);background:rgba(169,82,44,.08);border:1px solid rgba(169,82,44,.35);border-radius:6px;padding:12px 14px;margin:0 0 24px}
.nota{margin:28px 0 0;padding-top:16px;border-top:1px solid var(--linea-chiara);font-size:13px;line-height:1.6;color:var(--grigio)}
form{display:flex;flex-direction:column;margin:0}
.piede{padding-top:22px;padding-bottom:22px;font-size:12.5px;color:var(--grigio-chiaro)}
@media (max-width:640px){.wrap{padding-left:20px;padding-right:20px}.passo{padding-top:36px}.testata .wrap{padding-top:14px;padding-bottom:14px}.sotto{display:none}}
`;

const FONT_CSS = `<link rel="stylesheet" href="/_accesso/fonts.css">`;

function struttura(titolo, corpo) {
  return `<!doctype html>
<html lang="it">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex, nofollow">
<link rel="icon" type="image/svg+xml" href="${FAVICON}">
<title>${esc(titolo)} · Limbas</title>
${FONT_CSS}
<style>${CSS}</style>
</head>
<body>
<header class="testata"><div class="wrap">${LOGO}<div><div class="marchio">LIMBAS</div><div class="sotto">Archivio delle lingue di Sardegna</div></div></div></header>
<main class="wrap">${corpo}</main>
<footer class="wrap piede">Limbas · accesso riservato · <a href="https://github.com/clamocci/Limbas" rel="noopener">Codice sorgente</a></footer>
</body>
</html>`;
}

export function paginaEntra({ prossimo = '/', errore = '', utente = '' } = {}) {
  return struttura('Entra', `
<form class="passo" method="post" action="/_accesso/entra" autocomplete="on">
  <div class="occhiello">Accesso riservato</div>
  <h1>Entra</h1>
  <p class="intro">Limbas non è ancora aperto a tutti. Se ti hanno dato un nome utente e una password, scrivili qui.</p>
  ${errore ? `<p class="errore" role="alert">${esc(errore)}</p>` : ''}
  <input type="hidden" name="next" value="${esc(prossimo)}">
  <label for="utente">Nome utente</label>
  <input id="utente" name="utente" type="text" autocomplete="username" autocapitalize="off" autocorrect="off" spellcheck="false" maxlength="64" required value="${esc(utente)}"${errore ? '' : ' autofocus'}>
  <label for="password">Password</label>
  <input id="password" name="password" type="password" autocomplete="current-password" maxlength="256" required${errore ? ' autofocus' : ''}>
  <button class="btn" type="submit">Entra →</button>
  <p class="nota">Questo accesso è un'altra cosa dal tuo account su Limbas. Dopo averlo superato entri nel sito come sempre, con il link che ti mandiamo per email.</p>
</form>`);
}

export function paginaGiaDentro({ utente, prossimo = '/' }) {
  return struttura('Sei già dentro', `
<div class="passo">
  <div class="occhiello">Accesso riservato</div>
  <h1>Sei già dentro</h1>
  <p class="intro">Sei entrato come <b>${esc(utente)}</b>.</p>
  <a class="btn" href="${esc(prossimo)}">Vai a Limbas →</a>
  <form method="post" action="/_accesso/esci"><button class="btn vuoto" type="submit">Esci</button></form>
</div>`);
}

export function paginaEsci() {
  return struttura('Esci', `
<form class="passo" method="post" action="/_accesso/esci">
  <div class="occhiello">Accesso riservato</div>
  <h1>Vuoi uscire?</h1>
  <p class="intro">Per rientrare ti serviranno di nuovo il nome utente e la password.</p>
  <button class="btn" type="submit">Esci</button>
  <a class="btn vuoto" href="/">Resta</a>
</form>`);
}

export function paginaErrore(titolo, testo) {
  return struttura(titolo, `<div class="passo"><div class="occhiello">Accesso riservato</div><h1>${esc(titolo)}</h1><p class="intro">${esc(testo)}</p><a class="btn vuoto" href="/_accesso/entra">Torna a «Entra»</a></div>`);
}
