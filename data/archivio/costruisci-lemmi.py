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
Scrive lemmi-3000.tsv (i primi 3000) e lemmi-500.tsv (i primi 500 fra le parole piene, senza volgarità).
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
tutte = [voce(x, n) for x, n in righe]
scrivi("lemmi-3000.tsv", tutte[:3000])
cinquecento = [v for v in tutte if not ({"volgare", "grammaticale"} & set(v[2].split(",")))][:500]
scrivi("lemmi-500.tsv", cinquecento)
print(f"lemmi distinti: {len(tutte)}; scritti: 3000 e {len(cinquecento)}")
