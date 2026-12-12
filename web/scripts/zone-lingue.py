#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
#
# Rigenera web/src/lib/atlante-zone-dati.ts: le zone delle lingue dell'Atlante, dai confini comunali ISTAT
# (openpolis/geojson-italy, CC BY 4.0, «Keep the ISTAT attribution»), uniti per lingua con data/seed/lingua-per-comune.json.
# Proietta con la stessa proiezione di sardegna-projection.ts, semplifica ogni arco condiviso una volta sola (i comuni vicini
# restano d'accordo), toglie i confini fra comuni della stessa lingua e scrive un path per lingua.
#
# Uso, dalla radice (il file dei confini si scarica fuori dal repository, 2 MB):
#   curl -L -o /tmp/lim.json https://raw.githubusercontent.com/openpolis/geojson-italy/master/geojson/limits_R_20_municipalities.geojson
#   python3 web/scripts/zone-lingue.py /tmp/lim.json
import json, os, sys, unicodedata
RADICE = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
src = sys.argv[1]
TOL = 0.35
d = json.load(open(src))
with open(os.path.join(RADICE, 'data', 'seed', 'comuni-sardegna.tsv'), encoding='utf-8') as f:
    api = {r.split('\t')[2] for r in f.read().split('\n')[1:] if r}
lp = json.load(open(os.path.join(RADICE, 'data', 'seed', 'lingua-per-comune.json'), encoding='utf-8'))
out = os.path.join(RADICE, 'web', 'src', 'lib', 'atlante-zone-dati.ts')
norm = lambda s: unicodedata.normalize('NFD', s).encode('ascii', 'ignore').decode().lower().replace("'", ' ').replace('-', ' ').split('/')[0].strip()
A = {norm(x): x for x in api}
K, MIN_X, MIN_Y, S = 0.7647608727776488, 6.2198901870284, -41.259140833974, 277.6760805311622
P = lambda lon, lat: ((lon * K - MIN_X) * S, (-lat - MIN_Y) * S)
anelli, diversi, mancano = [], [], []
for f in d['features']:
    nm = f['properties']['name']
    a = A.get(norm(nm))
    if not a: mancano.append(nm); continue
    if a != nm: diversi.append((nm, a))
    g = f['geometry']
    for poly in (g['coordinates'] if g['type'] == 'MultiPolygon' else [g['coordinates']]):
        for r in poly:
            pts = [tuple(round(c, 7) for c in p) for p in r]
            if pts[0] == pts[-1]: pts = pts[:-1]
            anelli.append((a, pts))
# Chi usa ogni vertice: un vertice è fisso dove cambia l'insieme degli anelli che lo usano.
uso = {}
for i, (_, pts) in enumerate(anelli):
    for p in pts: uso.setdefault(p, set()).add(i)
def dp(pts):
    if len(pts) < 3: return pts
    (x1, y1), (x2, y2) = P(*pts[0]), P(*pts[-1])
    dx, dy = x2 - x1, y2 - y1; L = (dx * dx + dy * dy) ** .5 or 1e-9
    best, bi = -1, 0
    for i in range(1, len(pts) - 1):
        x, y = P(*pts[i])
        dd = abs(dy * (x - x1) - dx * (y - y1)) / L if (dx or dy) else ((x - x1) ** 2 + (y - y1) ** 2) ** .5
        if dd > best: best, bi = dd, i
    if best <= TOL: return [pts[0], pts[-1]]
    return dp(pts[:bi + 1])[:-1] + dp(pts[bi:])
cache = {}
def arco(a):
    k = tuple(a); r = tuple(reversed(a))
    if k in cache: return cache[k]
    if r in cache: return list(reversed(cache[r]))
    cache[k] = dp(list(a)); return cache[k]
lingua_di = lambda nome: lp[nome]
archi = {}   # lingua -> lista di archi semplificati sul bordo della zona (verso dell'anello)
for i, (nome, pts) in enumerate(anelli):
    n = len(pts)
    fissi = [j for j in range(n) if uso[pts[j]] != uso[pts[j - 1]] or uso[pts[j]] != uso[pts[(j + 1) % n]] or len(uso[pts[j]]) > 2]
    if not fissi: fissi = [0, n // 3, 2 * n // 3]
    for j, s in enumerate(fissi):
        e = fissi[(j + 1) % len(fissi)]
        seg = pts[s:e + 1] if e > s else pts[s:] + pts[:e + 1]
        vicini = (uso[seg[1]] if len(seg) > 2 else uso[seg[0]] & uso[seg[-1]]) - {i}
        if any(lingua_di(anelli[v][0]) == lingua_di(nome) for v in vicini):
            continue   # confine fra due comuni della stessa lingua: dentro la zona
        archi.setdefault(lingua_di(nome), []).append(arco(seg))
per_lingua = {}
for lg, lista in archi.items():
    da = {}
    for a in lista: da.setdefault(a[0], []).append(a)
    usati, pezzi = set(), []
    for a in lista:
        if id(a) in usati: continue
        anello, cur = [], a
        while cur is not None and id(cur) not in usati:
            usati.add(id(cur)); anello += cur[:-1]
            cur = next((b for b in da.get(cur[-1], []) if id(b) not in usati), None)
        if len(anello) >= 3:
            pezzi.append('M' + ' '.join('%.1f %.1f' % P(*q) for q in anello) + 'Z')
    per_lingua[lg] = ''.join(pezzi)
if mancano or diversi: sys.exit(f'nomi che non combaciano: {mancano} {diversi}')
if set(lp) != api: sys.exit('lingua-per-comune.json e comuni-sardegna.tsv non hanno gli stessi comuni')
with open(out, 'w', encoding='utf-8', newline='\n') as f:
    f.write("// SPDX-" "License-Identifier: AGPL-3.0-or-later\n// Generato da web/scripts/zone-lingue.py: non si modifica a mano.\n"
            "// Zone: lingua per comune dalla «Sardinia Language Map» di Dch (Wikimedia Commons, CC BY-SA 3.0, adattata e rilasciata CC BY-SA);\n"
            "// confini: comuni ISTAT via openpolis/geojson-italy (CC BY 4.0). Un path per lingua nel viewBox della mappa.\n"
            "export const ZONE_LINGUE: Record<string, string> = " + json.dumps(per_lingua, separators=(',', ':'), indent=None).replace('","', '",\n  "').replace('{"', '{\n  "').replace('"}', '"\n}') + ";\n")
print('peso', os.path.getsize(out), 'vertici', sum(len(p) for _, p in anelli))
