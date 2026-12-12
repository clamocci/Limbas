# Contribuire a Limbas

Grazie. Si può contribuire in tre modi: **dati** (parole, forme, proverbi, correzioni), **codice** (sito, API, strumenti) e **segnalazioni** (difetti, idee). Si scrive in italiano o in inglese.
Partecipando accetti il [Codice di condotta](CODE_OF_CONDUCT.md). Un difetto di sicurezza **non** si segnala con una issue pubblica: [SECURITY.md](SECURITY.md).

## Le regole sui dati (le più importanti)

Limbas è un archivio condiviso e tutto ciò che contiene si ridistribuisce con licenza libera. Perciò:

1. **Niente testi protetti.** Non copiare parole, esempi, definizioni, frasi da dizionari, grammatiche, libri, siti o app che non hanno una licenza libera. «Si trova su internet» non è una licenza.
   In particolare **non si usa il Wikizionario italiano** per le forme sarde (molte voci copiano un dizionario protetto) e il caricatore lo rifiuta. Nel dubbio, **non copiare**: apri una issue e chiedi.
2. **Solo fonti con licenza libera scritta**: pubblico dominio (autore morto da più di 70 anni), CC0, CC BY, CC BY-SA, o un permesso scritto di chi ha i diritti, che dica che si può pubblicare con la licenza del progetto.
   I dati dell'Istituto «Camillo Bellieni» sono usati sul sito con un permesso che vale solo per quello: **non stanno nel repository** e non se ne aggiungono.
3. **Ogni dato dichiara la sua fonte**: nome, indirizzo (o titolo, curatori, editore, anno e pagina) e licenza, riga per riga dove il file ha le colonne `fonte`, `indirizzo`, `licenza`, e comunque nel `ATTRIBUZIONE.md` della cartella.
   Chi riusa una fonte CC BY-SA mantiene l'attribuzione e dice cosa ha cambiato.
4. **Ciò che sai tu, perché lo dici così nel tuo paese, è un dato tuo**: puoi proporlo (dal sito, o con una pull request) e passa da un curatore. Dichiara il paese e la lingua o la varietà; non mescolare varietà diverse nella stessa riga.
5. **Le varianti sono tutte legittime**: non si «corregge» una grafia in un'altra solo perché è diversa. Se una forma ha più grafie attestate, si tengono tutte con la loro fonte.
6. **Niente dati di persone**: né email, né nomi, né voci registrate di altri, né immagini, senza il loro permesso. I dati d'esempio sono inventati.
7. **Licenza dei tuoi dati**: contribuendo, li rilasci con **CC BY-SA 4.0** (come il resto dei dati), tranne se la fonte ne impone un'altra e lo dichiari.

Prima di inviare dati: controlla che `make parole`, `make forme-wikimedia`, `make cultura` o il caricatore interessato li leggano senza errori, e che le colonne siano quelle del file che cambi.

## Il codice

```bash
cp deploy/.env.example deploy/.env && make up-app        # come provarlo in locale: README
dotnet test backend/Limbas.slnx                          # backend (serve Docker: Testcontainers)
cd web && npm ci && npm test && npm run build            # sito
node --test deploy/gate/test/*.test.mjs                  # servizio dell'accesso
make e2e                                                  # prove nel browser, su un ambiente a parte
```

- **Ogni cambiamento di comportamento ha la sua prova** (unitaria, di integrazione o nel browser). Una correzione di un difetto comincia da una prova che lo mostra.
- **Il database**: se cambi il modello, aggiungi la migration (`dotnet ef migrations add …`); la CI controlla che il modello e le migration coincidano. L'API entra con un ruolo non superutente (`limbas_app`):
  non fare affidamento su permessi che quel ruolo non ha.
- **Niente segreti, mai**: né chiavi né password vere, né indirizzi di server, nemmeno «temporanei». I valori d'esempio sono finti e lo dicono.
- Il sito deve restare usabile da telefono e da tastiera.
<!-- REUSE-IgnoreStart -->
- Intestazione di licenza: i file nuovi portano `SPDX-License-Identifier: AGPL-3.0-or-later` (codice) in testa; i dati sono coperti da [REUSE.toml](REUSE.toml). Un `reuse lint` pulito è benvenuto.
<!-- REUSE-IgnoreEnd -->
- Cambiamenti grandi (una pagina nuova, un modello nuovo): apri prima una issue per parlarne.

## Commit e pull request

- **Firma ogni commit** con `git commit -s`: aggiunge la riga `Signed-off-by: Nome <email>`, con cui dichiari di avere il diritto di inviare il contributo con la licenza del progetto
  ([Developer Certificate of Origin](https://developercertificate.org/)). Una pull request con commit non firmati non si unisce. Per aggiungere la firma ai commit già fatti: `git rebase --signoff origin/develop`.
- Messaggi di commit in italiano (o in inglese), nel formato `tipo(ambito): cosa e perché`, per esempio `fix(web): la ricerca ignora gli accenti nelle forme in catalano`.
- Parti da `develop` e apri la pull request verso `develop`. Pull request piccole e su un tema solo; compila il modello che compare.
- La CI deve essere verde. Chi mantiene il progetto rivede il codice; per i dati delle lingue conta anche il parere dei curatori di quella lingua.
- Per le pull request da persone nuove la CI parte solo dopo l'approvazione di chi mantiene (è una protezione, non una diffidenza).

## Domande

Apri una issue, scegliendo il modello più vicino. Per tutto il resto: `supporto@limbas.app`.
