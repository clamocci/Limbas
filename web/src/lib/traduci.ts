// SPDX-License-Identifier: AGPL-3.0-or-later
// Codice comune delle pagine di traduzione. Parla con l'API su /api (D8: stesso host, nessun CORS).
import { initContribuisci, initCultura, initPannelloGruppi, initProgetto, initUserMenu } from './menu-utente';
import { percorsoInterno } from './prossimo';

export type Me = {
  email: string;
  nickname: string | null;
  showName: boolean;
  /** La chiave dell'immagine di profilo (se c'è): l'indirizzo è `avatarUrl(chiave)`. */
  avatar: string | null;
  profileComplete: boolean;
  /** Lo username per entrare (null per chi ha un account esterno e non l'ha ancora scelto). */
  username: string | null;
  hasPassword: boolean;
  /** Termini e età già accettati (alla registrazione o al primo profilo). */
  consentGiven: boolean;
  isAdmin: boolean;
  curatorLanguages: string[];
};

export type ApiResult<T = any> = { ok: boolean; status: number; data: T };

export async function api<T = any>(path: string, init: { method?: string; body?: unknown } = {}): Promise<ApiResult<T>> {
  let res: Response;
  try {
    res = await fetch('/api' + path, {
      method: init.method ?? (init.body !== undefined ? 'POST' : 'GET'),
      credentials: 'same-origin',
      // Un modulo con un file (la voce) va com'è: il tipo e i separatori li mette il browser.
      headers: init.body !== undefined && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : undefined,
      body: init.body === undefined ? undefined : init.body instanceof FormData ? init.body : JSON.stringify(init.body),
    });
  } catch {
    return { ok: false, status: 0, data: null as T };      // rete assente: le pagine mostrano un messaggio
  }
  // Dopo una decisione (o un invio che ne crea una da prendere) il numero in testata si rilegge.
  if (res.ok && init.method !== 'GET' && (init.method || init.body !== undefined) && /^\/v1\/(review|proposals|phrases|culture|reports|units|words)\b/.test(path)) void aggiornaDaFare();
  let data: any = null;
  if (res.status !== 204) {
    try { data = await res.json(); } catch { data = null; }
  }
  return { ok: res.ok, status: res.status, data };
}

export async function getMe(): Promise<Me | null> {
  try {
    const r = await api<Me>('/v1/me');
    return r.ok ? r.data : null;
  } catch {
    return null;
  }
}

// ---- testo con segnaposto e tag (D11) ---------------------------------------------------------

const PLACEHOLDER = /\{\{[^{}]*\}\}/g;
const TAG = /<\/?[A-Za-z][^\s/>]*(?:\s+[^\s=>/]+(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'>]+))?)*\s*\/?>/g;
const TOKENS = new RegExp(`${PLACEHOLDER.source}|${TAG.source}`, 'g');

/** Scrive il testo dentro `el` come testo semplice, con segnaposto e tag evidenziati. Mai HTML. */
export function renderRich(el: HTMLElement, text: string): void {
  el.textContent = '';
  let last = 0;
  for (const m of text.matchAll(TOKENS)) {
    if (m.index! > last) el.append(document.createTextNode(text.slice(last, m.index)));
    const chip = document.createElement('span');
    chip.className = 'sp';
    chip.textContent = m[0];
    el.append(chip);
    last = m.index! + m[0].length;
  }
  if (last < text.length) el.append(document.createTextNode(text.slice(last)));
}

export function parts(text: string): string[] {
  return [...text.matchAll(TOKENS)].map((m) => m[0]);
}

/** Lo stesso limite del server (TextRules.MaxLength). */
export const maxLength = (source: string) => Math.max(1000, source.length * 5);

const norm = (s: string) => s.normalize('NFC');
const sameMultiset = (a: string[], b: string[]) => JSON.stringify([...a].sort()) === JSON.stringify([...b].sort());
const edges = (s: string) => (s.trim() ? [s.slice(0, s.length - s.trimStart().length), s.slice(s.trimEnd().length)] : ['', '']).join('|');

/** Anticipa nella pagina i controlli del server (§4). Il server resta l'autorità. */
export function checkText(source: string, translation: string): string[] {
  const src = norm(source);
  const tr = norm(translation);
  const errors: string[] = [];
  if (!tr.trim()) return ['empty'];
  if (edges(tr) !== edges(src)) errors.push('surrounding_whitespace');
  if (tr.length > maxLength(src)) errors.push('too_long');
  if (!sameMultiset(src.match(PLACEHOLDER) ?? [], tr.match(PLACEHOLDER) ?? [])) errors.push('placeholders_mismatch');
  const norm2 = (t: string) => (t.match(TAG) ?? []).map((x) => x.replace(/\s+/g, ' ').replace(/ >/g, '>').replace(/ \/>/g, '/>'));
  if (!sameMultiset(norm2(src), norm2(tr))) errors.push('html_mismatch');
  return errors;
}

/** Le parole dell'archivio: gli stessi errori di TextRules.CheckWord sul server. Gli spazi attorno si tolgono prima. */
export const MAX_PAROLA = 80;
export function checkWord(translation: string): string[] {
  const tr = norm(translation);
  const errors: string[] = [];
  if (!tr.trim()) return ['empty'];
  if (tr !== tr.trim()) errors.push('surrounding_whitespace');
  if (tr.length > MAX_PAROLA) errors.push('too_long');
  if (/[<>{}\p{Cc}]/u.test(tr)) errors.push('forbidden_chars');
  return errors;
}

/** Proverbi, modi di dire e frasi di tutti i giorni: come TextRules.CheckPhrase sul server. */
export const MAX_FRASE = 300;
export function checkPhrase(translation: string): string[] {
  const tr = norm(translation);
  const errors: string[] = [];
  if (!tr.trim()) return ['empty'];
  if (tr !== tr.trim()) errors.push('surrounding_whitespace');
  if (tr.length > MAX_FRASE) errors.push('too_long');
  if (/[<>{}\p{Cc}]/u.test(tr)) errors.push('forbidden_chars');
  return errors;
}

/** Il controllo giusto: parole dell'archivio o frasi di un'app. */
export const checkFor = (parola: boolean, source: string, translation: string) => (parola ? checkWord(translation) : checkText(source, translation));

/** Frasi per chi non è tecnico: dicono cosa fare. */
export function errorMessage(code: string, source: string, translation: string, parola = false): string {
  const ph = (s: string) => s.match(PLACEHOLDER) ?? [];
  switch (code) {
    case 'forbidden_chars':
      return 'In una parola non vanno i segni < > { } né gli a capo.';
    case 'comune':
      return 'Scegli il paese dall\'elenco, oppure lascia il campo vuoto.';
    case 'surrounding_whitespace':
      return 'Gli spazi all\'inizio e alla fine devono essere come nella frase italiana.';
    case 'placeholders_mismatch': {
      const want = ph(source), got = ph(translation);
      const missing = want.filter((p) => got.filter((g) => g === p).length < want.filter((w) => w === p).length);
      if (missing.length)
        return `Manca ${[...new Set(missing)].join(' e ')}. Senza, l'app non sa dove metterlo. Toccalo qui sopra per rimetterlo.`;
      return 'Le parti colorate devono essere le stesse dell\'italiano, scritte uguali e nello stesso numero.';
    }
    case 'html_mismatch':
      return 'Le parti tra < e > devono restare identiche all\'italiano: copiale così come sono.';
    case 'same_as_source':
      return 'È uguale alla frase italiana: scrivi come la diresti tu.';
    case 'too_long':
      return parola ? `Troppo lunga per una parola: al massimo ${MAX_PAROLA} caratteri.` : 'È troppo lunga rispetto alla frase italiana. Accorciala.';
    case 'already_proposed':
      return 'Questa traduzione è già stata proposta: la trovi qui sopra, basta toccare «Va bene così».';
    default:
      return 'Qualcosa non va nel testo. Controlla e riprova.';
  }
}

// ---- intestazione: utente e menu (D14) ----------------------------------------------------------

/** Cosa ricorda il browser della testata (`limbas.testata`) e cosa le serve per disegnarsi: mai l'email né altro che non si veda. */
/** `revisione`: la lingua della scheda «Revisione» ('' per chi amministra senza essere curatore, null se non compare); `daFare`: il numero accanto. */
export type Testata = { iniziale: string; nome: string; admin: boolean; avatar: string | null; revisione: string | null; daFare?: number };
declare global { interface Window { limbasUtente?: (t: (Testata & { email?: string }) | null) => void } }

/** L'indirizzo dell'immagine di profilo: la vede chiunque se la persona mostra il soprannome, se no solo lei. */
export const avatarUrl = (key: string) => '/api/v1/avatars/' + encodeURIComponent(key);

// L'ultima testata disegnata e il numero delle cose da fare in revisione (GET /v1/review/count).
let disegnato: Me | null = null;
let daFare: number | undefined;

function disegnaTestata(me: Me | null): void {
  const t: Testata | null = me ? {
    iniziale: (me.nickname ?? me.email).charAt(0).toUpperCase(), nome: me.nickname ?? 'Il mio profilo',
    admin: !!me.isAdmin, avatar: me.avatar ?? null, revisione: me.curatorLanguages?.[0] ?? (me.isAdmin ? '' : null), daFare,
  } : null;
  try {
    if (t) localStorage.setItem('limbas.testata', JSON.stringify(t));
    else localStorage.removeItem('limbas.testata');
  } catch { /* memoria del browser spenta */ }
  window.limbasUtente?.(t ? { ...t, email: me!.email } : null);
}

/** Rilegge il numero accanto a «Revisione»: all'apertura di una pagina e dopo ogni decisione. */
export async function aggiornaDaFare(): Promise<void> {
  if (!disegnato || (!disegnato.isAdmin && !disegnato.curatorLanguages?.length)) return;
  const r = await api<{ total: number }>('/v1/review/count');
  if (!r.ok || !disegnato || typeof r.data?.total !== 'number') return;
  daFare = r.data.total;
  disegnaTestata(disegnato);
}

/** Riscrive la testata (bottone, menu, pannello del telefono) e il ricordo per la pagina dopo. `me` null = nessuno è entrato. */
export function paintChrome(entrato: Me | null): void {
  // Un profilo da completare non è ancora «entrato»: la testata dice «Entra», come prima del profilo.
  const me = entrato?.profileComplete ? entrato : null;
  if (!me) daFare = undefined;
  else if (daFare === undefined) {
    try { daFare = (JSON.parse(localStorage.getItem('limbas.testata') ?? 'null') as Testata | null)?.daFare; } catch { /* come sopra */ }
  }
  disegnato = me;
  disegnaTestata(me);
  void aggiornaDaFare();
}

let chrome: Promise<Me | null> | null = null;

/** Prepara l'intestazione (utente, menu, menu da telefono). Si può chiamare più volte: lavora una volta sola. */
export function initChrome(): Promise<Me | null> {
  chrome ??= (async () => {
    const btn = document.getElementById('menu-tel');
    const panel = document.getElementById('menu-pannello');
    btn?.addEventListener('click', () => {
      const open = panel!.hidden;
      panel!.hidden = !open;
      btn.setAttribute('aria-expanded', String(open));
    });
    initUserMenu(panel);
    initPannelloGruppi(panel);
    initContribuisci();
    initCultura();
    initProgetto();
    const me = await getMe();
    paintChrome(me);
    return me;
  })();
  return chrome;
}

/** Dopo l'accesso si torna dove si era: solo percorsi del nostro sito, mai un altro indirizzo (regola e casi in `prossimo.ts`). */
export function safeNext(raw: string | null, fallback: string): string {
  return percorsoInterno(raw) ?? fallback;
}

/** Inserisce `ins` nella textarea dove sta il cursore, con gli spazi giusti. */
export function insertAtCursor(area: HTMLTextAreaElement, ins: string): void {
  const s = area.selectionStart ?? area.value.length, e = area.selectionEnd ?? s;
  const before = area.value.slice(0, s), after = area.value.slice(e);
  const piece = (before && !/\s$/.test(before) ? ' ' : '') + ins + (after && !/^[\s,.!?;:]/.test(after) ? ' ' : '');
  area.value = before + piece + after;
  area.focus();
  area.setSelectionRange(before.length + piece.length, before.length + piece.length);
  area.dispatchEvent(new Event('input'));
}

export { COLORE_LINGUA as LANG_COLOR } from './lingue';
