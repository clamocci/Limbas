# Parole da tradurre (archivio)

Elenco dei lemmi italiani più usati, ricavato da fonti libere, da proporre ai volontari. Si carica con `make parole`.

| File | Che cos'è |
|---|---|
| `lemmi-10000.tsv` | I 10000 lemmi per frequenza, con le note. Le prime 3000 righe sono il **nucleo** (`Unit.Core`): l'elenco da tradurre per primo e il «N di 3000» del sito; le altre sono parole in più |
| `correzioni-lemmi.tsv` | Esclusioni e aggiunte a mano, ognuna col suo motivo (azioni `escludi`, `tieni`, `aggiungi`, `genere`, `unisci`); lo legge `costruisci-lemmi.py` |
| `lemmi-500.tsv` | I primi 500 fra le parole piene (nomi, verbi, aggettivi, avverbi), senza volgarità né parole grammaticali: il primo pacchetto da tradurre |
| `costruisci-lemmi.py` | Come si ottengono (si può rifare) |
| `scarica-fonti.sh` | Scarica le due fonti in `data/archivio/fonti/` (fuori da git) |
| `wikimedia/<lingua>.tsv` | Forme da Wikimedia (CC BY-SA 4.0), con fonte e indirizzo per riga: `make forme-wikimedia` |
| `sassarese-standard.tsv` | Forme da un volume usato con permesso dell'Istituto Bellieni, citando la fonte (`make forme`) |
| `ATTRIBUZIONE.md` | Fonti e licenze |

Colonne: `posizione`, `lemma`, `categoria` (nome m, nome f, verbo, aggettivo, avverbio, pronome, determinante, preposizione, congiunzione, interiezione, altro), `frequenza` (conteggio, non una percentuale), `nota`, `forme_viste` (le forme del corpus che portano a quel lemma).

Note nella colonna `nota`: `volgare`; `grammaticale` (parole che le lingue di Sardegna trattano con regole proprie, da tradurre con più cura);
`categoria incerta` (più del 90 % della frequenza viene da forme che potrebbero essere anche di un'altra parola: il lemma va bene, la categoria è da controllare).

## Regole oltre il nucleo
Le prime 3000 righe restano quelle di sempre, tolti i difetti corretti (`correzioni-lemmi.tsv`). Dalla 3001 in poi un lemma entra solo se:
non è di categoria incerta (salvo riga `tieni`), è sostenuto da forme che non appartengono anche a un lemma più frequente,
non è una parola straniera né un alterato (`-ino`, `-one`, `-accio`… di un lemma già presente) e non è escluso a mano.
Le parole di tutti i giorni e del sardo che il corpus non vede (corpo, cucina, casa, campagna, numeri, colori…) si aggiungono con righe `aggiungi`
(note `aggiunta a mano`). Dopo ogni modifica si rilegge un campione a caso e si dichiara la percentuale di errori.

## Limiti da conoscere
- Il corpus è fatto di **sottotitoli**: pende verso il parlato (molti verbi, pochi oggetti concreti: «pane» è al 1589° posto, «pistola» al 473°).
- Un lemma in più categorie compare una volta per categoria («solo» avverbio e aggettivo), se la seconda pesa almeno il 10 %.
- **Non c'è il significato**: «porta» (nome) e «porta» (verbo) sono righe diverse, ma «tipo» o «carta» hanno più sensi dentro la stessa categoria. Il significato lo aggiunge chi cura l'archivio.
- La ripartizione delle forme ambigue è una stima, non un'analisi grammaticale. Le righe `categoria incerta` vanno guardate a mano.
- Morph-it! è del 2009: mancano parole nuove (smartphone, selfie) e qualche forma.

# Esempi d'uso dei significati (`esempi-significati.tsv`)

**Da rileggere.** Per ogni parola che in `lemmi-10000.tsv` ha più categorie (68 parole, 138 righe, tutte nel nucleo) un esempio **italiano**
di uso quotidiano, con la parola fra asterischi: il sito lo mostra evidenziata nella pagina della parola, per far
scegliere il significato. Nessuna frase sarda.

Colonne: `lemma`, `categoria`, `esempio`, `nota`. Dove `esempio` è vuoto la categoria non ha un uso sensato (lo dice la
nota): il sito mostra solo il nome grammaticale. Le righe con una nota sono quelle da guardare per prime.
Il file è incluso nell'API quando si costruisce: dopo una modifica serve ricostruire (`make up-app`).
