// SPDX-License-Identifier: AGPL-3.0-or-later
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';

// Dopo l'ultimo test: toglie gli account di prova (@esempio.it) e ciò che ne dipende, senza copia di sicurezza
// (la stessa pulizia di `make pulisci-prove`, vedi deploy/pulizia/pulisci-prove.sql).
//
// SPENTA finché non la accende Claudio: per accenderla, cambiare `'0'` in `'1'` nella riga qui sotto
// (oppure lanciare i test con LIMBAS_PULIZIA_DOPO_E2E=1).
const PULIZIA_DOPO_E2E = process.env.LIMBAS_PULIZIA_DOPO_E2E ?? '0';

export default async function globalTeardown() {
  if (PULIZIA_DOPO_E2E !== '1') return;
  const root = resolve(__dirname, '..');
  // LIMBAS_DB (solo limbas_dev o la copia di prova) e le cartelle dei file passano così come sono.
  const out = execFileSync('deploy/pulizia/pulisci-prove.sh', { cwd: root, encoding: 'utf8', env: { ...process.env, SENZA_COPIA: '1', PROVA: '' } });
  console.log(out);
}
