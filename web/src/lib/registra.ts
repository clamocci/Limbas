// SPDX-License-Identifier: AGPL-3.0-or-later
// La registrazione della voce nella pagina di una parola (mockup 4-8): microfono, 15 secondi al massimo, riascolto.
// L'audio resta nel browser finché non si manda; il server lo controlla e lo converte.
import { barre, contatore, durata, icona, suona, ferma as zitto } from './ascolta';
import { contaModulo } from './metriche';

export type StatoVoce = 'vuota' | 'pronta' | 'registra' | 'riascolto' | 'negata';
export const MAX_SECONDI = 15;
/** La versione del testo di consenso mostrato: il server rifiuta se è cambiata. */
export const VERSIONE_CONSENSO = 'voce-2026-12-13';
/** La lettura di una poesia («Cultura»): più lunga, con un consenso suo (lo stesso del server, `CultureReading.CurrentConsent`). */
export const MAX_SECONDI_LETTURA = 180;
export const VERSIONE_CONSENSO_LETTURA = 'lettura-2026-12-13';

/** Perché il server non ha preso la registrazione. */
export const AUDIO_NON_VA: Record<string, string> = {
  too_short: 'La registrazione è troppo corta: rifalla.',
  too_long: 'La registrazione dura più di 15 secondi: rifalla più breve.',
  too_big: 'La registrazione pesa troppo: rifalla più breve.',
  unsupported_type: 'Questo browser registra in un formato che non leggiamo. Puoi mandare il solo testo scritto.',
  unreadable: 'Non riesco a leggere la registrazione: rifalla.',
  missing: 'Manca la registrazione: rifalla.',
};

/** Lo stesso per la lettura di una poesia. */
export const LETTURA_NON_VA: Record<string, string> = {
  ...AUDIO_NON_VA,
  too_long: 'La registrazione dura più di 3 minuti: rifalla più breve.',
  unsupported_type: 'Questo browser registra in un formato che non leggiamo: la poesia resta senza registrazione.',
  consent_changed: 'Il testo del consenso è cambiato: ricarica la pagina.',
  too_many_requests: 'Hai mandato molte registrazioni in poco tempo: riprova fra un po\'.',
};

const FORMATI = ['audio/webm;codecs=opus', 'audio/webm', 'audio/mp4', 'audio/ogg;codecs=opus'];

const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;

export function registratore(cambiato: (stato: StatoVoce) => void, massimo = MAX_SECONDI) {
  let stato: StatoVoce = 'vuota';
  let flusso: MediaStream | null = null;
  let registra: MediaRecorder | null = null;
  let contesto: AudioContext | null = null;
  let blob: Blob | null = null;
  let indirizzo = '';
  let inizio = 0;
  let secondi = 0;
  let orologio = 0;
  /** Cambia a ogni «togli» o «chiudi»: ciò che arriva dopo non conta più. */
  let giro = 0;

  const chi = () => (document.querySelector<HTMLInputElement>('input[name=chi]:checked')?.value === 'other' ? 'other' : 'self');
  const spunte = () => (chi() === 'other' ? ['c-accordo', 'c-eta-altro'] : ['c-eta']);

  function disegnaConsenso() {
    $('consenso-io').hidden = chi() !== 'self';
    $('consenso-altro').hidden = chi() !== 'other';
    $('err-consenso-voce').hidden = true;
  }

  function mostra(s: StatoVoce) {
    stato = s;
    for (const k of ['vuota', 'pronta', 'registra', 'riascolto', 'negata']) $(`v-${k}`).hidden = k !== s;
    $('r-chi').hidden = s === 'vuota' || s === 'negata';
    $('r-consenso').hidden = s !== 'riascolto';
    $('voce-facoltativa').hidden = !(s === 'vuota' || s === 'negata');
    if (s === 'riascolto') disegnaConsenso();
    cambiato(s);
  }

  function spegni() {
    clearInterval(orologio);
    flusso?.getTracks().forEach((t) => t.stop());
    flusso = null;
    void contesto?.close().catch(() => {});
    contesto = null;
  }

  function butta() {
    giro++;
    zitto();
    if (registra && registra.state !== 'inactive') registra.stop();
    registra = null;
    spegni();
    if (indirizzo) URL.revokeObjectURL(indirizzo);
    indirizzo = '';
    blob = null;
  }

  async function microfono() {
    const mio = giro;
    try {
      if (!navigator.mediaDevices?.getUserMedia || typeof MediaRecorder === 'undefined') throw new Error('senza microfono');
      const s = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (mio !== giro) { s.getTracks().forEach((t) => t.stop()); return false; }
      flusso = s;
      return true;
    } catch {
      if (mio === giro) mostra('negata');
      return false;
    }
  }

  async function prepara() {
    butta();
    $('barre-pronta').replaceChildren(barre(0, '#A9522C', false));
    if (!(await microfono())) return;
    mostra('pronta');
    $('rec-avvia').focus({ preventScroll: true });
  }

  async function avvia() {
    if (!flusso && !(await microfono())) return;
    const mio = giro;
    const pezzi: Blob[] = [];
    const tipo = FORMATI.find((f) => MediaRecorder.isTypeSupported(f));
    try {
      registra = new MediaRecorder(flusso!, tipo ? { mimeType: tipo, audioBitsPerSecond: 96_000 } : undefined);
    } catch {
      spegni();
      mostra('negata');
      return;
    }
    registra.addEventListener('dataavailable', (e) => { if (e.data.size) pezzi.push(e.data); });
    registra.addEventListener('stop', () => {
      if (mio !== giro) return;
      spegni();
      blob = new Blob(pezzi, { type: registra?.mimeType || tipo || '' });
      indirizzo = URL.createObjectURL(blob);
      $('durata-riascolto').textContent = durata(secondi);
      $('barre-riascolto').replaceChildren(barre(20, '#3A362F'));
      mostra('riascolto');
      $('rec-riascolta').focus({ preventScroll: true });
    });
    registra.start();
    contaModulo('voce');
    inizio = performance.now();
    secondi = 0;
    mostra('registra');
    $('rec-ferma').focus({ preventScroll: true });
    segui();
  }

  /** Le barre seguono il volume; al tempo massimo si ferma da sola. */
  function segui() {
    let analisi: AnalyserNode | null = null;
    try {
      contesto = new AudioContext();
      void contesto.resume();
      analisi = contesto.createAnalyser();
      analisi.fftSize = 512;
      contesto.createMediaStreamSource(flusso!).connect(analisi);
    } catch { analisi = null; }
    const campioni = new Uint8Array(512);
    const livelli: number[] = [];
    const disegno = barre(0, '#A9522C', false);
    $('barre-registra').replaceChildren(disegno);
    $('durata-registra').textContent = '0:00';
    orologio = window.setInterval(() => {
      const passati = (performance.now() - inizio) / 1000;
      $('durata-registra').textContent = contatore(Math.min(massimo, passati));
      if (analisi) {
        analisi.getByteTimeDomainData(campioni);
        let picco = 0;
        for (const c of campioni) picco = Math.max(picco, Math.abs(c - 128));
        livelli.push(Math.max(3, Math.min(24, Math.round((picco / 128) * 48))));
        if (livelli.length > disegno.children.length) livelli.shift();
        livelli.forEach((h, i) => {
          const b = disegno.children[i] as HTMLElement;
          b.style.height = `${h}px`;
          b.style.background = '#A9522C';
        });
      }
      if (passati >= massimo) fine();
    }, 100);
  }

  function fine() {
    if (!registra || registra.state === 'inactive') return;
    clearInterval(orologio);
    secondi = Math.min(massimo, (performance.now() - inizio) / 1000);
    registra.stop();
  }

  function togli() {
    butta();
    mostra('vuota');
  }

  $('rec-prepara').addEventListener('click', () => void prepara());
  $('rec-riprova').addEventListener('click', () => void prepara());
  $('rec-avvia').addEventListener('click', () => void avvia());
  $('rec-ferma').addEventListener('click', fine);
  $('rec-rifai').addEventListener('click', () => void prepara());
  $('rec-riascolta').addEventListener('click', () => {
    const b = $('rec-riascolta');
    suona(b, indirizzo, (si) => b.replaceChildren(icona(si ? 'pausa' : 'play')));
  });
  document.querySelectorAll('[data-togli-voce]').forEach((b) => b.addEventListener('click', () => { togli(); $('rec-prepara').focus(); }));
  document.querySelectorAll('input[name=chi]').forEach((r) => r.addEventListener('change', disegnaConsenso));
  document.querySelectorAll('#r-consenso input').forEach((r) => r.addEventListener('change', () => { $('err-consenso-voce').hidden = true; }));

  return {
    stato: () => stato,
    /** Ciò che si manda con la parola, se c'è una voce pronta. */
    voce: () => (stato === 'riascolto' && blob ? { blob, chi: chi() as 'self' | 'other' } : null),
    /** Le spunte del consenso: se ne manca una lo dice sotto. */
    consenso() {
      const manca = spunte().find((id) => !$<HTMLInputElement>(id).checked);
      $('err-consenso-voce').hidden = !manca;
      return !manca;
    },
    /** Il modulo si chiude o si riapre: via il microfono e la registrazione. */
    azzera() {
      butta();
      for (const id of ['c-eta', 'c-accordo', 'c-eta-altro']) $<HTMLInputElement>(id).checked = false;
      mostra('vuota');
    },
  };
}
