// SPDX-License-Identifier: AGPL-3.0-or-later
// L'immagine di profilo: i controlli prima del ritaglio e il ritaglio stesso (mockup approvato, schermate 14-18).
// Il server rifà tutto: qui si evita di mandargli ciò che sappiamo già che non va.

export const MAX_BYTES = 2 * 1024 * 1024;
/** Il lato dell'immagine salvata: un quadrato fatto nel browser. */
export const LATO = 256;
/** Il quadrato che si vede nel tondo del ritaglio, in pixel dello schermo. */
export const TONDO = 216;
/** Il lato del riquadro del ritaglio: a zoom 1 l'immagine lo copre tutto, senza bande. */
export const AREA = 240;
/** Quanto si sposta il ritaglio con una freccia. */
export const PASSO = 8;

export const FORMATI = 'JPG, PNG o WebP';

/** Il tipo si legge dai primi byte, non dal nome né da ciò che dichiara il browser. */
export function tipoDaByte(b: Uint8Array): 'jpeg' | 'png' | 'webp' | null {
  if (b.length < 12) return null;
  if (b[0] === 0xff && b[1] === 0xd8 && b[2] === 0xff) return 'jpeg';
  if ([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a].every((v, i) => b[i] === v)) return 'png';
  const t = (from: number, s: string) => [...s].every((c, i) => b[from + i] === c.charCodeAt(0));
  if (t(0, 'RIFF') && t(8, 'WEBP')) return 'webp';
  return null;
}

/** Il messaggio per un file che non va bene, o null se si può ritagliare. */
export async function controllaFile(file: File): Promise<string | null> {
  const head = new Uint8Array(await file.slice(0, 12).arrayBuffer());
  if (!tipoDaByte(head)) return `Questo formato non va bene. Le immagini si scelgono in ${FORMATI}.`;
  if (file.size > MAX_BYTES) return `Questo file è troppo grande: ${(file.size / 1048576).toFixed(1).replace('.', ',')} MB. Il massimo è 2 MB. Le immagini si scelgono in ${FORMATI}.`;
  return null;
}

/** Il file come indirizzo `data:` — la politica dei contenuti del sito (img-src 'self' data:) non ammette gli indirizzi `blob:`. */
export function inDataUrl(blob: Blob): Promise<string> {
  return new Promise((ok, no) => {
    const r = new FileReader();
    r.onload = () => ok(String(r.result));
    r.onerror = () => no(r.error);
    r.readAsDataURL(blob);
  });
}

export type Ritaglio = { x: number; y: number; zoom: number };

/** Quanto ingrandire l'immagine perché il lato più corto riempia il riquadro (zoom 1). */
export const baseScala = (larghezza: number, altezza: number) => AREA / Math.min(larghezza || 1, altezza || 1);

/** Tiene lo spostamento dentro l'immagine: il tondo non esce mai dai suoi bordi. */
export function dentro(r: Ritaglio, larghezza: number, altezza: number): Ritaglio {
  const s = baseScala(larghezza, altezza) * r.zoom;
  const mx = Math.max(0, (larghezza * s - TONDO) / 2), my = Math.max(0, (altezza * s - TONDO) / 2);
  return { zoom: r.zoom, x: Math.max(-mx, Math.min(mx, r.x)), y: Math.max(-my, Math.min(my, r.y)) };
}

/** Dove disegnare l'immagine nel quadrato di LATO px per ottenere ciò che sta nel tondo. */
export function rettangolo(r: Ritaglio, larghezza: number, altezza: number) {
  const s = baseScala(larghezza, altezza) * r.zoom, k = LATO / TONDO;
  return { x: (-larghezza * s / 2 + r.x + TONDO / 2) * k, y: (-altezza * s / 2 + r.y + TONDO / 2) * k, w: larghezza * s * k, h: altezza * s * k };
}

/** Il quadrato di 256 px, fatto nel browser. Sul fondo del sito, perché un JPEG non ha trasparenze. */
export function ritaglia(img: HTMLImageElement, r: Ritaglio): Promise<Blob | null> {
  const c = document.createElement('canvas');
  c.width = c.height = LATO;
  const g = c.getContext('2d')!;
  g.fillStyle = '#F7F4EE';
  g.fillRect(0, 0, LATO, LATO);
  g.imageSmoothingQuality = 'high';
  const d = rettangolo(r, img.naturalWidth, img.naturalHeight);
  g.drawImage(img, d.x, d.y, d.w, d.h);
  return new Promise((ok) => c.toBlob(ok, 'image/jpeg', 0.9));
}

/** Manda l'immagine al server, dicendo a che punto è. */
export function carica(blob: Blob, progresso: (percento: number) => void): Promise<{ status: number; data: any }> {
  return new Promise((ok) => {
    const x = new XMLHttpRequest();
    x.open('PUT', '/api/v1/me/avatar');
    x.withCredentials = true;
    x.upload.addEventListener('progress', (e) => { if (e.lengthComputable) progresso(Math.round((100 * e.loaded) / e.total)); });
    x.addEventListener('load', () => { let data: any = null; try { data = JSON.parse(x.responseText); } catch { /* corpo vuoto */ } ok({ status: x.status, data }); });
    x.addEventListener('error', () => ok({ status: 0, data: null }));
    const form = new FormData();
    form.append('image', blob, 'profilo.jpg');
    x.send(form);
  });
}

/** Cosa dire per un rifiuto del server. */
export function messaggioErrore(status: number): string {
  if (status === 429) return 'Troppi tentativi. Riprova fra un po\'.';
  if (status === 422) return `Questo file non si riesce a leggere come immagine. Prova con un altro in ${FORMATI}.`;
  return 'Non sono riuscito a caricare l\'immagine. Riprova.';
}
