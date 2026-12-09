# Fonte dell'elenco dei comuni (`comuni-sardegna.tsv`)

Confini amministrativi **ISTAT** (situazione al 1° gennaio 2026) via
[openpolis/geojson-italy](https://github.com/openpolis/geojson-italy) (oggi `guglielmo/geojson-italy`), **CC BY 4.0**.
È la stessa fonte del contorno della Sardegna sul sito. Dal file regionale si tengono solo nome, provincia e codici.
Scaricato il 7 dicembre 2026; si rigenera con `costruisci-comuni.py`.

La colonna `catasto` è il codice stabile del comune: i codici ISTAT dei comuni sardi sono cambiati con la riforma del 2026.

Le colonne `lat` e `lon` vengono da **ISTAT**, «Località puntuali» delle
[basi territoriali 2021](https://www.istat.it/notizia/basi-territoriali-e-variabili-censuarie/)
(`LocalitaPuntuali_21.zip`), licenza **CC BY 4.0** ([note legali ISTAT](https://www.istat.it/note-legali/)).
Per ogni comune si prende il punto della località capoluogo (il centro abitato, non il centro del territorio).
**Modifiche**: coordinate convertite da WGS84 UTM 32N a gradi, arrotondate a cinque decimali e abbinate al comune
attuale con i confini di cui sopra. Scaricato il 7 dicembre 2026.

La colonna `lingua` **non viene dai confini ISTAT**: viene da `lingua-per-comune.json`, la lingua di tutti i 377 comuni.
È un dato derivato dalla mappa «Sardinia Language Map» di **Dch**, Wikimedia Commons, **CC BY-SA 3.0**
([pagina del file](https://commons.wikimedia.org/wiki/File:Sardinia_Language_Map.png)): per ogni comune si è letto il colore
della mappa nel punto del comune, con la correzione a mano di Luras e La Maddalena: sulla mappa di Dch sono corsi, ma per il sito sono
galluresi, e li abbiamo assegnati a mano al gallurese. È quindi un adattamento, e **questo dato è rilasciato CC BY-SA** (4.0, che la 3.0 permette), con
l'attribuzione a Dch. Le zone dell'Atlante (`web/src/lib/atlante-zone-dati.ts`) sono i confini comunali ISTAT (CC BY 4.0)
uniti per lingua da `web/scripts/zone-lingue.py`, e portano la stessa attribuzione.
