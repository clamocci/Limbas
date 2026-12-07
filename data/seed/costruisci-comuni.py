#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
#
# Rigenera comuni-sardegna.tsv: tutti i comuni della Sardegna, con il punto del loro centro abitato.
# Fonti (vedi ATTRIBUZIONE.md), entrambe CC BY 4.0:
#   - nomi, province e codici: confini amministrativi ISTAT via openpolis/geojson-italy (ora guglielmo/geojson-italy);
#   - latitudine e longitudine: ISTAT, «Località puntuali» delle basi territoriali 2021, la località capoluogo
#     (CENTRO_CL = 1) di ogni comune, convertita da WGS84 UTM 32N a gradi. I confini servono solo ad abbinarla al comune.
#
# Uso:
#   curl -o /tmp/r20.geojson \
#     https://raw.githubusercontent.com/openpolis/geojson-italy/master/geojson/limits_R_20_municipalities.geojson
#   curl -o /tmp/localita.zip https://www.istat.it/storage/cartografia/basi_territoriali/2021/LocalitaPuntuali_21.zip
#   unzip -j /tmp/localita.zip '*.csv' -d /tmp/localita
#   python3 data/seed/costruisci-comuni.py /tmp/r20.geojson /tmp/localita/Localita_2021_Point.csv
#
# La colonna «lingua» NON viene dalla fonte: la hanno solo i paesi scritti accanto alla mappa nella home
# (web/src/pages/index.astro). Nessuna deduzione per gli altri.
import csv
import json
import math
import os
import sys

LINGUA = {
    'Sassari': 'sdc', 'Porto Torres': 'sdc', 'Sorso': 'sdc',
    'Alghero': 'algherese',
    'Ozieri': 'src', 'Bonorva': 'src', 'Macomer': 'src', 'Bosa': 'src',
    'Carloforte': 'tabarchino', 'Calasetta': 'tabarchino',
    'Tempio Pausania': 'sdn', 'La Maddalena': 'sdn', 'Arzachena': 'sdn',
    'Nuoro': 'nuorese', 'Orgosolo': 'nuorese', 'Orune': 'nuorese',
    'Cagliari': 'sro', 'Oristano': 'sro',
}


def gradi(x, y):
    """Da WGS84 UTM fuso 32N (metri) a (latitudine, longitudine): formule inverse di Transverse Mercator."""
    a, f, k0 = 6378137.0, 1 / 298.257223563, 0.9996
    e2 = f * (2 - f)
    e1 = (1 - math.sqrt(1 - e2)) / (1 + math.sqrt(1 - e2))
    mu = y / k0 / (a * (1 - e2 / 4 - 3 * e2**2 / 64 - 5 * e2**3 / 256))
    p = (mu + (3 * e1 / 2 - 27 * e1**3 / 32) * math.sin(2 * mu) + (21 * e1**2 / 16 - 55 * e1**4 / 32) * math.sin(4 * mu)
         + (151 * e1**3 / 96) * math.sin(6 * mu) + (1097 * e1**4 / 512) * math.sin(8 * mu))
    ep2 = e2 / (1 - e2)
    c, t = ep2 * math.cos(p)**2, math.tan(p)**2
    n = a / math.sqrt(1 - e2 * math.sin(p)**2)
    r = a * (1 - e2) / (1 - e2 * math.sin(p)**2)**1.5
    d = (x - 500000) / (n * k0)
    lat = p - (n * math.tan(p) / r) * (d**2 / 2 - (5 + 3 * t + 10 * c - 4 * c**2 - 9 * ep2) * d**4 / 24
                                       + (61 + 90 * t + 298 * c + 45 * t**2 - 252 * ep2 - 3 * c**2) * d**6 / 720)
    lon = (d - (1 + 2 * t + c) * d**3 / 6 + (5 - 2 * c + 28 * t - 3 * c**2 + 8 * ep2 + 24 * t**2) * d**5 / 120) / math.cos(p)
    return math.degrees(lat), 9 + math.degrees(lon)


def dentro(lat, lon, geometria):
    """Il punto sta nel poligono (o multipoligono) del comune? Regola pari-dispari, buchi compresi."""
    poligoni = geometria['coordinates'] if geometria['type'] == 'MultiPolygon' else [geometria['coordinates']]
    for anelli in poligoni:
        tocca = False
        for anello in anelli:
            for (x1, y1), (x2, y2) in zip(anello, anello[1:] + anello[:1]):
                if (y1 > lat) != (y2 > lat) and lon < (x2 - x1) * (lat - y1) / (y2 - y1) + x1:
                    tocca = not tocca
        if tocca:
            return True
    return False


def capoluoghi(path):
    with open(path, encoding='latin-1', newline='') as f:
        righe = [r for r in csv.DictReader(f, delimiter='\t') if r['COD_REG'] == '20' and r['CENTRO_CL'] == '1']
    return [gradi(float(r['POINT_X'].replace(',', '.')), float(r['POINT_Y'].replace(',', '.'))) for r in righe]


def main(path, localita):
    with open(path, encoding='utf-8') as f:
        feature = json.load(f)['features']
    comuni = [x['properties'] for x in feature]
    nomi = {c['name'] for c in comuni}
    mancanti = set(LINGUA) - nomi
    if mancanti:
        sys.exit(f'Paesi della mappa non trovati nella fonte: {sorted(mancanti)}')
    punti = capoluoghi(localita)
    punto = {}
    for x in feature:
        trovati = [p for p in punti if dentro(*p, x['geometry'])]
        if len(trovati) != 1:
            sys.exit(f"{x['properties']['name']}: {len(trovati)} capoluoghi dentro il confine, ne serve uno solo.")
        punto[x['properties']['com_catasto_code']] = trovati[0]
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'comuni-sardegna.tsv')
    with open(out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('catasto\tistat\tnome\tprovincia\tlingua\tlat\tlon\n')
        for c in sorted(comuni, key=lambda c: c['name'].casefold()):
            lat, lon = punto[c['com_catasto_code']]
            f.write('\t'.join([c['com_catasto_code'], c['com_istat_code'], c['name'], c['prov_name'], LINGUA.get(c['name'], ''),
                               f'{lat:.5f}', f'{lon:.5f}']) + '\n')
    print(f'{len(comuni)} comuni in {out}')


if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit('uso: costruisci-comuni.py <limits_R_20_municipalities.geojson> <Localita_2021_Point.csv>')
    main(sys.argv[1], sys.argv[2])
