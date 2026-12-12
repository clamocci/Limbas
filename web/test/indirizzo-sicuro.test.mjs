// SPDX-License-Identifier: AGPL-3.0-or-later
// Un href preso da un dato: solo http:, https:, mailto: e percorsi relativi.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { indirizzoSicuro } from '../src/lib/indirizzo-sicuro.ts';

test('si accettano http, https, mailto e i percorsi relativi', () => {
  for (const ok of ['https://it.wikipedia.org/wiki/X', 'http://example.org/a?b=1', 'mailto:ciao@example.org', '/parola/?p=casa', './x', 'x/y', '?q=1', '#a', 'HTTPS://EXAMPLE.ORG']) assert.equal(indirizzoSicuro(ok), ok.trim(), ok);
});

test('si rifiutano javascript:, data:, vbscript:, file: e i travestimenti', () => {
  const cattivi = ['javascript:alert(1)', 'JaVaScRiPt:alert(1)', ' javascript:alert(1)', 'java\tscript:alert(1)', 'java\nscript:alert(1)', '\u0001javascript:alert(1)',
    'data:text/html,<script>alert(1)</script>', 'vbscript:msgbox(1)', 'file:///etc/passwd', 'blob:https://x/y', 'ftp://x/y', '', '   ', null, undefined, 42];
  for (const c of cattivi) {
    assert.equal(indirizzoSicuro(c), null, String(c));
  }
});
