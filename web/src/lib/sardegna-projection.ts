// SPDX-License-Identifier: AGPL-3.0-or-later
// Same projection used to build the coastline in components/SardegnaMap.astro
// (see web/scripts/build-sardegna-map.py): equirectangular, longitude scaled
// by cos(mean latitude of the main island), fitted to the 0..360 x 0..664.5
// viewBox. Use this to place a pin for any real lon/lat so it lands in the
// right spot on that map.
const K = 0.7647608727776488;
const MIN_X = 6.2198901870284;
const MIN_Y = -41.259140833974;
const SCALE = 277.6760805311622;

export function projectSardegna(lon: number, lat: number): { x: number; y: number } {
  const x = (lon * K - MIN_X) * SCALE;
  const y = (-lat - MIN_Y) * SCALE;
  return { x, y };
}
