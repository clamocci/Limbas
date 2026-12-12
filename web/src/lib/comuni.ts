// SPDX-License-Identifier: AGPL-3.0-or-later
// Il campo «paese»: si sceglie solo dall'elenco dei comuni (GET /v1/comuni). Lo stesso su «Aggiungi come si dice»
// e su «una parola alla volta». Solo createElement e textContent.
import { api } from './traduci';
import { linguaTag } from './staff';
import { disaccordo, disaccordoDelServer, lingueAmmesse, nomeMinuscolo, siParla, type Comune } from './paese-lingua';

export { disaccordo, disaccordoDelServer, lingueAmmesse, nomeMinuscolo, siParla, type Comune };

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
}) {
  const { input, lista } = opts;
  let comuni: Comune[] | null = null;
  let trovati: Comune[] = [];
  let attivo = 0;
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

  const primoAmmesso = (da: number, passo: number) => {
    for (let k = 0; k < trovati.length; k++) { const i = (da + passo * k + trovati.length * 2) % trovati.length; if (ammesso(trovati[i])) return i; }
    return -1;
  };

  function segna(i: number) {
    attivo = i;
    [...lista.children].forEach((li, j) => li.setAttribute('aria-selected', String(i === j)));
    input.setAttribute('aria-activedescendant', `comune-${i}`);
    lista.children[i]?.scrollIntoView({ block: 'nearest' });
  }

  function scegli(c: Comune) {
    if (!ammesso(c)) return;
    input.value = c.name;
    chiudi();
    opts.cambiato();
  }

  function cerca() {
    const q = piega(input.value);
    if (!q || !comuni) return chiudi();
    // Prima chi comincia così, poi chi ha una parola che comincia così («torres» trova Porto Torres).
    const peso = (c: Comune) => { const n = piega(c.name); return n.startsWith(q) ? 0 : n.split(/[\s'-]+/).some((p) => p.startsWith(q)) || n.includes(' ' + q) ? 1 : n.includes(q) ? 2 : 3; };
    trovati = comuni.map((c) => ({ c, p: peso(c) })).filter((x) => x.p < 3).sort((a, b) => Number(!ammesso(a.c)) - Number(!ammesso(b.c)) || a.p - b.p || Number(!ammesso(a.c)) - Number(!ammesso(b.c)) || Number(!a.c.language) - Number(!b.c.language) || a.c.name.localeCompare(b.c.name, 'it')).slice(0, 8).map((x) => x.c);
    lista.textContent = '';
    trovati.forEach((c, i) => {
      const li = document.createElement('li');
      li.id = `comune-${i}`;
      li.setAttribute('role', 'option');
      if (!ammesso(c)) { li.setAttribute('aria-disabled', 'true'); li.classList.add('spento'); }
      const nome = document.createElement('span');
      const inizio = piega(c.name).startsWith(q) ? input.value.trim().length : 0;
      const gia = document.createElement('b');
      gia.textContent = c.name.slice(0, inizio);
      const provincia = document.createElement('small');
      provincia.textContent = `· ${c.province}`;
      nome.append(gia, c.name.slice(inizio) + ' ', provincia);
      li.append(nome);
      if (c.language) li.append(linguaTag(c.language));
      li.addEventListener('mousedown', (e) => e.preventDefault());      // il campo non perde il fuoco prima del tocco
      li.addEventListener('click', () => scegli(c));
      lista.append(li);
    });
    if (!trovati.length) return chiudi();
    lista.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    segna(Math.max(0, primoAmmesso(0, 1)));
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
    if (e.key === 'ArrowDown') { e.preventDefault(); segna(Math.max(0, primoAmmesso(attivo + 1, 1))); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); segna(Math.max(0, primoAmmesso(attivo - 1, -1))); }
    else if (e.key === 'Enter') scegli(trovati[attivo]);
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
