// SPDX-License-Identifier: AGPL-3.0-or-later
// /sitemap.xml: le sole pagine pubbliche con un indirizzo fisso. Le parole hanno la loro, generata dall'API
// (/sitemap-parole.xml); le altre voci si raggiungono dai collegamenti.
// Con l'indicizzazione spenta il proxy non la fa vedere (deploy/caddy/riservato.caddy).
import type { APIRoute } from 'astro';
import { PUBBLICHE } from '../lib/seo.ts';

export const GET: APIRoute = ({ site }) => {
  const voci = PUBBLICHE.map((p) => `  <url><loc>${new URL(p, site).href}</loc></url>`).join('\n');
  return new Response(`<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${voci}\n</urlset>\n`, {
    headers: { 'Content-Type': 'application/xml; charset=utf-8' },
  });
};
