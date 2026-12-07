# Parole da tradurre (archivio)

Elenco dei lemmi italiani più usati, ricavato da fonti libere, da proporre ai volontari. **Non è ancora nel database**:
prima lo rivede Claudio.

| File | Che cos'è |
|---|---|
| `lemmi-3000.tsv` | I primi 3000 lemmi per frequenza, con le note |
| `lemmi-500.tsv` | I primi 500 fra le parole piene (nomi, verbi, aggettivi, avverbi), senza volgarità né parole grammaticali: il primo pacchetto da tradurre |
| `costruisci-lemmi.py` | Come si ottengono (si può rifare) |
| `scarica-fonti.sh` | Scarica le due fonti in `data/archivio/fonti/` (fuori da git) |
| `wikimedia/<lingua>.tsv` | Forme da Wikimedia (CC BY-SA 4.0), con fonte e indirizzo per riga: `make forme-wikimedia` |
| `sassarese-standard.tsv` | Forme da un volume di proprietà riservata: solo in locale (`make forme`) |
| `ATTRIBUZIONE.md` | Fonti e licenze |

Colonne: `posizione`, `lemma`, `categoria` (nome m, nome f, verbo, aggettivo, avverbio, pronome, determinante, preposizione, congiunzione, interiezione, altro), `frequenza` (conteggio, non una percentuale), `nota`, `forme_viste` (le forme del corpus che portano a quel lemma).

Note nella colonna `nota`: `volgare`; `grammaticale` (parole che le lingue di Sardegna trattano con regole proprie, da tradurre con più cura);
`categoria incerta` (più del 90 % della frequenza viene da forme che potrebbero essere anche di un'altra parola: il lemma va bene, la categoria è da controllare).

## Limiti da conoscere
- Il corpus è fatto di **sottotitoli**: pende verso il parlato (molti verbi, pochi oggetti concreti: «pane» è al 1589° posto, «pistola» al 473°).
- Un lemma in più categorie compare una volta per categoria («solo» avverbio e aggettivo), se la seconda pesa almeno il 10 %.
- **Non c'è il significato**: «porta» (nome) e «porta» (verbo) sono righe diverse, ma «tipo» o «carta» hanno più sensi dentro la stessa categoria. Il significato lo aggiunge chi cura l'archivio.
- La ripartizione delle forme ambigue è una stima, non un'analisi grammaticale. Le righe `categoria incerta` vanno guardate a mano.
- Morph-it! è del 2009: mancano parole nuove (smartphone, selfie) e qualche forma.

# Esempi d'uso dei significati (`esempi-significati.tsv`)

**Da rileggere.** Per ogni parola che in `lemmi-3000.tsv` ha più categorie (72 parole, 146 righe) un esempio **italiano**
di uso quotidiano, con la parola fra asterischi: il sito lo mostra evidenziata nella pagina della parola, per far
scegliere il significato. Nessuna frase sarda.

Colonne: `lemma`, `categoria`, `esempio`, `nota`. Dove `esempio` è vuoto la categoria non ha un uso sensato (lo dice la
nota): il sito mostra solo il nome grammaticale. Le righe con una nota sono quelle da guardare per prime.
Il file è incluso nell'API quando si costruisce: dopo una modifica serve ricostruire (`make up-app`).
