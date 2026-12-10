// SPDX-License-Identifier: AGPL-3.0-or-later
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';
import { BASE, rifiutaSeNonProve, verificaDatabase } from './ambiente';

// Prima di ogni giro: l'ambiente delle prove si ricrea da zero (database e cartelle dei file nuovi), poi si caricano i dati che
// servono ai test. Mai il cluster di sviluppo: se qualcosa punta altrove ci si ferma prima di toccare qualunque cosa.
//   LIMBAS_PROVE_RIUSA=1   non lo ricrea (per rilanciare un solo test mentre lo si scrive; i dati del giro prima restano)
export default async function globalSetup() {
  rifiutaSeNonProve();
  const root = resolve(__dirname, '..');
  const make = (...args: string[]) => execFileSync('make', ['-s', '-C', root, ...args, 'AMBIENTE=prove'], { encoding: 'utf8', env: { ...process.env, AMBIENTE: 'prove' } });

  const { AMBIENTE: _senza, ...envSenza } = process.env;   // prove-su si lancia senza AMBIENTE
  if (process.env.LIMBAS_PROVE_RIUSA !== '1') execFileSync('make', ['-s', '-C', root, 'prove-su'], { stdio: 'inherit', env: envSenza });
  for (let i = 0; ; i++) {
    try {
      const r = await fetch(`${BASE}/api/health`);
      if (r.ok && (await r.json()).status === 'ok') break;      // non basta una risposta qualunque: il proxy ne dà una anche quando l'API non c'è
    } catch { /* non ancora */ }
    if (i > 90) throw new Error('L\'ambiente delle prove non risponde (make prove-su).');
    await new Promise((r) => setTimeout(r, 1000));
  }
  verificaDatabase();

  const token = make('token').trim();
  if (!token.startsWith('lmb_')) throw new Error('Token non ottenuto dall\'ambiente delle prove:\n' + token);
  const out = execFileSync('make', ['-s', '-C', root, 'carica', 'FORCE=1', 'AMBIENTE=prove', `TOKEN=${token}`], { encoding: 'utf8' });
  console.log('Frasi di Macondo:', out.replace(/\s+/g, ' ').trim());
  if (!out.includes('HTTP 200')) throw new Error('Caricamento delle frasi di prova non riuscito:\n' + out);
  // Le parole italiane e le forme di Wikimedia che i test cercano: ripetibile, i test la rilanciano a loro volta.
  make('parole', 'forme-wikimedia', 'forme');
  // Modi di dire e proverbi inventati (segnati [ESEMPIO]), con la fonte «proprietà riservata» che i test cercano: il frasario vero sta fuori dal repository.
  make('frasario', 'FRASARIO=e2e/fixtures/frasario-prove.tsv');
  // «Cultura»: i testi veri di data/cultura (verificati sulla pagina originale), gli stessi che l'ambiente di sviluppo carica con `make cultura`.
  make('cultura');
}
