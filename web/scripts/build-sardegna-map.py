#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
#
# Rigenera il contorno della Sardegna usato in src/lib/sardegna-path.ts (SardegnaMap.astro e la home)
# e le costanti di proiezione in src/lib/sardegna-projection.ts.
#
# Fonte: confini amministrativi ISTAT via openpolis/geojson-italy (licenza
# CC-BY-4.0). Non è un disegno a mano: è geometria reale, semplificata.
#
# Uso:
#   curl -o /tmp/regions.geojson \
#     https://raw.githubusercontent.com/openpolis/geojson-italy/master/geojson/limits_IT_regions.geojson
#   python3 build-sardegna-map.py /tmp/regions.geojson
#
# Stampa il path SVG e le costanti di proiezione: vanno incollate a mano nei
# due file sopra (nessuna dipendenza di build da questo script).

import json
import math
import sys

RDP_EPSILON = 0.015   # gradi; più alto = meno punti, forma più semplice
TARGET_WIDTH = 360    # larghezza del viewBox SVG


def shoelace_area(ring):
    a = 0.0
    n = len(ring)
    for i in range(n):
        x1, y1 = ring[i]
        x2, y2 = ring[(i + 1) % n]
        a += x1 * y2 - x2 * y1
    return abs(a) / 2.0


def perp_dist(pt, a, b):
    (x, y), (ax, ay), (bx, by) = pt, a, b
    dx, dy = bx - ax, by - ay
    if dx == 0 and dy == 0:
        return math.hypot(x - ax, y - ay)
    t = ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)
    px, py = ax + t * dx, ay + t * dy
    return math.hypot(x - px, y - py)


def rdp(points, eps):
    if len(points) < 3:
        return points
    a, b = points[0], points[-1]
    idx, dmax = -1, 0.0
    for i in range(1, len(points) - 1):
        d = perp_dist(points[i], a, b)
        if d > dmax:
            idx, dmax = i, d
    if dmax > eps:
        left = rdp(points[: idx + 1], eps)
        right = rdp(points[idx:], eps)
        return left[:-1] + right
    return [a, b]


def main(geojson_path):
    sys.setrecursionlimit(10000)
    data = json.load(open(geojson_path, encoding="utf-8"))
    feat = next(f for f in data["features"] if f["properties"].get("reg_name") == "Sardegna")
    polys = feat["geometry"]["coordinates"]
    main_ring = max(polys, key=lambda p: shoelace_area(p[0]))[0]

    simplified = rdp(main_ring, RDP_EPSILON)

    mean_lat = sum(lat for _, lat in main_ring) / len(main_ring)
    k = math.cos(math.radians(mean_lat))

    def project(lon, lat):
        return lon * k, -lat

    proj = [project(lo, la) for lo, la in main_ring]
    minx = min(p[0] for p in proj)
    maxx = max(p[0] for p in proj)
    miny = min(p[1] for p in proj)
    maxy = max(p[1] for p in proj)
    scale = TARGET_WIDTH / (maxx - minx)
    height = (maxy - miny) * scale

    def to_svg(lon, lat):
        x, y = project(lon, lat)
        return (x - minx) * scale, (y - miny) * scale

    pts = [to_svg(lo, la) for lo, la in simplified]
    path_d = "M " + " L ".join(f"{x:.1f} {y:.1f}" for x, y in pts) + " Z"

    print(f"points: {len(simplified)}")
    print(f"viewBox: 0 0 {TARGET_WIDTH} {height:.1f}")
    print()
    print("--- src/lib/sardegna-path.ts: SARDEGNA_PATH ---")
    print(path_d)
    print()
    print("--- src/lib/sardegna-projection.ts: constants ---")
    print(f"K = {k!r}")
    print(f"MIN_X = {minx!r}")
    print(f"MIN_Y = {miny!r}")
    print(f"SCALE = {scale!r}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print("uso: build-sardegna-map.py <regions.geojson>", file=sys.stderr)
        sys.exit(1)
    main(sys.argv[1])
