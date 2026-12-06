# Dati della dimostrazione (F0)

`comuni.json` — i due comuni della dimostrazione, Bitti (areale nuorese) e Sèrramanna (areale
campidanese), scelti per mostrare un contrasto dialettale reale (nord/sud) nell'Atlante.
`voci.json` — le cinque parole, ciascuna con una `forma` per comune.

## ATTENZIONE: niente di questo è verificato

Comuni, classificazione dialettale, forme scritte **e** audio sono segnaposto scelti per
collaudare l'interfaccia — non dati raccolti sul campo né controllati da un curatore della
lingua. In particolare:

- I file in `audio/` **non sono registrazioni vere**: sono toni sintetici generati via script,
  usati solo per collaudare il lettore audio.
- Le forme scritte (`voci.json`) e la classificazione dialettale (`comuni.json`) sono scelte a
  mano per la demo. Alcune seguono un tratto reale e documentato (l'innalzamento delle vocali
  finali del campidanese: *pane→pani*, *maestrale→maistrali*), ma nessuna forma è stata
  verificata da un parlante o da un curatore.

Il piano di sviluppo chiede per F0 "registrazioni vere di un comune": prima che questa
dimostrazione sia mostrata a chiunque per la richiesta di finanziamento, **tutto va sostituito**
con dati raccolti davvero — audio autentico (stesso schema di nome file, `<parola>-<comune>.wav`,
stesso formato mono a 22kHz o superiore) e forme riviste da chi la lingua la parla.
