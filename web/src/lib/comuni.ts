// SPDX-License-Identifier: AGPL-3.0-or-later
// Il campo «paese»: si sceglie solo dall'elenco dei comuni (GET /v1/comuni). Lo stesso su «Aggiungi come si dice»
// e su «una parola alla volta». Solo createElement e textContent.
import { api } from './traduci';
import { linguaTag } from './staff';
import { disaccordo, disaccordoDelServer, lingueAmmesse, nomeMinuscolo, paeseNonAmmesso, siParla, type Comune } from './paese-lingua';

export { disaccordo, disaccordoDelServer, lingueAmmesse, nomeMinuscolo, paeseNonAmmesso, siParla, type Comune };

export const PAESE_DALL_ELENCO = 'Scegli il paese dall\'elenco, oppure lascia il campo vuoto.';

// Lo stesso confronto del server: senza maiuscole, accenti e tipo di apostrofo.
const piega = (s: string) => s.trim().replace(/’/g, '\'').normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

export function campoComune(opts: {
  input: HTMLInputElement;
  lista: HTMLElement;
  /** Il testo del campo è cambiato (scritto o scelto): si tolgono gli errori e si aggiorna ciò che dipende dal paese. */
  cambiato: () => void;
  /** L'elenco dei comuni non si è potuto leggere. */
  guasto: (testo: string) => void;
  /** Lingua fissa: i comuni dove non si parla restano in grigio e non si scelgono. */
  lingua?: string | (() => string | undefined);
  /** Si è scritto per intero (e lasciato il campo) un comune dove la lingua fissa non si parla. */
  rifiutato?: (c: Comune) => void;
  /** Il prefisso degli id delle voci, quando nella pagina c'è più di un elenco. */
  prefisso?: string;
  /** Si può scrivere anche un luogo che non è nell'elenco: non si evidenzia da sola una voce che non è il nome scritto. */
  libero?: boolean;
}) {
  const { input, lista, prefisso = 'comune' } = opts;
  let comuni: Comune[] | null = null;
  let trovati: Comune[] = [];
  let attivo = -1;
  let navigato = false;
  let caricamento: Promise<void> | null = null;

  const ammesso = (c: Comune) => {
    const l = typeof opts.lingua === 'function' ? opts.lingua() : opts.lingua;
    return !l || !c.language || lingueAmmesse(c).includes(l);
  };
  const scritto = () => comuni?.find((c) => piega(c.name) === piega(input.value)) ?? null;

  function carica() {
    caricamento ??= (async () => {
      const r = await api<Comune[]>('/v1/comuni');
      if (r.ok) { comuni = r.data; if (document.activeElement === input) cerca(); }
      else { caricamento = null; opts.guasto('Non riesco a leggere l\'elenco dei comuni, riprova fra poco.'); }
    })();
    return caricamento;
  }

  function chiudi() {
    lista.hidden = true;
    input.setAttribute('aria-expanded', 'false');
    input.removeAttribute('aria-activedescendant');
  }

  /** Voce evidenziata (`-1` = nessuna: con tutte le voci spente non se ne evidenzia una spenta da sola). */
  function segna(i: number) {
    attivo = i;
    [...lista.children].forEach((li, j) => li.setAttribute('aria-selected', String(i === j)));
    if (i < 0) input.removeAttribute('aria-activedescendant');
    else input.setAttribute('aria-activedescendant', `${prefisso}-${i}`);
    lista.children[i]?.scrollIntoView({ block: 'nearest' });
  }

  /** Una voce: se è ammessa si sceglie, se è spenta si dice perché (mai un altro comune al suo posto). */
  function scegli(c: Comune) {
    if (!ammesso(c)) { opts.rifiutato?.(c); return; }
    input.value = c.name;
    chiudi();
    opts.cambiato();
  }

  function cerca() {
    const q = piega(input.value);
    navigato = false;
    if (!q || !comuni) return chiudi();
    // Prima chi comincia così, poi chi ha una parola che comincia così («torres» trova Porto Torres).
    const peso = (c: Comune) => { const n = piega(c.name); return n.startsWith(q) ? 0 : n.split(/[\s'-]+/).some((p) => p.startsWith(q)) || n.includes(' ' + q) ? 1 : n.includes(q) ? 2 : 3; };
    const tutti = comuni.map((c) => ({ c, p: peso(c) })).filter((x) => x.p < 3)
      .sort((a, b) => Number(!ammesso(a.c)) - Number(!ammesso(b.c)) || Number(piega(b.c.name) === q) - Number(piega(a.c.name) === q) || a.p - b.p || Number(!a.c.language) - Number(!b.c.language) || a.c.name.localeCompare(b.c.name, 'it'))
      .map((x) => x.c);
    // Otto voci: ai comuni spenti (si vede perché non si scelgono) restano sempre almeno tre posti, se ce ne sono.
    const buoni = tutti.filter(ammesso);
    const spenti = tutti.filter((c) => !ammesso(c));
    const primi = buoni.slice(0, 8 - Math.min(spenti.length, 3));
    trovati = [...primi, ...spenti.slice(0, 8 - primi.length)];
    lista.textContent = '';
    trovati.forEach((c, i) => {
      const li = document.createElement('li');
      li.id = `${prefisso}-${i}`;
      li.setAttribute('role', 'option');
      if (!ammesso(c)) {
        li.setAttribute('aria-disabled', 'true');
        li.classList.add('spento');
        // il motivo accompagna la voce: lo legge chi la raggiunge con le frecce
        const motivo = document.createElement('span');
        motivo.id = `${prefisso}-${i}-motivo`;
        motivo.hidden = true;
        motivo.textContent = `Qui non si sceglie: ${siParla(c.name, lingueAmmesse(c))}.`;
        li.setAttribute('aria-describedby', motivo.id);
        li.append(motivo);
      }
      const nome = document.createElement('span');
      const inizio = piega(c.name).startsWith(q) ? input.value.trim().length : 0;
      const gia = document.createElement('b');
      gia.textContent = c.name.slice(0, inizio);
      const provincia = document.createElement('small');
      provincia.textContent = `· ${c.province}`;
      nome.append(gia, c.name.slice(inizio) + ' ', provincia);
      li.append(nome);
      const lingue = lingueAmmesse(c);
      if (lingue.length === 1) li.append(linguaTag(lingue[0]));
      else if (lingue.length) {
        const gruppo = document.createElement('span');
        gruppo.style.cssText = 'display:inline-flex;gap:8px;align-items:center;flex-wrap:wrap';
        lingue.forEach((l, k) => { if (k) gruppo.append('·'); gruppo.append(linguaTag(l)); });
        li.append(gruppo);
      }
      li.addEventListener('mousedown', (e) => e.preventDefault());      // il campo non perde il fuoco prima del tocco
      li.addEventListener('click', () => scegli(c));
      lista.append(li);
    });
    if (!trovati.length) return chiudi();
    lista.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    const esatto = trovati.findIndex((c) => piega(c.name) === q && ammesso(c));
    segna(esatto >= 0 ? esatto : opts.libero ? -1 : trovati.findIndex(ammesso));
  }

  input.addEventListener('input', () => {
    void carica();
    cerca();
    opts.cambiato();
  });
  input.addEventListener('focus', () => void carica());
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.ctrlKey && !e.metaKey) e.preventDefault();         // Invio sceglie il comune, non manda il modulo
    if (lista.hidden) return;
    const n = trovati.length;
    if (e.key === 'ArrowDown') { e.preventDefault(); navigato = true; segna(attivo < 0 ? 0 : (attivo + 1) % n); }      // le frecce scorrono anche le voci spente
    else if (e.key === 'ArrowUp') { e.preventDefault(); navigato = true; segna(attivo < 0 ? n - 1 : (attivo + n - 1) % n); }
    else if (e.key === 'Enter' && !e.ctrlKey && !e.metaKey) {
      // Il nome scritto per intero vince su ogni altra voce, a meno che non si sia scelto a mano con le frecce; mai un comune diverso da quello scritto.
      const c = (!navigato && scritto()) || trovati[attivo];
      if (c) scegli(c);
      else if (trovati.length && !trovati.some(ammesso)) {
        // tutte le voci spente e nessun nome intero: Invio non sceglie niente, e lo dice
        const l = typeof opts.lingua === 'function' ? opts.lingua() : opts.lingua;
        opts.guasto(`Nessuno di questi paesi parla ${nomeMinuscolo(l ?? '')}: sono in grigio, non si scelgono.`);
      }
    }
    else if (e.key === 'Escape') { e.preventDefault(); chiudi(); }
  });
  input.addEventListener('blur', () => {
    const c = scritto();
    if (c && ammesso(c)) scegli(c);
    else { chiudi(); if (c) opts.rifiutato?.(c); }
  });

  return {
    chiudi,
    carica,
    /** L'elenco dei comuni è stato letto? Falso se la lettura è fallita: un nome non riconosciuto allora non è un errore di chi scrive. */
    elencoLetto: () => comuni !== null,
    /** Il comune scritto per intero, se c'è nell'elenco. */
    scritto,
    /** Il comune scritto è uno dove la lingua fissa non si parla? */
    rifiutatoOra: () => { const c = scritto(); return c && !ammesso(c) ? c : null; },
    /** Prima di inviare: `null` se il campo è vuoto, `false` se ciò che è scritto non è un comune. */
    async leggi(): Promise<Comune | null | false> {
      if (!input.value.trim()) return null;
      await carica();
      return scritto() ?? false;
    },
  };
}

/**
 * Il paese comanda sulla lingua (parole, frasi, cultura): scelto un comune la lingua diventa la sua — una già scelta
 * e ammessa lì resta — e se poi se ne sceglie una non ammessa il disaccordo si dice subito sul campo della lingua.
 */
export function paeseELingua(opts: {
  radio: HTMLInputElement[];
  scritto: () => Comune | null;
  nota: (testo: string) => void;
  errore: (testo: string) => void;
  /** La nota quando il paese non dà una lingua. */
  senzaPaese: string;
}) {
  const scelta = () => opts.radio.find((r) => r.checked)?.value ?? '';
  const nota = (c: Comune | null) => opts.nota(c?.language ? `${siParla(c.name, lingueAmmesse(c))}.` : opts.senzaPaese);
  /** Il testo del disaccordo (e lo mostra), oppure `null`. */
  function controlla(): string | null {
    const t = disaccordo(opts.scritto(), scelta());
    opts.errore(t ?? '');
    return t;
  }
  function proponi() {
    const c = opts.scritto();
    if (c?.language && !lingueAmmesse(c).includes(scelta())) for (const r of opts.radio) r.checked = r.value === c.language;
    nota(c);
    opts.errore('');
  }
  for (const r of opts.radio) r.addEventListener('change', () => { nota(opts.scritto()); controlla(); });
  return { proponi, controlla, scelta };
}
