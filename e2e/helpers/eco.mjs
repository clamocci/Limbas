// SPDX-License-Identifier: AGPL-3.0-or-later
// Solo prove: rimanda le intestazioni che il proxy manda all'API, per verificare che l'IP del visitatore non si falsifichi.
import { createServer } from 'node:http';
createServer((req, res) => {
  res.writeHead(200, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify({ xff: req.headers['x-forwarded-for'] ?? null, proto: req.headers['x-forwarded-proto'] ?? null, host: req.headers.host, metodo: req.method, cookie: req.headers.cookie ?? null }));
}).listen(8080);
