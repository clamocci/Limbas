# Fonti e licenze dell'elenco delle parole

- **Frequenze delle forme**: [FrequencyWords](https://github.com/hermitdave/FrequencyWords) di Hermit Dave, lista italiana
  del 2018 ricavata da **[OpenSubtitles](http://www.opensubtitles.org/)**. Codice MIT, **contenuti CC BY-SA 4.0** (dal suo
  README). Il corpus chiede di citare P. Lison e J. Tiedemann, *OpenSubtitles2016: Extracting Large Parallel Corpora from
  Movie and TV Subtitles*, LREC 2016.
- **Forme, lemmi e categorie**: [Morph-it!](https://docs.sslmit.unibo.it/doku.php?id=resources:morph-it) 0.4.8, di Marco Baroni ed
  Eros Zanchetta (Università di Trento e Bologna), usato secondo la licenza
  **[CC BY-SA 2.0](https://creativecommons.org/licenses/by-sa/2.0/)** (è a doppia licenza: si sceglie questa).

L'elenco finale (`lemmi-10000.tsv`, 10000 lemmi) contiene solo lemma, categoria e conteggi derivati; le righe aggiunte a mano (`correzioni-lemmi.tsv`, nota `aggiunta a mano`) sono scelte nostre e non vengono dalle fonti.

## Compatibilità delle licenze
Le due fonti hanno versioni diverse di CC BY-SA (4.0 e 2.0). L'elenco è ridistribuito con la **CC BY-SA 4.0**, la licenza dei dati di Limbas: la CC BY-SA 2.0 (sezione 4b)
permette di distribuire un'opera derivata con una versione successiva della stessa licenza. L'elenco contiene solo lemma, categoria e conteggi derivati, senza i testi dei sottotitoli.
Non è un parere legale: chi ha dubbi può aprire una issue.

# Forme in sassarese (volume dell'Istituto Bellieni, non nel repository)

Singole parole con la traduzione scritta nel testo, tratte da *Standard ortografico della lingua turritana o sassarese*,
a cura di Mario L. Marras, Riccardo Mura, Maurizio Virdis; © Istituto di Studi e Ricerche «Camillo Bellieni», «Proprietà
letteraria riservata»; EDES, 2022, ISBN 978-88-6025-588-4. La colonna `pagina` dice dove si trova ciascuna.
Nessuna forma con asterisco (sconsigliate), niente frasi, niente varianti di Stintino.

**Permesso dell'Istituto Bellieni ricevuto l'11/12/2026**: forme e modi di dire si possono usare, citando sempre la fonte (titolo, curatori, EDES 2022, pagina). Non sono sotto CC BY-SA.
Nel database restano marcate `riservata` (licenza propria, non CC BY-SA); in produzione serve `ALLOW_RESERVED_FORMS=true` (`deploy/PRODUZIONE.md`).

Il file delle forme (`sassarese-standard.tsv`) e quello dei modi di dire (pagine 72-76) **non sono in questo repository**: stanno fuori, in una cartella privata, e si caricano con `make forme` e `make frasario`, con la stessa marcatura `riservata`.

# Forme da Wikimedia (`wikimedia/<lingua>.tsv`)

Licenza di tutte: **[Creative Commons Attribuzione - Condividi allo stesso modo 4.0](https://creativecommons.org/licenses/by-sa/4.0/deed.it)**
(CC BY-SA 4.0). Il materiale è fornito senza garanzie (sezione 5 della licenza). Ogni riga porta la fonte e l'indirizzo
della voce originale (colonne `fonte`, `indirizzo`; più fonti separate da ` | `): gli autori di ciascuna sono elencati nella
cronologia di quella pagina.

| Fonte | Autori | File |
|---|---|---|
| [Wikizionario sardo nell'Incubator](https://incubator.wikimedia.org/wiki/Wt/sc) (revisione nell'indirizzo) | i contributori del Wikizionario sardo | `src`, `sro`, `nuorese` |
| [Wikizionario inglese](https://en.wiktionary.org/wiki/Appendix:Swadesh_lists_for_Italian_languages), liste Swadesh: moduli [italiano, rev. 76374976](https://en.wiktionary.org/w/index.php?title=Module:Swadesh/data/it&oldid=76374976) e [sardo «Logudorese», rev. 62358260](https://en.wiktionary.org/w/index.php?title=Module:Swadesh/data/sc/Logudorese&oldid=62358260) | i contributori del Wikizionario inglese | `src` |
| [Wikizionario inglese](https://en.wiktionary.org/wiki/Wiktionary:Main_Page), voci in sardo con un significato etichettato «Logudorese» (15/12/2026; la revisione di ogni voce è nell'indirizzo, e il lemma italiano di ciascuna è scelto da noi dal significato inglese) | i contributori del Wikizionario inglese | `src` |
| [Wikizionario catalano](https://ca.wiktionary.org/wiki/Categoria:Alguer%C3%A8s), voci marcate «alguerès» (revisione nell'indirizzo) | i contributori del Wikizionario catalano | `algherese` |

`sdc.tsv`, `sdn.tsv` e `tabarchino.tsv` sono vuoti: nessuna fonte pubblicabile.

**Escluso: il Wikizionario italiano** (anche via Kaikki). Dichiara CC BY-SA, ma molte voci sarde copiano il dizionario
protetto di Antonino Rubattu, *Dizionario universale della lingua di Sardegna*. Il caricatore rifiuta ogni
file che lo cita e in produzione l'API non parte se il database ne contiene. Una forma che c'è anche lì resta solo se
una delle fonti in tabella la dà da sé, ed è attribuita a quella.

**Modifiche fatte** (7/12/2026): estratti solo gli abbinamenti fra un lemma di `lemmi-10000.tsv` e una forma di cui la fonte
dichiara la varietà; dall'Incubator presa la prima forma del campo (senza il plurale e senza il grassetto); righe uguali di
più fonti unite in una. Nessuna grafia corretta. Nessun parlante le ha ancora riviste. I contributi anteriori a giugno 2023
possono essere in CC BY-SA 3.0, che permette di ridistribuire l'adattamento in 4.0.

Chi ripubblica queste forme deve tenere fonte, indirizzo e licenza, dire se le ha cambiate e usare la stessa licenza.

