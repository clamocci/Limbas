// SPDX-License-Identifier: AGPL-3.0-or-later
// La CSP delle pagine non ha 'unsafe-inline' per gli script: il sito costruito non deve contenere script in linea né gestori on*=.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, statSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const fuori = mkdtempSync(join(tmpdir(), 'limbas-dist-'));
const html = (d) => readdirSync(d).flatMap((n) => { const p = join(d, n); return statSync(p).isDirectory() ? html(p) : p.endsWith('.html') ? [p] : []; });

test('nessuna pagina costruita ha script in linea, gestori on*= o javascript: negli href', () => {
  execFileSync('npx', ['astro', 'build', '--outDir', fuori], { cwd: new URL('..', import.meta.url).pathname, stdio: 'pipe' });
  const pagine = html(fuori);
  assert.ok(pagine.length > 30, 'il sito costruito ha le sue pagine');
  const problemi = [];
  for (const p of pagine) {
    const t = readFileSync(p, 'utf8');
    for (const m of t.matchAll(/<script\b([^>]*)>/gi)) if (!/\bsrc=/.test(m[1])) problemi.push(`${p}: script in linea`);
    if (/<[a-z][^>]*\son[a-z]+\s*=/i.test(t)) problemi.push(`${p}: gestore on*=`);
    if (/\bhref\s*=\s*["']\s*javascript:/i.test(t)) problemi.push(`${p}: href javascript:`);
  }
  rmSync(fuori, { recursive: true, force: true });
  assert.deepEqual(problemi, []);
});
