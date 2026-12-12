# SPDX-License-Identifier: AGPL-3.0-or-later
"""Controlla la lezione (la colonna «categoria» di parole.tsv è quella dell'archivio): ogni frase usa solo parole, verbi e parole di servizio dell'elenco, e tutto l'elenco compare in almeno una frase."""
import csv, re
from pathlib import Path
Q = Path(__file__).parent
leggi = lambda n: list(csv.DictReader((Q / n).open(encoding='utf-8'), delimiter='\t', quoting=csv.QUOTE_NONE))
# Articoli, preposizioni, pronomi e possessivi: si imparano dentro le frasi, non si chiedono da soli.
SERVIZIO = set("il lo la i gli le l un una e di a in con non tu noi mio mia miei tuo".split())
pulisci = lambda s: re.findall(r"[a-zàèéìòù]+", re.sub(r'\(.\)', '', s.lower()))
parole, verbi, frasi = leggi('parole.tsv'), leggi('verbi.tsv'), leggi('frasi.tsv')
ARTICOLI = set("il lo la i gli le l".split())
forme = {p['parola']: ({p['parola']} | set(pulisci(p['forme_da_chiedere']))) - ARTICOLI for p in parole}
voci = {v['presente'] for v in verbi}
usate = set()
errori = []
for f in frasi:
    t = set(pulisci(f['frase'])); usate |= t
    fuori = t - SERVIZIO - voci - set().union(*forme.values())
    if fuori: errori.append(f"frase {f['n']}: fuori elenco {sorted(fuori)}")
for p, x in forme.items():
    if not x & usate: errori.append(f'parola mai usata: {p}')
for v in sorted(voci - usate): errori.append(f'voce di verbo mai usata: {v}')
for v in verbi:
    fuori = set(pulisci(v['esempio'])) - SERVIZIO - voci - set().union(*forme.values())
    if fuori: errori.append(f"esempio {v['verbo']} {v['persona']}: {sorted(fuori)}")
campi = sum(max(1, len(p['forme_da_chiedere'].split(' / '))) for p in parole)
print(f'{len(parole)} parole ({campi} campi), {len({v["verbo"] for v in verbi})} verbi ({len(verbi)} campi), {len(frasi)} frasi: {campi + len(verbi) + len(frasi)} risposte per lingua')
lemmi = [r['lemma'] for r in csv.DictReader((Q / '../../archivio/lemmi-10000.tsv').open(encoding='utf-8'), delimiter='\t', quoting=csv.QUOTE_NONE)][:3000]   # il nucleo
print('non sono nelle 3000:', [p['parola'] for p in parole if p['parola'] not in lemmi] or 'nessuna')
print('\n'.join(errori) or 'tutto a posto'); raise SystemExit(bool(errori))
