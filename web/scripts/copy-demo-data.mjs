// SPDX-License-Identifier: AGPL-3.0-or-later
// Copies data/demo/ content into web/public/ so Astro can serve it directly:
//   data/demo/audio/*.wav    -> web/public/audio/       (for the <audio> players)
//   data/demo/*.json         -> web/public/demo-data/    (for the "scarica i dati" links)
// Source of truth stays in data/demo/; both copies are regenerated on every
// dev/build run and are not committed (see .gitignore).
import { readdirSync, copyFileSync, mkdirSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const demoDir = join(here, '../../data/demo');

function copyMatching(sourceDir, destDir, matches, label) {
  mkdirSync(destDir, { recursive: true });
  if (!existsSync(sourceDir)) {
    console.warn(`copy-demo-data: nessuna cartella ${sourceDir} da copiare.`);
    return;
  }
  const files = readdirSync(sourceDir).filter(matches);
  for (const f of files) {
    copyFileSync(join(sourceDir, f), join(destDir, f));
  }
  console.log(`copy-demo-data: copiati ${files.length} file ${label}.`);
}

copyMatching(
  join(demoDir, 'audio'),
  join(here, '../public/audio'),
  (f) => f.endsWith('.wav') || f.endsWith('.opus'),
  'audio in web/public/audio/'
);

copyMatching(
  demoDir,
  join(here, '../public/demo-data'),
  // macondo-source.json è un file di lavoro per l'API, non un dato da scaricare dal sito.
  (f) => f.endsWith('.json') && !f.startsWith('macondo-'),
  'JSON in web/public/demo-data/'
);
