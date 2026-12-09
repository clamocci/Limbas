// SPDX-License-Identifier: AGPL-3.0-or-later
// «Condividi come immagine»: la parola in vetrina (o una parola dell'archivio) disegnata nel browser su un canvas 4:5 (1080 × 1350),
// mai mandata a un server. Sul telefono «Condividi…» (Web Share API con il file); sul computer «Scarica l'immagine» e «Copia il link».
// Mockup: docs/Da fare/2026-12-09-revisione-ui (schermata 4). Niente indirizzo del sito nell'immagine; la licenza sì, perché CC BY-SA
// la chiede, e la fonte in piccolo se la forma ne ha una. I testi si disegnano solo con fillText: mai HTML.
import '../styles/condividi.css';
import { COLORE_LINGUA, NOME_LINGUA, SIGLA_LINGUA } from './lingue';
import { LICENZA, libera, nomiFonti, type Credito } from './fonte';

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

/** Le forme in ordine, al massimo tre, e la fonte di quelle importate (una riga, in piccolo). */
export function formeDaDisegnare(forme: FormaImmagine[]) {
  const viste = new Set<string>();
  const uniche = forme.filter((f) => !viste.has(`${f.language}\n${f.text}`) && !!viste.add(`${f.language}\n${f.text}`));
  const scelte = uniche.slice(0, MAX_FORME);
  const fonti = [...new Set(scelte.flatMap((f) => (libera(f.credit) ? [nomiFonti(f.credit)] : [])))];
  return { scelte, fonte: fonti.length ? `${fonti.join(', ')}, ${LICENZA}` : null };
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
  ctx.font = `600 34px ${SERIF}`;
  ctx.letterSpacing = '10px';
  ctx.textAlign = 'left';
  ctx.fillText('LIMBAS', M, 130);
  ctx.fillStyle = GRIGIO;
  ctx.font = `400 24px ${MONO}`;
  ctx.letterSpacing = '3px';
  ctx.textAlign = 'right';
  ctx.fillText('PAROLA IN VETRINA', LARGHEZZA - M + 3, 130);
  ctx.letterSpacing = '0px';

  const { scelte, fonte } = formeDaDisegnare(d.forme);
  const passo = 150, formeY = 1130 - scelte.length * passo;     // le forme stanno sopra il piede, tutte della stessa altezza

  // parola e categoria
  ctx.textAlign = 'left';
  ctx.fillStyle = INCHIOSTRO;
  const corpo = adatta(ctx, d.parola, SERIF, '600', 230, W, 80);
  const yParola = formeY - 150;
  ctx.fillText(d.parola, M, yParola);
  ctx.fillStyle = '#6B655C';
  ctx.font = `italic 400 46px ${SERIF}`;
  ctx.fillText(d.categoria, M, yParola + 30 + Math.round(corpo * 0.12) + 22);

  // forme
  ctx.strokeStyle = LINEA;
  ctx.lineWidth = 2;
  ctx.beginPath(); ctx.moveTo(M, formeY - 36); ctx.lineTo(M + W, formeY - 36); ctx.stroke();
  scelte.forEach((f, i) => {
    const y = formeY + i * passo + 70;
    const colore = COLORE_LINGUA[f.language] ?? '#6B655C';
    // la lingua a destra: pallino, nome, sigla
    const nome = NOME_LINGUA[f.language] ?? f.language;
    const sg = SIGLA_LINGUA[f.language] ?? f.language.slice(0, 3).toUpperCase();
    ctx.font = `400 24px ${MONO}`;
    const largSigla = ctx.measureText(sg).width + 14;
    ctx.fillStyle = colore;
    ctx.strokeStyle = colore;
    ctx.lineWidth = 2;
    ctx.strokeRect(M + W - largSigla, y - 28, largSigla, 36);
    ctx.textAlign = 'center';
    ctx.fillText(sg, M + W - largSigla / 2, y - 2);
    ctx.textAlign = 'right';
    ctx.fillStyle = TESTO;
    ctx.font = `400 32px ${SANS}`;
    ctx.fillText(nome, M + W - largSigla - 16, y - 2);
    const xNome = M + W - largSigla - 16 - ctx.measureText(nome).width;
    ctx.fillStyle = colore;
    ctx.beginPath(); ctx.arc(xNome - 22, y - 12, 9, 0, 2 * Math.PI); ctx.fill();
    // la forma a sinistra, nel colore della lingua
    ctx.textAlign = 'left';
    adatta(ctx, f.text, SERIF, '600', 92, xNome - 60 - M, 44);
    ctx.fillStyle = colore;
    ctx.fillText(f.text, M, y + 18);
    ctx.strokeStyle = LINEA;
    ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(M, formeY + (i + 1) * passo - 36 + 30); ctx.lineTo(M + W, formeY + (i + 1) * passo - 36 + 30); ctx.stroke();
  });

  // piede: archivio e licenza, e la fonte in piccolo
  ctx.fillStyle = GRIGIO;
  ctx.font = `400 28px ${SANS}`;
  ctx.textAlign = 'left';
  ctx.fillText('Archivio delle lingue di Sardegna', M, ALTEZZA - 90);
  ctx.textAlign = 'right';
  ctx.fillText(LICENZA, LARGHEZZA - M, ALTEZZA - 90);
  if (fonte) {
    ctx.textAlign = 'left';
    ctx.font = `400 22px ${SANS}`;
    adatta(ctx, fonte, SANS, '400', 22, W, 14);
    ctx.fillText(fonte, M, ALTEZZA - 50);
  }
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

/** La finestra con l'immagine già pronta e i tre gesti. Si chiude con Esc, con × o fuori (è un <dialog> modale). */
export async function apriCondividi(d: DatiImmagine, link: string, da: HTMLElement) {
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
    const b = mk('button', 'cond-b pieno', 'Condividi…');
    b.type = 'button';
    b.dataset.gesto = 'condividi';
    b.addEventListener('click', async () => {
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
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    stato.textContent = 'Immagine scaricata.';
  });
  const copia = mk('button', 'cond-b', 'Copia il link');
  copia.type = 'button';
  copia.dataset.gesto = 'copia';
  copia.addEventListener('click', async () => {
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
