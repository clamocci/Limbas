// SPDX-License-Identifier: AGPL-3.0-or-later
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'astro/config';

// Resolved from this file's own location, which the Astro CLI always loads
// directly (never bundled or relocated) — stable regardless of the working
// directory `astro dev`/`build` is invoked from. See src/lib/data.ts.
const demoDir = fileURLToPath(new URL('../data/demo', import.meta.url));

export default defineConfig({
  site: 'https://limbas.example',
  output: 'static',
  vite: {
    define: {
      __DEMO_DIR__: JSON.stringify(demoDir),
    },
  },
});
