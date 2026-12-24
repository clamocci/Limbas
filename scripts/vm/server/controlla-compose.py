# SPDX-License-Identifier: AGPL-3.0-or-later
"""Controlla un compose (`docker compose config --format json`) prima che il comando del rilascio lo usi.

Uso: controlla-compose.py config.json <prefisso delle immagini>. Esce con 1 e dice perché se il compose chiede privilegi,
cartelle o risorse del server, immagini che non sono di Limbas o volumi di altri.
"""
import json
import sys

VIETATE = ('privileged', 'devices', 'device_cgroup_rules', 'pid', 'ipc', 'uts', 'userns_mode', 'network_mode', 'cgroup', 'cgroup_parent',
           'volumes_from', 'build', 'runtime', 'gpus', 'sysctls', 'credential_spec', 'post_start', 'pre_stop', 'use_api_socket',
           'develop', 'provider', 'models', 'group_add', 'secrets',
           # nessun servizio legge file del server (il rilascio passa --no-env-resolution, così restano in vista)
           'env_file', 'label_file')
CAPACITA = {'CHOWN', 'DAC_OVERRIDE', 'FOWNER', 'SETGID', 'SETUID', 'NET_BIND_SERVICE'}


def problemi(c, prefisso):
    progetto = c.get('name', '')
    for nome, s in c.get('services', {}).items():
        for chiave in VIETATE:
            if s.get(chiave):
                yield f'{nome}: {chiave}'
        if not s.get('image', '').startswith(prefisso):
            yield f'{nome}: immagine {s.get("image")}'
        for v in s.get('volumes') or []:
            if v.get('type') != 'volume':
                yield f'{nome}: montaggio di tipo {v.get("type")}'
        if set(s.get('cap_add') or []) - CAPACITA:
            yield f'{nome}: capacità {s.get("cap_add")}'
        if s.get('security_opt') not in (None, [], ['no-new-privileges:true']):
            yield f'{nome}: security_opt {s.get("security_opt")}'
    for nome, v in (c.get('volumes') or {}).items():
        v = v or {}
        if v.get('driver') not in (None, 'local') or v.get('driver_opts') or v.get('external') or v.get('name') != f'{progetto}_{nome}':
            yield f'volume {nome}'
    for nome, n in (c.get('networks') or {}).items():
        n = n or {}
        if n.get('external') or n.get('driver') not in (None, 'bridge') or n.get('name') != f'{progetto}_{nome}':
            yield f'rete {nome}'
    for nome, x in (c.get('configs') or {}).items():
        if set(x or {}) - {'name', 'content'}:
            yield f'config {nome}: solo testo scritto nel compose'
    if c.get('secrets'):
        yield 'secrets'


if __name__ == '__main__':
    with open(sys.argv[1], encoding='utf-8') as f:
        trovati = list(problemi(json.load(f), sys.argv[2]))
    for p in trovati:
        print(p, file=sys.stderr)
    sys.exit(1 if trovati else 0)
