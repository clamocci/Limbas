# Limbas — indicazioni per chi lavora nel repository

## Modelli (regola per tutto il repo)

- Lo **sviluppo** (codice, test, migration, CI, script, e anche pagine e stili che realizzano un mockup approvato) lo fa sempre **Sonnet**.
- I **mockup** (le proposte di aspetto di pagine o design, prima del codice) li fa sempre **Opus**.
- Le **review** (del codice e di ogni altro lavoro) le fa sempre **Opus**.
- A **fine di ogni lavoro sul codice** la review con Opus si fa **sempre**, senza che Claudio lo chieda: prima di dire che è finito e prima di rilasciare. Una review per lavoro, sul diff dei commit del lavoro; si correggono i difetti veri e si riporta l'esito.
- Quando Claudio dice di **rilasciare**, i test si eseguono **sempre prima** (`scripts/release-develop.sh` senza `--skip-tests`, più gli E2E toccati): mai `--skip-tests`. Se qualcosa è rosso si dice e non si rilascia finché Claudio non decide.
- Non scambiarli, in nessun piano o attività.

## Generale

- Rispondere a Claudio in italiano.
- Segreti solo in `deploy/.env`, mai nel repository.
- `make reset` cancella il database: non usarlo senza chiedere.
