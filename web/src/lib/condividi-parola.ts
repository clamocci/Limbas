// SPDX-License-Identifier: AGPL-3.0-or-later
// «Condividi come immagine»: la parola in vetrina (o una parola dell'archivio) disegnata nel browser su un canvas 4:5 (1080 × 1350),
// mai mandata a un server. Sul telefono «Condividi…» (Web Share API con il file); sul computer «Scarica l'immagine» e «Copia il link».
// Mockup: docs/Da fare/2026-12-09-revisione-ui (schermata 4). Niente indirizzo del sito nell'immagine; la licenza sì, perché CC BY-SA
// la chiede, e la fonte in piccolo se la forma ne ha una. I testi si disegnano solo con fillText: mai HTML.
import '../styles/condividi.css';
import { COLORE_LINGUA, NOME_LINGUA, SIGLA_LINGUA } from './lingue';
import { LICENZA, nomiFonti, type Credito } from './fonte';
import { conDaCondivisione, contaCondivisione } from './metriche';

export const LARGHEZZA = 1080;
export const ALTEZZA = 1350;
const CARTA = '#FCFAF5', INCHIOSTRO = '#1C1A17', GRIGIO = '#9A9184', LINEA = '#DFD8CD', TESTO = '#3A362F';
const SERIF = "'Bodoni Moda', Georgia, serif", MONO = "'IBM Plex Mono', ui-monospace, monospace", SANS = "'Archivo', sans-serif";
const MAX_FORME = 3;

export type FormaImmagine = { text: string; language: string; credit?: Credito | null };
export type DatiImmagine = { parola: string; categoria: string; forme: FormaImmagine[] };

/** Riduce il corpo finché il testo sta nella larghezza data (ma non sotto `minimo`). */
function adatta(ctx: CanvasRenderingContext2D, testo: string, famiglia: string, peso: string, corpo: number, larghezza: number, minimo = 40) {
  let c = corpo;
  for (; c > minimo; c -= 4) {
    ctx.font = `${peso} ${c}px ${famiglia}`;
    if (ctx.measureText(testo).width <= larghezza) break;
  }
  ctx.font = `${peso} ${c}px ${famiglia}`;
  return c;
}

/**
 * Le forme in ordine (al massimo tre) e ciò che il piede deve dire: la licenza si ricava dalle forme disegnate, mai una fissa.
 * Una forma importata dal volume a licenza riservata non porta «CC BY-SA»: si cita la fonte con la pagina e si dice che è riservata.
 * `licenza` (a destra, in grande) c'è solo se almeno una forma è sotto CC BY-SA (importata libera o scritta da una persona).
 */
export function formeDaDisegnare(forme: FormaImmagine[]) {
  const viste = new Set<string>();
  const uniche = forme.filter((f) => !viste.has(`${f.language}\n${f.text}`) && !!viste.add(`${f.language}\n${f.text}`));
  const scelte = uniche.slice(0, MAX_FORME);
  const fonti = new Set<string>();
  for (const f of scelte) {
    const c = f.credit;
    if (!c) continue;
    if (c.license === LICENZA) fonti.add(`${nomiFonti(c)}, ${LICENZA}`);
    else {
      const nome = c.sources.map((x) => x.name).join('; ');
      fonti.add(c.license === 'riservata' ? `${nome}${/standard ortografico/i.test(nome) ? ', © Istituto Bellieni' : ''} · con permesso` : `${nome}, ${c.license}`);
    }
  }
  const licenza = scelte.some((f) => !f.credit || f.credit.license === LICENZA) ? LICENZA : null;
  return { scelte, fonti: [...fonti], licenza };
}

export async function disegnaImmagine(d: DatiImmagine): Promise<HTMLCanvasElement> {
  // I caratteri del sito si caricano a richiesta: senza questo il canvas userebbe quelli di ripiego.
  await Promise.all([`600 100px ${SERIF}`, `italic 400 40px ${SERIF}`, `400 24px ${MONO}`, `400 28px ${SANS}`].map((f) => document.fonts.load(f).catch(() => [])));
  const canvas = document.createElement('canvas');
  canvas.width = LARGHEZZA;
  canvas.height = ALTEZZA;
  const ctx = canvas.getContext('2d')!;
  const M = 90, W = LARGHEZZA - 2 * M;
  ctx.fillStyle = CARTA;
  ctx.fillRect(0, 0, LARGHEZZA, ALTEZZA);
  ctx.textBaseline = 'alphabetic';

  // testata
  ctx.fillStyle = INCHIOSTRO;
  ctx.font = `600 40px ${SERIF}`;
  ctx.letterSpacing = '12px';
  ctx.textAlign = 'left';
  ctx.fillText('LIMBAS', M, 130);
  ctx.fillStyle = GRIGIO;
  ctx.font = `400 28px ${MONO}`;
  ctx.letterSpacing = '3px';
  ctx.textAlign = 'right';
  ctx.fillText('PAROLA IN VETRINA', LARGHEZZA - M + 3, 130);
  ctx.letterSpacing = '0px';

  const { scelte, fonti, licenza } = formeDaDisegnare(d.forme);

  // la parola subito sotto la testata, poi la categoria
  ctx.textAlign = 'left';
  ctx.fillStyle = INCHIOSTRO;
  adatta(ctx, d.parola, SERIF, '600', 250, W, 90);
  ctx.fillText(d.parola, M, 400);
  ctx.fillStyle = '#6B655C';
  ctx.font = `italic 400 58px ${SERIF}`;
  ctx.fillText(d.categoria, M, 480);

  // forme: una riga ciascuna, sotto la parola
  const passo = 170, formeY = 560;
  ctx.strokeStyle = LINEA;
  ctx.lineWidth = 2;
  ctx.beginPath(); ctx.moveTo(M, formeY); ctx.lineTo(M + W, formeY); ctx.stroke();
  scelte.forEach((f, i) => {
    const y = formeY + i * passo + 105;
    const colore = COLORE_LINGUA[f.language] ?? '#6B655C';
    const nome = NOME_LINGUA[f.language] ?? f.language;
    // la lingua a destra: sigla in cornice, nome, pallino
    const sg = SIGLA_LINGUA[f.language] ?? f.language.slice(0, 3).toUpperCase();
    ctx.font = `400 30px ${MONO}`;
    const largSigla = ctx.measureText(sg).width + 18;
    ctx.strokeStyle = colore;
    ctx.fillStyle = colore;
    ctx.lineWidth = 2;
    ctx.strokeRect(M + W - largSigla, y - 36, largSigla, 46);
    ctx.textAlign = 'center';
    ctx.fillText(sg, M + W - largSigla / 2, y - 2);
    ctx.textAlign = 'right';
    ctx.fillStyle = TESTO;
    ctx.font = `400 40px ${SANS}`;
    ctx.fillText(nome, M + W - largSigla - 18, y - 2);
    const xNome = M + W - largSigla - 18 - ctx.measureText(nome).width;
    ctx.fillStyle = colore;
    ctx.beginPath(); ctx.arc(xNome - 26, y - 14, 11, 0, 2 * Math.PI); ctx.fill();
    // la forma a sinistra, nel colore della lingua
    ctx.textAlign = 'left';
    adatta(ctx, f.text, SERIF, '600', 110, xNome - 80 - M, 48);
    ctx.fillStyle = colore;
    ctx.fillText(f.text, M, y + 18);
    ctx.strokeStyle = LINEA;
    ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(M, formeY + (i + 1) * passo); ctx.lineTo(M + W, formeY + (i + 1) * passo); ctx.stroke();
  });

  // piede: archivio e, se vale, la licenza; sotto, la fonte di ogni forma (una riga per licenza)
  const righe = fonti.slice(0, 3);
  const yPiede = ALTEZZA - 70 - righe.length * 40 - 50;
  ctx.fillStyle = GRIGIO;
  ctx.font = `400 36px ${SANS}`;
  ctx.textAlign = 'left';
  ctx.fillText('Archivio delle lingue di Sardegna', M, yPiede);
  if (licenza) {
    ctx.textAlign = 'right';
    ctx.fillText(licenza, LARGHEZZA - M, yPiede);
  }
  ctx.textAlign = 'left';
  righe.forEach((r, i) => {
    adatta(ctx, r, SANS, '400', 27, W, 16);
    ctx.fillText(r, M, yPiede + 56 + i * 40);
  });
  return canvas;
}

const aBlob = (c: HTMLCanvasElement) => new Promise<Blob>((ok, no) => c.toBlob((b) => (b ? ok(b) : no(new Error('immagine'))), 'image/png'));
const nomeFile = (parola: string) => `limbas-${parola.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'parola'}.png`;

function mk<K extends keyof HTMLElementTagNameMap>(tag: K, cls = '', testo = '') {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (testo) e.textContent = testo;
  return e;
}

let inApertura = false;

function iconaCondividi() {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  for (const [k, v] of Object.entries({ width: '18', height: '18', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.8', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' })) s.setAttribute(k, v);
  const p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  p.setAttribute('d', 'M12 15V4M8 8l4-4 4 4M5 13v6h14v-6');
  s.append(p);
  return s;
}

/** La finestra con l'immagine già pronta e i tre gesti. Si chiude con Esc, con × o fuori (è un <dialog> modale). Un doppio clic ne apre una sola. */
export async function apriCondividi(d: DatiImmagine, link: string, da: HTMLElement) {
  if (inApertura || document.querySelector('.cond-dialogo')) return;
  inApertura = true;
  try { return await costruisci(d, link, da); } finally { inApertura = false; }
}

async function costruisci(d: DatiImmagine, indirizzoPagina: string, da: HTMLElement) {
  const link = conDaCondivisione(indirizzoPagina);
  const dialogo = mk('dialog', 'cond-dialogo');
  dialogo.setAttribute('aria-labelledby', 'cond-t');
  const corpo = mk('div', 'cond-corpo');
  const chiudi = mk('button', 'cond-chiudi', '×');
  chiudi.type = 'button';
  chiudi.setAttribute('aria-label', 'Chiudi');
  const canvas = await disegnaImmagine(d);
  canvas.className = 'cond-img';
  canvas.setAttribute('role', 'img');
  canvas.setAttribute('aria-label', `Immagine della parola «${d.parola}» da condividere`);
  const dx = mk('div', 'cond-dx');
  const titolo = mk('h2', '', `Condividi «${d.parola}»`);
  titolo.id = 'cond-t';
  const stato = mk('p', 'cond-stato');
  stato.setAttribute('role', 'status');

  const blob = await aBlob(canvas);
  const file = new File([blob], nomeFile(d.parola), { type: 'image/png' });
  const bottoni: HTMLElement[] = [];
  if (navigator.canShare?.({ files: [file] })) {
    const b = mk('button', 'cond-b pieno');
    b.append(iconaCondividi(), 'Condividi…');
    b.type = 'button';
    b.dataset.gesto = 'condividi';
    b.addEventListener('click', async () => {
      contaCondivisione('immagine');
      try { await navigator.share({ files: [file], title: `${d.parola} · Limbas`, url: link }); }
      catch (e) { if ((e as Error).name !== 'AbortError') stato.textContent = 'Non sono riuscito ad aprire la condivisione: scarica l\'immagine.'; }
    });
    bottoni.push(b);
  }
  const scarica = mk('button', `cond-b${bottoni.length ? '' : ' pieno'}`, 'Scarica l\'immagine');
  scarica.type = 'button';
  scarica.dataset.gesto = 'scarica';
  scarica.addEventListener('click', () => {
    const a = mk('a');
    a.href = URL.createObjectURL(blob);
    a.download = file.name;
    a.click();
    contaCondivisione('immagine');
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    stato.textContent = 'Immagine scaricata.';
  });
  const copia = mk('button', 'cond-b', 'Copia il link');
  copia.type = 'button';
  copia.dataset.gesto = 'copia';
  copia.addEventListener('click', async () => {
    contaCondivisione('link');
    try { await navigator.clipboard.writeText(link); stato.textContent = 'Link copiato.'; }
    catch { stato.textContent = 'Non sono riuscito a copiare il link.'; }
  });
  bottoni.push(scarica, copia);

  dx.append(titolo, mk('p', '', 'L\'immagine si crea qui, sul tuo dispositivo: non la mandiamo a nessun server.'), ...bottoni, stato,
    mk('p', 'cond-piccolo', `Verticale (4:5), ${LARGHEZZA} × ${ALTEZZA} px. Con la parola, le forme, la lingua e la licenza.`));
  corpo.append(canvas, dx, chiudi);
  dialogo.append(corpo);
  document.body.append(dialogo);
  const fine = () => { dialogo.close(); };
  chiudi.addEventListener('click', fine);
  dialogo.addEventListener('click', (e) => { if (e.target === dialogo) fine(); });
  dialogo.addEventListener('close', () => { dialogo.remove(); da.focus(); });
  dialogo.showModal();
  return { canvas, blob };
}
