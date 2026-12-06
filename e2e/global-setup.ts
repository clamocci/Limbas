// SPDX-License-Identifier: AGPL-3.0-or-later
import { execSync } from 'node:child_process';
import { resolve } from 'node:path';

// Prima di ogni giro: token del progetto e frasi di prova (il caricamento è ripetibile).
export default async function globalSetup() {
  const root = resolve(__dirname, '..');
  // `make token` crea un token nuovo e invalida il precedente: per tenere il proprio basta passarlo in LIMBAS_TOKEN.
  const token = process.env.LIMBAS_TOKEN ?? execSync('make -s token', { cwd: root, encoding: 'utf8' }).trim();
  if (!token.startsWith('lmb_')) throw new Error('Token non ottenuto: il cluster è acceso? (make up-app)');
  const out = execSync(`TOKEN=${token} make -s carica FORCE=1`, { cwd: root, encoding: 'utf8' });
  if (!out.includes('HTTP 200')) throw new Error('Caricamento delle frasi di prova non riuscito:\n' + out);
}
