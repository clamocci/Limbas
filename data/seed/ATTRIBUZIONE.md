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

La colonna `lingua` **non viene dalla fonte**: la hanno solo i diciotto paesi scritti accanto alla mappa nella home.
Per tutti gli altri è vuota, e il sito non propone nessuna lingua.
