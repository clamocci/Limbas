#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
#
# Rigenera comuni-sardegna.tsv: tutti i comuni della Sardegna.
# Fonte: confini amministrativi ISTAT via openpolis/geojson-italy (ora guglielmo/geojson-italy), CC BY 4.0.
#
# Uso:
#   curl -o /tmp/r20.geojson \
#     https://raw.githubusercontent.com/openpolis/geojson-italy/master/geojson/limits_R_20_municipalities.geojson
#   python3 data/seed/costruisci-comuni.py /tmp/r20.geojson
#
# La colonna «lingua» NON viene dalla fonte: la hanno solo i paesi scritti accanto alla mappa nella home
# (web/src/pages/index.astro). Nessuna deduzione per gli altri.
import json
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


def main(path):
    with open(path, encoding='utf-8') as f:
        comuni = [x['properties'] for x in json.load(f)['features']]
    nomi = {c['name'] for c in comuni}
    mancanti = set(LINGUA) - nomi
    if mancanti:
        sys.exit(f'Paesi della mappa non trovati nella fonte: {sorted(mancanti)}')
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'comuni-sardegna.tsv')
    with open(out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('catasto\tistat\tnome\tprovincia\tlingua\n')
        for c in sorted(comuni, key=lambda c: c['name'].casefold()):
            f.write('\t'.join([c['com_catasto_code'], c['com_istat_code'], c['name'], c['prov_name'], LINGUA.get(c['name'], '')]) + '\n')
    print(f'{len(comuni)} comuni in {out}')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit('uso: costruisci-comuni.py <limits_R_20_municipalities.geojson>')
    main(sys.argv[1])
