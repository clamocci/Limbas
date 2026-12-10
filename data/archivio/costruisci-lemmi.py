#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Dalle forme più frequenti dell'italiano ai lemmi da tradurre.

Uso (dalla radice del repository):
    data/archivio/scarica-fonti.sh
    python3 data/archivio/costruisci-lemmi.py [cartella-fonti] [cartella-uscita]

Passi:
 1. legge le frequenze delle forme (OpenSubtitles, CC BY-SA 4.0) e il lessico morfologico Morph-it!;
 2. toglie nomi propri, forme con cifre e ciò che Morph-it non conosce (parole straniere, errori);
 3. trasforma ogni forma nel suo lemma. Una forma ambigua («porta»: nome, verbo portare…) si divide fra i
    candidati in proporzione a quanto sono frequenti le loro forme NON ambigue (un solo ricalcolo);
 4. somma per lemma e categoria, ordina, segna le volgarità e le parole grammaticali.
Scrive lemmi-10000.tsv (i primi 10000, di cui i primi 3000 sono il «nucleo» che i volontari vedono come obiettivo) e
lemmi-500.tsv (i primi 500 fra le parole piene, senza volgarità).

Dopo il passo 4 si applicano le regole di qualità e `correzioni-lemmi.tsv` (vedi README):
 - le prime 3000 righe del vecchio elenco restano com'erano, salvo le esclusioni scritte nelle correzioni;
 - oltre quelle, una riga entra solo se: la categoria non è incerta; il lemma non è sostenuto solo da forme che sono anche
   di un altro lemma più frequente; non ha lettere straniere né finisce in consonante (salvo `tieni`); non è un alterato
   di una parola più frequente (gattino/gatto);
 - le correzioni possono escludere (`escludi`), tenere nonostante le regole (`tieni`) o aggiungere (`aggiungi`) una parola
   che le fonti non hanno (Morph-it! non conosce, per esempio, «capra»), o unire due righe dello stesso lemma (`unisci`), o cambiare il genere di un nome (`genere`: nella colonna
   `forme` la categoria giusta; la riga resta dov'è). Un `genere` cambia l'identità dell'unità nel database: va con una migration
   che sposta la riga (vedi `GenereDeiNomi`).
Il risultato è una proposta da rivedere a mano: il corpus è fatto di sottotitoli, quindi pende verso il parlato.
"""
import csv, re, sys, unicodedata
from collections import defaultdict
from pathlib import Path

fonti = Path(sys.argv[1] if len(sys.argv) > 1 else "data/archivio/fonti")
uscita = Path(sys.argv[2] if len(sys.argv) > 2 else "data/archivio")

INVARIABILI = {"avverbio", "congiunzione", "preposizione", "interiezione"}
PIENE = {"nome m", "nome f", "verbo", "aggettivo", "avverbio"}
def categoria(tag: str):
    base = tag.split(":")[0]
    if base == "NPR": return None                       # nomi propri: fuori
    if base == "NOUN-M": return "nome m"
    if base == "NOUN-F": return "nome f"
    if base in ("VER", "AUX", "MOD", "CAU", "ASP"): return "verbo"
    if base == "ADJ": return "aggettivo"
    if base == "ADV": return "avverbio"
    if base.startswith("PRO"): return "pronome"
    if base.startswith("ART") or base.startswith("DET"): return "determinante"
    if base == "PRE": return "preposizione"
    if base == "CON": return "congiunzione"
    if base == "INT": return "interiezione"
    return "altro"

# Volgarità: restano nella lista (un archivio le contiene) ma segnate, e fuori dalle prime 500.
VOLGARI = set("""cazzo cazzata merda culo stronzo stronza puttana puttanata troia fottere fregare vaffanculo figa
coglione coglioni minchia bastardo bastarda cagare cacca porco zoccola pompino sborra scopare scopata inculare
rompicoglioni incazzare incazzato""".split())
def norm(s): return unicodedata.normalize("NFC", s)

# 1. Morph-it: forma -> {(lemma, categoria)}
cand = defaultdict(set)
with open(fonti / "morph-it.utf8.txt", encoding="utf-8") as f:
    for riga in f:
        p = riga.rstrip("\n").split("\t")
        if len(p) != 3: continue
        forma, lemma, tag = norm(p[0]), norm(p[1]), p[2]
        c = categoria(tag)
        if c is None: continue
        cand[forma].add((lemma, c))
npr = set()
with open(fonti / "morph-it.utf8.txt", encoding="utf-8") as f:
    for riga in f:
        p = riga.rstrip("\n").split("\t")
        if len(p) == 3 and p[2].startswith("NPR"): npr.add(norm(p[0]))

# 2. frequenze delle forme
freq = []
with open(fonti / "it_50k.txt", encoding="utf-8") as f:
    for riga in f:
        p = riga.split()
        if len(p) != 2: continue
        forma = norm(p[0])
        if re.search(r"[0-9]", forma) or not re.fullmatch(r"[a-zàèéìíîòóùú]+", forma): continue   # niente cifre né elisioni (c', l', un')
        if forma in cand: freq.append((forma, int(p[1])))
        # una forma che è solo nome proprio (non in cand) cade qui da sola

# 3. ripartizione delle forme ambigue: si parte dalle forme non ambigue e si ricalcola tre volte.
#    Una forma uguale al lemma (la forma «da dizionario») pesa il triplo: «numero» è più probabilmente il nome
#    «numero» che una forma del verbo raro «numerare».
stima = defaultdict(float)
for forma, n in freq:
    if len(cand[forma]) == 1: stima[next(iter(cand[forma]))] += n
for _ in range(3):
    tot = defaultdict(float); amb = defaultdict(float); forme_di = defaultdict(list)
    for forma, n in freq:
        c = cand[forma]
        # Le categorie invariabili (avverbio, congiunzione…) hanno una sola forma: non hanno forme «sicure» che le
        # sostengano, e senza questa regola «ora» sarebbe sempre il nome «ora» (che ha anche «ore»).
        pesi = {x: (max(stima[x], n) if (x[1] in INVARIABILI and x[0] == forma) else stima[x] + 1.0) * (3.0 if x[0] == forma else 1.0) for x in c}
        s_ = sum(pesi.values())
        for x in c:
            quota = n * pesi[x] / s_
            tot[x] += quota
            if len(c) > 1: amb[x] += quota
            forme_di[x].append((quota, forma))
    stima = tot

# 4. ordine e uscita
# Una stessa parola in più categorie: si tiene la principale e le altre solo se pesano almeno il 10 %
# (a parità vince l'ordine verbo, avverbio, aggettivo, nome: «no» è un avverbio, non un nome).
ORDINE = ["verbo", "avverbio", "aggettivo", "nome m", "nome f", "pronome", "determinante", "preposizione", "congiunzione", "interiezione", "numero", "altro"]
per_lemma = defaultdict(list)
for x, n in tot.items(): per_lemma[x[0]].append((n, -ORDINE.index(x[1]) if x[1] in ORDINE else -99, x))
tenute = {}
for lemma, lst in per_lemma.items():
    lst.sort(reverse=True)
    migliore = lst[0][0]
    viste = []
    for n, _, x in lst:
        if n >= 0.10 * migliore and n not in viste:     # un pari merito esatto è solo una ripartizione: vince il primo
            tenute[x] = n; viste.append(n)
righe = sorted(tenute.items(), key=lambda kv: -kv[1])
def scrivi(nome, elenco):
    with open(uscita / nome, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, delimiter="\t", lineterminator="\n")
        w.writerow(["posizione", "lemma", "categoria", "frequenza", "nota", "forme_viste"])
        for i, (x, n, nota, forme) in enumerate(elenco, 1):
            w.writerow([i, x[0], x[1], round(n), nota, " ".join(forme)])
def voce(x, n):
    nota = []
    if x[0] in VOLGARI: nota.append("volgare")
    if x[1] not in PIENE: nota.append("grammaticale")
    if amb[x] / n > 0.9: nota.append("categoria incerta")   # quasi tutta la frequenza viene da forme ambigue
    forme = [f for _, f in sorted(forme_di[x], reverse=True)[:4]]
    return (x, n, ",".join(nota), forme)

# 5. regole di qualità e correzioni
NUCLEO = 3000
TOTALE = 10000
lemtot = defaultdict(float)
for x, n in tot.items(): lemtot[x[0]] += n
def sostenuto(x):
    """Frequenza delle forme di x che non sono anche di un altro lemma più frequente. Zero = lemma nato solo da forme altrui."""
    n = lemtot[x[0]]
    return sum(q for q, f in forme_di[x] if all(lemtot[y[0]] <= n for y in cand[f] if y[0] != x[0]))

correzioni = {"escludi": {}, "tieni": {}, "aggiungi": {}, "genere": {}, "unisci": {}}
with open(Path(__file__).with_name("correzioni-lemmi.tsv"), encoding="utf-8") as f:
    rd = csv.reader((r for r in f if not r.startswith("#")), delimiter="\t", quoting=csv.QUOTE_NONE)
    assert next(rd) == ["azione", "lemma", "categoria", "forme", "motivo"], "intestazione di correzioni-lemmi.tsv"
    for r in rd:
        if len(r) != 5 or r[0] not in correzioni or not r[4].strip(): sys.exit(f"correzioni-lemmi.tsv: riga sbagliata o senza motivo: {r}")
        correzioni[r[0]][(r[1], r[2])] = r[3]
def in_correzioni(tabella, x):
    return (x[0], x[1]) in correzioni[tabella] or (x[0], "*") in correzioni[tabella]
# «unisci»: la riga indicata (categoria) sparisce e la sua frequenza e le sue forme passano alla riga della categoria scritta in `forme`
# (lo stesso lemma). Serve ai nomi come «dito», il cui plurale in -a («dita») nasce come un secondo lemma femminile. Le posizioni si
# ricalcolano e l'elenco si riempie con le righe successive, come sempre.
for (lemma, da), a in correzioni["unisci"].items():
    sorg, dest = (lemma, da), (lemma, a)
    if sorg not in tot or dest not in tot: sys.exit(f"correzioni-lemmi.tsv: unisci «{lemma}»: servono sia «{da}» sia «{a}»")
    tot[dest] += tot.pop(sorg)
    unite = defaultdict(float)
    for q, f in forme_di[dest] + forme_di.pop(sorg): unite[f] += q      # una forma comune a tutte e due si somma, non si ripete
    forme_di[dest] = [(q, f) for f, q in unite.items()]
    amb[dest] += amb.pop(sorg, 0.0)
righe = sorted(((x, n) for x, n in tot.items() if x in tenute), key=lambda kv: -kv[1]) if correzioni["unisci"] else righe
corpus = {}
with open(fonti / "it_50k.txt", encoding="utf-8") as f:
    for riga in f:
        p_ = riga.split()
        if len(p_) == 2: corpus[norm(p_[0])] = int(p_[1])
def somma_forme(forme):
    return sum(corpus.get(f, 0) for f in forme.split() if f != "-")

VOCALI = set("aeiouàèéìòù")
STRANIERE = set("jkwxy")
def alterato_di(x, n):
    """gattino → gatto: un alterato di una parola più frequente, della stessa categoria."""
    l = x[0]
    for suf in ("ino", "ina", "etto", "etta", "ello", "ella", "uccio", "uccia", "accio", "accia", "otto", "otta", "ucolo", "ellino", "ellina", "atina"):
        if l.endswith(suf) and len(l) - len(suf) >= 3:
            radice = l[: -len(suf)]
            for fin in "oae":
                base = (radice + fin, x[1])
                if base != x and tot.get(base, 0) >= 3 * n: return True
            if x[1] == "verbo": continue
    return False

def passa_le_regole(x, n):
    if in_correzioni("tieni", x): return True
    if amb[x] / n > 0.9: return False                                 # categoria incerta
    if sostenuto(x) <= 0: return False                                # nato solo da forme di un altro lemma
    l = x[0]
    if l.startswith("ecco") or re.search(r"(.)\1\1", l): return False        # «eccone», «ahhh»: combinazioni, non lemmi
    principale = max(forme_di[x])[1] if forme_di[x] else l
    if principale in npr and principale != l: return False                   # sostenuto soprattutto da un nome proprio (libare ← Libano)
    if len(l) < 3 and x[1] in ("nome m", "nome f", "verbo", "aggettivo"): return False
    if STRANIERE & set(l) or l.endswith(("é", "ée")): return False   # lettere o accento che l'italiano non usa
    if x[1] in ("nome m", "nome f", "aggettivo") and l[-1] not in VOCALI: return False   # parole straniere (trailer, tapis)
    if alterato_di(x, n): return False
    return True

# il «vecchio ordine»: i primi 3000 di prima restano, salvo le esclusioni
tenute_righe = []
riviste = set()          # righe «tieni» riviste a mano: niente nota di categoria incerta; con le forme indicate, frequenza da quelle
for i, (x, n) in enumerate(righe, 1):
    if in_correzioni("escludi", x): continue
    if i <= NUCLEO: tenute_righe.append((x, n, False)); continue
    if not passa_le_regole(x, n): continue
    forme = correzioni["tieni"].get(x, "-")
    if in_correzioni("tieni", x): riviste.add(x)
    if forme != "-": n = float(somma_forme(forme))
    tenute_righe.append((x, n, False))
# le aggiunte a mano: frequenza = somma delle forme del corpus indicate, mai inventata; sostituiscono la riga automatica
# (che aveva una frequenza troppo bassa o era stata scartata), tranne nelle prime 3000 che restano com'erano
nucleo_prima = {x for x, _, _ in tenute_righe[:NUCLEO]}
for (lemma, cat), forme in correzioni["aggiungi"].items():
    x = (lemma, cat)
    if x in nucleo_prima: continue
    n = somma_forme(forme) or 1
    for f in forme.split():
        if f != "-": forme_di[x].append((corpus.get(f, 0), f))
    amb[x] = 0.0
    tenute_righe = [r for r in tenute_righe if r[0] != x]
    tenute_righe.append((x, float(n), True))
tenute_righe.sort(key=lambda r: -r[1])
# una riga del vecchio nucleo che le aggiunte spingono oltre la posizione 3000 vale come le altre: se non passa le regole, esce
vecchio_nucleo = nucleo_prima
dopo = []
for r in tenute_righe:
    if len(dopo) >= NUCLEO and r[0] in vecchio_nucleo and not r[2] and not passa_le_regole(r[0], r[1]): continue
    dopo.append(r)
tenute_righe = dopo
# i 10000: le aggiunte restano sempre, il taglio toglie le ultime delle altre
forzate = sum(1 for r in tenute_righe if r[2])
da_tenere, altre = [], 0
for r in tenute_righe:
    if r[2]: da_tenere.append(r)
    elif altre < TOTALE - forzate: da_tenere.append(r); altre += 1
tutte = []
for x, n, a_mano in da_tenere:
    v = voce(x, n)
    nota = v[2]
    if x in riviste: nota = ",".join(t for t in nota.split(",") if t and t != "categoria incerta") or "rivista a mano"
    if a_mano and not nota: nota = "aggiunta a mano"
    tutte.append((v[0], v[1], nota, v[3]))
# «genere»: la riga resta dov'è (stessa posizione, stesso lemma) e cambia solo la categoria, scritta nella colonna `forme`.
# Se la categoria nuova esiste già per quel lemma la riga sarebbe un doppione: si ferma, non si decide da soli.
for (lemma, vecchia), nuova in correzioni["genere"].items():
    if nuova not in ("nome m", "nome f") or vecchia not in ("nome m", "nome f"): sys.exit(f"correzioni-lemmi.tsv: genere vale solo fra nome m e nome f: {lemma}")
    if any(v[0] == (lemma, nuova) for v in tutte): sys.exit(f"correzioni-lemmi.tsv: «{lemma}» ha già la riga «{nuova}»: sarebbe un doppione")
    trovate = [i for i, v in enumerate(tutte) if v[0] == (lemma, vecchia)]
    if len(trovate) != 1: sys.exit(f"correzioni-lemmi.tsv: «{lemma}» «{vecchia}» non c'è nell'elenco")
    v = tutte[trovate[0]]
    tutte[trovate[0]] = ((lemma, nuova), v[1], v[2], v[3])
scrivi("lemmi-10000.tsv", tutte[:TOTALE])
cinquecento = [v for v in tutte if not ({"volgare", "grammaticale"} & set(v[2].split(",")))][:500]
scrivi("lemmi-500.tsv", cinquecento)
print(f"lemmi distinti: {len(righe)}; scritti: {min(len(tutte), TOTALE)} e {len(cinquecento)}")
