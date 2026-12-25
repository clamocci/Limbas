# Script

## `release-develop.sh` — rilascio su develop dal proprio computer

Costruisce le cinque immagini di Limbas (`limbas-api`, `-web`, `-gate`, `-db`, `-proxy`), le carica su GHCR e aggiorna il server
via SSH, scrivendo nel suo `.env` lo sha rilasciato (`LIMBAS_TAG`). Istruzioni complete: `deploy/PRODUZIONE.md`, punti 5 e 14 e «Rilascio per sha».

```bash
cp scripts/.deploy.env.example scripts/.deploy.env     # e compilarlo
scripts/release-develop.sh --dry-run                    # cosa farebbe, senza costruire né caricare
scripts/release-develop.sh                              # test + immagini + backup + deploy
```

**Il repository è pubblico: nello script non c'è niente di personale.** Token, voce SSH del server, comando di backup e indirizzo del
sito stanno solo in `scripts/.deploy.env`, che il `.gitignore` esclude. Il modello versionato è `scripts/.deploy.env.example`.
Controllare sempre `git status` prima di un commit: `scripts/.deploy.env` non deve mai comparire.

Opzioni: `--skip-tests`, `--build-only`, `--deploy-only`, `--force-build`, `--skip-backup`, `--sha <sha>`, `--dopo-scambio` (solo per un rollback a prima della conversione del database, a nomi già scambiati: [deploy/PRODUZIONE.md](../deploy/PRODUZIONE.md)), `--dry-run`.
Le immagini il cui sorgente non è cambiato non si ricostruiscono (tag `src-<chiave>`, come per Macondo). Se un'immagine comincia a dipendere da
un altro percorso, va aggiunto all'elenco `IMAGES` dello script.
