// SPDX-License-Identifier: AGPL-3.0-or-later
import { defineConfig } from 'astro/config';

export default defineConfig({
  // L'indirizzo vero del sito: finisce in `canonical`, Open Graph e sitemap.xml.
  site: 'https://limbas.app',
  output: 'static',
});
