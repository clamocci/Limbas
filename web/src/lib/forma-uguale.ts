// SPDX-License-Identifier: AGPL-3.0-or-later
// «Questa forma c'è già?»: mentre si scrive, sotto «Come si dice». Mockup approvati: docs/Da fare/2026-12-12-doppioni-e-voci/ (A1, A1b, A2).
// Il server (GET /v1/units/{id}/same-form) dice solo approvata / in attesa / mia / niente: mai chi l'ha proposta né quanti la sostengono.

export type Esito =
  | { state: 'none' }
  | { state: 'approved'; formId: string; text: string; place: string | null; voices: number; voiceSlots: number }
  | { state: 'pending'; proposalId: string; text: string; place: string | null; supportedByMe: boolean; myVoice: boolean; voiceSlots: number }
  | { state: 'mine'; proposalId: string };

export type Scelta = 'voce' | 'sostegno' | 'stesso';
export type Opzione = { valore: Scelta; titolo: string; piccolo: string; spenta: boolean };
export type Riquadro = {
  titolo: string;
  /** La nota: pezzi di testo, quelli `forte` in grassetto. */
  nota: { t: string; forte?: boolean }[];
  opzioni: Opzione[];
  predefinita: Scelta | null;
  /** Una forma già mandata da chi scrive: solo il messaggio, nessuna scelta. */
  soloMessaggio?: boolean;
};

export const MESSAGGIO_GIA_MANDATA = 'Questa forma c\'è già: è stata proposta per lo stesso significato e lo stesso paese.';
export const GIA_PROPOSTA_IDENTICA = 'Questa grafia c\'è già: cambiala, o aggiungi la tua voce.';
const STESSO: Opzione = { valore: 'stesso', titolo: 'È una grafia diversa: mandala lo stesso', piccolo: 'Per esempio un accento, una doppia o una lettera che la dicono diversa. Decide un curatore.', spenta: false };

const NUMERI = ['', 'una', 'due', 'tre'];
export const conVoci = (n: number) => (n <= 0 ? 'senza voce' : n === 1 ? 'con una voce' : `con ${NUMERI[n] ?? n} voci`);
const postoPer = (n: number) => (n === 1 ? 'C\'è posto per un\'altra voce.' : `C'è posto per altre ${n} voci.`);

/** Cosa mostrare per una risposta del server; `null` se non c'è niente da dire. Funzione pura. */
export function riquadro(e: Esito): Riquadro | null {
  if (e.state === 'none') return null;
  if (e.state === 'mine') return { titolo: '', nota: [{ t: MESSAGGIO_GIA_MANDATA }], opzioni: [], predefinita: null, soloMessaggio: true };
  const per = e.place ? ` per ${e.place}` : '';
  if (e.state === 'approved') {
    const pieno = e.voices >= 3;
    const posto = e.voiceSlots > 0;
    const voce: Opzione = !e.place
      ? { valore: 'voce', titolo: 'Aggiungi la tua voce', piccolo: 'Per aggiungere la voce serve il paese: scegli il paese qui sopra.', spenta: true }
      : posto
        ? { valore: 'voce', titolo: 'Aggiungi la tua voce', piccolo: `Va con ${e.text} per ${e.place}. ${postoPer(e.voiceSlots)}`, spenta: false }
        : { valore: 'voce', titolo: 'Aggiungi la tua voce', piccolo: `${e.place} ha già tre voci per ${e.text}: per ora non ne servono altre.`, spenta: true };
    return {
      titolo: `Questa forma c'è già${per}`,
      nota: [
        { t: e.text, forte: true },
        { t: ` è già nell'archivio${per}, ${pieno ? 'con tre voci: il massimo per un paese' : conVoci(e.voices)}. Se la dici così anche tu, non serve mandarla di nuovo.` },
      ],
      opzioni: [voce, STESSO],
      predefinita: voce.spenta ? 'stesso' : 'voce',
    };
  }
  // in attesa di un curatore, proposta da un'altra persona
  if (e.myVoice) {
    return { titolo: 'L\'hai già sostenuta', nota: [{ t: e.text, forte: true }, { t: `${per} aspetta già un curatore, e hai già mandato la tua voce.` }], opzioni: [STESSO], predefinita: 'stesso' };
  }
  const perche = voceImpossibile(e);
  const sostegno: Opzione = e.supportedByMe
    ? { valore: 'voce', titolo: 'Aggiungi la tua voce', piccolo: perche ?? 'Hai già sostenuto questa proposta: manca la voce.', spenta: !!perche }
    : { valore: 'sostegno', titolo: 'Sì, la sostengo', piccolo: perche ?? 'Se vuoi, aggiungi anche la tua voce qui sotto.', spenta: false };
  return {
    titolo: e.supportedByMe ? 'L\'hai già sostenuta' : 'Qualcuno l\'ha già proposta: la sostieni?',
    nota: [{ t: e.text, forte: true }, { t: e.supportedByMe
      ? `${per} aspetta già un curatore.${perche ? '' : ' Se vuoi, aggiungi la tua voce.'}`
      : `${per} aspetta già un curatore. Se la dici così anche tu, sostienila: il curatore vede che siete in due.` }],
    opzioni: [sostegno, STESSO],
    predefinita: sostegno.spenta ? 'stesso' : sostegno.valore,
  };
}

/** Perché su una proposta in attesa non si può aggiungere la voce, o `null` se si può. */
export function voceImpossibile(e: Esito | null): string | null {
  if (e?.state !== 'pending') return null;
  if (!e.place) return 'La proposta non ha un paese: la voce non si può aggiungere.';
  if (e.voiceSlots <= 0) return `${e.place} ha già tre voci per ${e.text}: per ora non ne servono altre.`;
  return null;
}

/** L'errore di «Questa grafia c'è già»: la voce si suggerisce solo se c'è davvero modo di aggiungerla. */
export function erroreGiaProposta(e: Esito | null): string {
  const si = e?.state === 'approved' ? !!e.place && e.voiceSlots > 0 : e?.state === 'pending' ? !e.myVoice && !voceImpossibile(e) : false;
  return si ? GIA_PROPOSTA_IDENTICA : 'Questa grafia c\'è già: cambiala.';
}

/** Il testo del bottone d'invio secondo ciò che si sta facendo. */
export function testoInvio(e: Esito | null, scelta: Scelta | null, predefinito: string): string {
  if (!e) return predefinito;
  if (e.state === 'approved' && scelta === 'voce') return 'Manda la tua voce';
  if (e.state === 'pending' && scelta === 'sostegno') return 'Sostieni la proposta';
  if (e.state === 'pending' && scelta === 'voce') return 'Manda la tua voce';
  return predefinito;
}

/** La voce è obbligatoria quando la forma c'è già e si sceglie di aggiungere la voce. */
export const voceObbligatoria = (e: Esito | null, scelta: Scelta | null) => (e?.state === 'approved' || e?.state === 'pending') && scelta === 'voce';

type Chiamata = { unitId: string; lingua: string; testo: string; comune: string };
const ATTESA_MS = 300;

/** Chiede al server dopo 300 ms dall'ultima modifica; una risposta vecchia (il testo è cambiato) si scarta. */
export function controllaForma(opts: {
  leggi: () => Chiamata | null;
  chiedi: (c: Chiamata) => Promise<Esito>;
  risultato: (e: Esito | null) => void;
}) {
  let timer = 0;
  let giro = 0;
  let ultima = '';
  const chiave = (c: Chiamata) => JSON.stringify(c);
  return {
    /** Qualcosa è cambiato (testo, paese, lingua, significato). */
    cambiato() {
      clearTimeout(timer);
      const mio = ++giro;
      const c = opts.leggi();
      if (!c || !c.testo.trim() || !c.lingua) { ultima = ''; opts.risultato(null); return; }
      if (chiave(c) !== ultima) opts.risultato(null);        // non si lascia un avviso sul testo di prima
      timer = window.setTimeout(async () => {
        const e = await opts.chiedi(c).catch(() => null);
        if (mio !== giro) return;                            // nel frattempo è cambiato qualcosa
        const ora = opts.leggi();
        if (!ora || chiave(ora) !== chiave(c)) return;
        ultima = chiave(c);
        opts.risultato(e);
      }, ATTESA_MS);
    },
    /** Subito, senza attesa (prima di un invio). */
    async adesso(): Promise<Esito | null> {
      clearTimeout(timer);
      const mio = ++giro;
      const c = opts.leggi();
      if (!c || !c.testo.trim() || !c.lingua) return null;
      const e = await opts.chiedi(c).catch(() => null);
      return mio === giro ? e : null;
    },
    azzera() { clearTimeout(timer); giro++; ultima = ''; opts.risultato(null); },
  };
}
