// SPDX-License-Identifier: AGPL-3.0-or-later
// Avvio del servizio dell'accesso. Variabili: GATE_SECRET (obbligatoria, mai nel repository), GATE_UTENTI (file degli utenti),
// GATE_PORT, GATE_FONT_DIR, GATE_COOKIE_INSICURO=1 (solo per l'ambiente delle prove su http).
import { creaGate, controllaSegreto } from './src/server.mjs';
import { fileURLToPath } from 'node:url';

const segreto = process.env.GATE_SECRET;
try { controllaSegreto(segreto); } catch (e) { console.error(e.message); process.exit(1); }
const server = creaGate({
  segreto,
  fileUtenti: process.env.GATE_UTENTI ?? '/dati/utenti.json',
  fontDir: process.env.GATE_FONT_DIR ?? fileURLToPath(new URL('./fonts/', import.meta.url)),
  cookieSicuro: process.env.GATE_COOKIE_INSICURO !== '1',
});
const porta = Number(process.env.GATE_PORT ?? 8080);
server.listen(porta, '0.0.0.0', () => process.stdout.write(JSON.stringify({ evento: 'avviato', porta }) + '\n'));
for (const s of ['SIGTERM', 'SIGINT']) process.on(s, () => server.close(() => process.exit(0)));
