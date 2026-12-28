// SPDX-License-Identifier: AGPL-3.0-or-later

// Caddy con i soli moduli che Limbas usa, ricompilato con un Go e dipendenze aggiornate (le versioni stanno in go.mod).
// È l'elenco di `modules/standard` senza il server ACME (`caddypki/acmeserver`), che qui non serve e porta dipendenze in più.
// In go.mod le librerie di smallstep sono più nuove di quelle chieste da Caddy: le precedenti si portano dietro go-jose v3, vulnerabile e senza
// correzione. `caddypki` non si può togliere: lo importa `caddytls`, cioè anche ACME.
package main

import (
	caddycmd "github.com/caddyserver/caddy/v2/cmd"

	_ "github.com/caddyserver/caddy/v2/caddyconfig/caddyfile"
	_ "github.com/caddyserver/caddy/v2/modules/caddyevents"
	_ "github.com/caddyserver/caddy/v2/modules/caddyevents/eventsconfig"
	_ "github.com/caddyserver/caddy/v2/modules/caddyfs"
	_ "github.com/caddyserver/caddy/v2/modules/caddyhttp/standard"
	_ "github.com/caddyserver/caddy/v2/modules/caddypki"
	_ "github.com/caddyserver/caddy/v2/modules/caddytls"
	_ "github.com/caddyserver/caddy/v2/modules/caddytls/distributedstek"
	_ "github.com/caddyserver/caddy/v2/modules/caddytls/standardstek"
	_ "github.com/caddyserver/caddy/v2/modules/filestorage"
	_ "github.com/caddyserver/caddy/v2/modules/logging"
	_ "github.com/caddyserver/caddy/v2/modules/metrics"
)

func main() {
	caddycmd.Main()
}
