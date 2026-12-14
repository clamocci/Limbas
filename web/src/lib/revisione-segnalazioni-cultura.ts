// SPDX-License-Identifier: AGPL-3.0-or-later
// Le segnalazioni di «Cultura» in revisione: una scheda per pezzo (cosa è, cosa hanno segnalato) e tre decisioni,
// «Lascia com'è», «Correggi…» e «Togli dal sito…». Solo createElement e textContent.
// Mockup: docs/Da fare/2026-12-14-segnalazioni-cultura (nel repository dei piani).
import { api } from './traduci';
import { $, mk, bottone, dataCorta, dataLunga } from './staff';
import { COLORE_LINGUA } from './lingue';
import { indirizzoPezzo } from './cultura';
import { ARGOMENTI, TIPO_TESTO } from './cultura-contributi';
import { disaccordoDelServer } from './paese-lingua.ts';
import { togli } from './togli';

type Segnalazione = { reason: string; note: string | null; at: string };
type Voce = { id: string; title: string; kind: string; items: Segnalazione[] };
type Coppia = { text: string; translation: string };
type Indovinello = { question: string; italian: string; answer: string; answerItalian: string };
type Pezzo = {
  item: {
    place: string | null; note: string | null; language: { name: string };
    verses: Coppia[]; alternative: Coppia[]; words: Coppia[]; riddles: Indovinello[];
    topics: { key: string; label: string }[]; author: { name: string } | null;
    source: { author: string; work: string; year: number; page: string; license: string };
  };
  mine: boolean; by: string; consentAt: string | null; relation: string | null; publishedAt: string;
};

const MOTIVI: Record<string, [string, string]> = {
  spelling: ['Errore nel testo o nella traduzione', 'testo'], rights: ['I diritti non tornano', 'diritti'],
  offensive: ['Contenuto offensivo', 'offesa'], other: ['Altro', 'altro'],
};
const RELAZIONE: Record<string, string> = { autore: 'è l\'autore', erede: 'è un erede', permesso: 'ha il permesso scritto degli eredi', altro: 'non è l\'autore' };
const CON_ARGOMENTI = ['poesia', 'filastrocca', 'canto', 'ninna-nanna'];
/** «la poesia», «il canto»: con il genere giusto. */
const NOME: Record<string, [string, boolean]> = {
  poesia: ['la poesia', true], filastrocca: ['la filastrocca', true], canto: ['il canto', false], 'ninna-nanna': ['la ninna nanna', true],
  indovinelli: ['gli indovinelli', false], curiosita: ['la scheda', true],
};

export type Contesto = {
  lingua: string; curatore: boolean; errore: (testo: string) => void;
  /** Dopo una decisione: il messaggio e la segnalazione successiva. */
  fatto: (messaggio: string) => void;
};

/** Disegna le segnalazioni di Cultura di una lingua; torna quante sono. */
export async function caricaSegnalazioniCultura(c: Contesto): Promise<number> {
  const r = await api<{ items: Voce[] }>(`/v1/review/culture/reports?language=${encodeURIComponent(c.lingua)}`);
  if (!r.ok) c.errore('Non riesco a leggere le segnalazioni di Cultura. Riprova fra poco.');
  const elenco = r.ok ? r.data.items : [];
  const pezzi = await Promise.all(elenco.map(async (x) => {
    const d = await api<Pezzo>(`/v1/review/culture/${encodeURIComponent(x.id)}`);
    return d.ok ? d.data : null;
  }));
  $('v-sg-cultura').hidden = !elenco.length;
  $('sg-cultura-titolo').textContent = `Segnalazioni di Cultura · ${elenco.length === 1 ? '1 pezzo' : `${elenco.length} pezzi`}`;
  $('sg-cultura').replaceChildren(...elenco.map((x, i) => scheda(x, pezzi[i], c)));
  return elenco.length;
}

function scheda(x: Voce, p: Pezzo | null, c: Contesto) {
  const [nome, femminile] = NOME[x.kind] ?? ['il pezzo', false];
  const plurale = x.kind === 'indovinelli';
  const indirizzo = plurale ? '/cultura/indovinelli/' : indirizzoPezzo(x.id);

  // --- a sinistra: che cosa è
  const sx = mk('div', 'sg-pezzo');
  const tipo = mk('span', 'sg-tipo', TIPO_TESTO[x.kind] ?? x.kind);
  tipo.style.color = COLORE_LINGUA[c.lingua] ?? '';
  const sopra = mk('div', 'occhiello', tipo);
  if (p) sopra.append(`Sul sito dal ${dataLunga(p.publishedAt)}`);
  const link = mk('a', '', x.title);
  link.href = indirizzo;
  const titolo = mk('h2', 'sg-titolo', link);
  link.style.color = COLORE_LINGUA[c.lingua] ?? '';
  sx.append(sopra, titolo);
  if (p) {
    const d = p.item;
    const chi = mk('p', 'sg-chi');
    if (d.author) chi.append('di ', mk('b', '', d.author.name), d.place ? ` · ${d.place}` : '');
    else chi.append(d.place ?? d.language.name);
    sx.append(chi);
    const righe = d.riddles.length ? d.riddles.map((i) => i.question) : d.verses.map((v) => v.text);
    if (righe.length) {
      const anteprima = mk('p', 'sg-anteprima', ...righe.slice(0, 2).map((t) => mk('span', '', t)));
      const resto = righe.length - 2;
      const unita = d.riddles.length ? (resto === 1 ? 'indovinello' : 'indovinelli') : resto === 1 ? 'verso' : 'versi';
      if (resto > 0) anteprima.append(mk('span', 'sg-ancora', `+ ${resto} ${unita}`));
      sx.append(anteprima);
    }
    const riga = (n: string, v: string) => mk('div', '', mk('dt', '', n), mk('dd', '', v));
    const s = d.source;
    sx.append(mk('dl', 'sg-fonte',
      p.consentAt ? riga('Inserito da', [p.by, p.relation ? RELAZIONE[p.relation] : null].filter(Boolean).join(', ') + `. Consenso del ${dataLunga(p.consentAt)}`)
        : riga('Fonte', `${s.author}, «${s.work}», ${s.year}, p. ${s.page}`),
      riga('Licenza', s.license)));
  }
  const leggi = mk('a', 'link-piccolo', `Leggi ${plurale ? 'gli indovinelli' : `${nome} inter${femminile ? 'a' : 'o'}`} sul sito →`);
  leggi.href = indirizzo;
  sx.append(leggi);

  // --- a destra: cosa hanno segnalato e la decisione
  const n = x.items.length;
  const righe = mk('div', 'sg-righe', ...x.items.map((i) => {
    const [testo, classe] = MOTIVI[i.reason] ?? MOTIVI.other;
    return mk('div', 'segnalazione',
      mk('div', 'sg-motivo', mk('span', `sg-pill ${classe}`, testo), mk('span', 'sg-quando', dataCorta(i.at))),
      mk('p', i.note ? 'sg-nota' : 'sg-nota vuota', i.note ? `«${i.note}»` : 'Senza note.'),
      mk('p', 'sg-anonimo', 'Da una persona del sito: il nome non si mostra.'));
  }));

  const correggibile = !!p && c.curatore && !p.mine && x.kind !== 'curiosita';
  const scelte = mk('div', 'sg-scelte');
  const carta = (cls: string, forte: string, sotto: string, fn: () => void) => {
    const b = bottone(`sg-scelta ${cls}`, '', fn);
    b.append(mk('strong', '', forte), mk('span', '', sotto));
    return b;
  };
  const siChiude = n === 1 ? 'la segnalazione si chiude' : 'le segnalazioni si chiudono';
  const lascia = carta('', 'Lascia com\'è', `Resta sul sito e ${siChiude}.`, async () => {
    lascia.disabled = true;
    const r = await api(`/v1/review/culture/${encodeURIComponent(x.id)}/reports/close`, { method: 'POST' });
    if (r.ok || r.status === 409) c.fatto(r.ok ? `«${x.title}» resta com'è.` : 'Qualcun altro ha già chiuso la segnalazione.');
    else { lascia.disabled = false; c.errore('Non sono riuscito a salvare. Riprova.'); }
  });
  scelte.append(lascia);
  const pannello = mk('div', 'sg-correggi');
  pannello.hidden = true;
  if (correggibile) {
    const apri = carta('correggi', 'Correggi…', 'Sistemi il testo, la traduzione o il resto. Resta sul sito, con le correzioni.', () => mostra(!!pannello.hidden));
    const mostra = (si: boolean) => {
      pannello.hidden = !si;
      apri.setAttribute('aria-expanded', String(si));
      if (si) pannello.replaceChildren(...moduloCorrezione(x, p, c, () => { mostra(false); apri.focus(); }));
    };
    apri.setAttribute('aria-expanded', 'false');
    scelte.append(apri);
  }
  const via = togli({
    tasto: 'Togli dal sito…', domanda: `Togliere «${x.title}» dal sito?`,
    scelte: [{ nome: x.title, richieste: [{ percorso: `/v1/review/culture/${encodeURIComponent(x.id)}/remove` }] }],
    fatto: () => c.fatto(`«${x.title}» non è più sul sito.`),
  });
  // la conferma con il motivo resta quella di sempre; qui il bottone che la apre dice anche cosa succede
  via.querySelector('.togli-apri')!.append(mk('span', '', 'Sparisce subito dalle pagine pubbliche. Ti chiediamo il motivo.'));
  scelte.append(via);
  scelte.dataset.quante = String(scelte.children.length);

  const dx = mk('div', 'sg-decidi',
    mk('span', 'etichetta', n === 1 ? '1 segnalazione aperta' : `${n} segnalazioni aperte`), righe,
    mk('span', 'etichetta sg-tua', n === 1 ? 'La tua decisione' : 'La tua decisione · vale per tutte'), scelte, pannello);
  if (p?.mine) dx.append(mk('p', 'piccolo', 'È un tuo contributo: a correggerlo è un altro curatore.'));
  else if (x.kind === 'curiosita') dx.append(mk('p', 'piccolo', 'Il testo di una scheda si corregge nei file dei dati, non da qui.'));
  dx.append(mk('p', 'piccolo', 'Chi ha inserito non sa chi ha segnalato.'));
  return mk('li', '', sx, dx);
}

/** Il pannello di «Correggi…»: si manda solo ciò che cambia. */
function moduloCorrezione(x: Voce, p: Pezzo, c: Contesto, chiudi: () => void): Node[] {
  const d = p.item;
  const salva = mk('button', 'btn sg-salva', 'Salva le correzioni');
  salva.type = 'button';
  salva.disabled = true;
  const errore = mk('p', 'errore');
  errore.setAttribute('role', 'alert');
  errore.hidden = true;

  const campo = (valore: string, max: number, nome: string, cls = '') => {
    const i = mk('input', cls);
    i.value = valore;
    i.maxLength = max;
    i.autocomplete = 'off';
    i.spellcheck = false;
    i.setAttribute('aria-label', nome);
    return i;
  };
  const conNome = (testo: string, el: HTMLElement) => mk('label', 'sg-campo', mk('span', '', testo), el);
  const titolo = campo(x.title, 200, 'Titolo');
  const paese = campo(d.place ?? '', 120, 'Paese');
  const note = mk('textarea');
  note.value = d.note ?? '';
  note.rows = 3;
  note.maxLength = 2000;
  // «cambiato» è ciò che il curatore ha toccato: si confronta col campo com'era, spazi compresi (i testi dei file non si ripuliscono da soli)
  const prima = { titolo: titolo.value, paese: paese.value, note: note.value };

  const corpo: Node[] = [mk('p', 'piccolo', 'Cambia solo quello che non va. Il resto resta com\'era.'), conNome('Titolo', titolo), conNome('Paese', paese)];

  // le righe: ruolo e posizione dicono al server quale si cambia
  const righe: { role: string; position: number; campi: { chiave: string; prima: string; el: HTMLInputElement }[] }[] = [];
  const blocco = (intestazione: string, role: string, valori: [string, string, string, number][][]) => {
    if (!valori.length) return;
    corpo.push(mk('div', 'sg-versi-testa', mk('span', '', intestazione), mk('span', '', 'In italiano')));
    valori.forEach((campi, i) => {
      const inputs = campi.map(([chiave, etichetta, valore, max], k) => {
        const el = campo(valore, max, `${etichetta}, riga ${i + 1}`, k % 2 === 0 ? 'sg-sardo' : '');
        return { chiave, prima: el.value, el };
      });
      righe.push({ role, position: i + 1, campi: inputs });
      const riga = mk('div', 'sg-verso', mk('span', 'sg-n', String(i + 1)), mk('div', 'sg-coppie', ...inputs.map((v) => v.el)));
      const prima = mk('span', 'sg-era');
      prima.hidden = true;
      riga.append(prima);
      riga.addEventListener('input', () => {
        const cambiati = inputs.filter((v) => v.el.value !== v.prima);
        for (const v of inputs) v.el.classList.toggle('cambiato', cambiati.includes(v));
        prima.textContent = `Cambiato · era ${cambiati.map((v) => `«${v.prima}»`).join(' e ')}`;
        prima.hidden = !cambiati.length;
      });
      corpo.push(riga);
    });
  };
  const coppie = (l: Coppia[]) => l.map((v): [string, string, string, number][] => [['text', 'Testo', v.text, 1000], ['translation', 'In italiano', v.translation, 1000]]);
  blocco(`In ${d.language.name.toLowerCase()}`, 'verse', coppie(d.verses));
  blocco('Se non aprono', 'alt', coppie(d.alternative));
  blocco('Parole da ricordare', 'word', coppie(d.words));
  blocco('Domanda e risposta', 'riddle', d.riddles.map((i): [string, string, string, number][] => [
    ['text', 'Domanda', i.question, 1000], ['translation', 'Domanda in italiano', i.italian, 1000],
    ['answer', 'Risposta', i.answer, 500], ['answerTranslation', 'Risposta in italiano', i.answerItalian, 500],
  ]));

  const argomenti = mk('div', 'rc-argomenti');
  if (CON_ARGOMENTI.includes(x.kind)) {
    for (const [k, nome] of ARGOMENTI) {
      const box = mk('input');
      box.type = 'checkbox';
      box.value = k;
      box.checked = d.topics.some((t) => t.key === k);
      argomenti.append(mk('label', '', box, nome));
    }
    corpo.push(mk('span', 'sg-campo-nome', 'Argomenti (da uno a tre)'), argomenti);
  }
  corpo.push(conNome('Note (lascia vuoto per toglierle)', note));

  const correzioni = () => {
    const out: Record<string, unknown> = {};
    if (titolo.value !== prima.titolo) out.title = titolo.value.trim();
    if (paese.value !== prima.paese) out.place = paese.value.trim();
    if (note.value !== prima.note) out.note = note.value.trim();
    const lines = righe.flatMap((r) => {
      const cambiati = r.campi.filter((v) => v.el.value !== v.prima);
      return cambiati.length ? [{ role: r.role, position: r.position, ...Object.fromEntries(cambiati.map((v) => [v.chiave, v.el.value.trim()])) }] : [];
    });
    if (lines.length) out.lines = lines;
    const scelti = [...argomenti.querySelectorAll<HTMLInputElement>('input:checked')].map((i) => i.value);
    if (CON_ARGOMENTI.includes(x.kind) && scelti.sort().join() !== d.topics.map((t) => t.key).sort().join()) out.topics = scelti;
    return out;
  };
  const controlla = () => { salva.disabled = !Object.keys(correzioni()).length; errore.hidden = true; };

  salva.addEventListener('click', async () => {
    salva.disabled = true;
    const r = await api(`/v1/review/culture/${encodeURIComponent(x.id)}/correct`, { method: 'POST', body: correzioni() });
    if (r.ok) return c.fatto(`«${x.title}» è corretto e resta sul sito.`);
    const e = r.data?.error;
    if (e === 'already_closed' || e === 'not_approved') return c.fatto('Qualcun altro ha già deciso su questa segnalazione.');
    salva.disabled = false;
    errore.textContent = e === 'place_language_mismatch' ? disaccordoDelServer(r.data) ?? 'Il paese non corrisponde alla lingua.'
      : r.status === 422 ? 'Le correzioni non vanno bene: controlla i testi (niente < > e, nel titolo e nel paese, niente { } & ") e gli argomenti.'
      : r.status === 403 ? 'Con questo account non lo puoi correggere.' : 'Non sono riuscito a salvare. Riprova.';
    errore.hidden = false;
  });

  const tutto = mk('div', 'sg-campi', ...corpo);
  tutto.addEventListener('input', controlla);
  tutto.addEventListener('change', controlla);
  return [
    tutto, errore,
    mk('p', 'piccolo', 'Resta sul sito con le correzioni e le segnalazioni si chiudono. Nel registro restano chi ha corretto e quando.'),
    mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', chiudi), salva),
  ];
}
