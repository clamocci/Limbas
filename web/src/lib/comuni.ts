// SPDX-License-Identifier: AGPL-3.0-or-later
// Il campo «paese»: si sceglie solo dall'elenco dei comuni (GET /v1/comuni). Lo stesso su «Aggiungi come si dice»
// e su «una parola alla volta». Solo createElement e textContent.
import { api } from './traduci';
import { linguaTag } from './staff';

export type Comune = { name: string; province: string; language: string | null };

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
}) {
  const { input, lista } = opts;
  let comuni: Comune[] | null = null;
  let trovati: Comune[] = [];
  let attivo = 0;
  let caricamento: Promise<void> | null = null;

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

  function segna(i: number) {
    attivo = i;
    [...lista.children].forEach((li, j) => li.setAttribute('aria-selected', String(i === j)));
    input.setAttribute('aria-activedescendant', `comune-${i}`);
    lista.children[i]?.scrollIntoView({ block: 'nearest' });
  }

  function scegli(c: Comune) {
    input.value = c.name;
    chiudi();
    opts.cambiato();
  }

  function cerca() {
    const q = piega(input.value);
    if (!q || !comuni) return chiudi();
    // Prima chi comincia così, poi chi ha una parola che comincia così («torres» trova Porto Torres).
    const peso = (c: Comune) => { const n = piega(c.name); return n.startsWith(q) ? 0 : n.split(/[\s'-]+/).some((p) => p.startsWith(q)) || n.includes(' ' + q) ? 1 : n.includes(q) ? 2 : 3; };
    trovati = comuni.map((c) => ({ c, p: peso(c) })).filter((x) => x.p < 3).sort((a, b) => a.p - b.p || Number(!a.c.language) - Number(!b.c.language) || a.c.name.localeCompare(b.c.name, 'it')).slice(0, 8).map((x) => x.c);
    lista.textContent = '';
    trovati.forEach((c, i) => {
      const li = document.createElement('li');
      li.id = `comune-${i}`;
      li.setAttribute('role', 'option');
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
    segna(0);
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
    if (e.key === 'ArrowDown') { e.preventDefault(); segna((attivo + 1) % trovati.length); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); segna((attivo - 1 + trovati.length) % trovati.length); }
    else if (e.key === 'Enter') scegli(trovati[attivo]);
    else if (e.key === 'Escape') { e.preventDefault(); chiudi(); }
  });
  input.addEventListener('blur', () => {
    const c = scritto();
    if (c) scegli(c);
    else chiudi();
  });

  return {
    chiudi,
    carica,
    /** Il comune scritto per intero, se c'è nell'elenco. */
    scritto,
    /** Prima di inviare: `null` se il campo è vuoto, `false` se ciò che è scritto non è un comune. */
    async leggi(): Promise<Comune | null | false> {
      if (!input.value.trim()) return null;
      await carica();
      return scritto() ?? false;
    },
  };
}
