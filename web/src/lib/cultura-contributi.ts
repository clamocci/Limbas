// SPDX-License-Identifier: AGPL-3.0-or-later
// «Cultura», S2: le persone inseriscono poesie, filastrocche, canti, ninne nanne e indovinelli.
// Solo funzioni pure (niente DOM): le prova `node --test` in web/test/cultura-contributi.test.mjs.
// Regole: docs/Da fare/2026-12-10-cultura/contratto-sezioni.md, «Decisioni di Claudio per S2». Il server ripete gli stessi controlli: qui servono a dire
// subito cosa manca, mai a decidere.
import { disaccordoDelServer } from './paese-lingua.ts';

// ---- le rotte del server (un posto solo: se il server cambia un nome, si cambia qui) ------------------------------
export const ROTTE = {
  invia: '/v1/culture/contributions',
  /** GET (per riaprire il modulo), PUT (modifica), DELETE (ritira). */
  contributo: (id: string) => `/v1/culture/contributions/${encodeURIComponent(id)}`,
  mie: '/v1/me/culture',
  omonimi: (nome: string, paese: string) => `/v1/culture/authors/suggest?${new URLSearchParams({ name: nome, place: paese })}`,
  segnala: (id: string) => `/v1/culture/${encodeURIComponent(id)}/report`,
  coda: (lingua: string) => `/v1/review/culture?${new URLSearchParams({ language: lingua })}`,
  dettaglio: (id: string) => `/v1/review/culture/${encodeURIComponent(id)}`,
  approva: (id: string) => `/v1/review/culture/${encodeURIComponent(id)}/approve`,
  rifiuta: (id: string) => `/v1/review/culture/${encodeURIComponent(id)}/reject`,
  togli: (id: string) => `/v1/review/culture/${encodeURIComponent(id)}/remove`,
} as const;

// ---- i diritti: una funzione sola per i 70 anni ------------------------------------------------------------------
export const ANNI_DIRITTI = 70;

/** Un anno scritto in un campo: intero di quattro cifre al massimo; altrimenti `null`. */
export function annoDa(s: string | number | null | undefined): number | null {
  const t = String(s ?? '').trim();
  return /^\d{1,4}$/.test(t) ? Number(t) : null;
}

/** L'autore è morto da più di 70 anni: la poesia si tratta come libera. Stesso confronto del server (`annoCorrente - morto > 70`);
 *  l'anno di morte vuoto vale «non libera». */
export function liberaPerDiritti(morto: number | null | undefined, annoCorrente: number): boolean {
  return typeof morto === 'number' && Number.isFinite(morto) && annoCorrente - morto > ANNI_DIRITTI;
}
/** «Protetta fino al»: l'anno di morte più settanta. */
export const protettaFino = (morto: number) => morto + ANNI_DIRITTI;

export type Relazione = 'autore' | 'erede' | 'permesso' | 'altro';
export const RELAZIONI: { valore: Relazione; testo: string; sotto: string }[] = [
  { valore: 'autore', testo: 'Sono io l\'autore', sotto: '' },
  { valore: 'erede', testo: 'Sono un suo erede', sotto: 'Figlio, figlia, nipote: una delle persone a cui è passata.' },
  { valore: 'permesso', testo: 'Ho il permesso scritto degli eredi', sotto: 'Il curatore ti chiederà di mandarne una copia.' },
  { valore: 'altro', testo: 'Un\'altra persona', sotto: 'Solo per poesie libere: chi le ha scritte è morto da più di 70 anni.' },
];
export const PAROLA_EREDE_MAX = 30;

/** Le risposte a «Tu chi sei per l'autore» che il modulo propone: «un'altra persona» solo se la poesia è libera. */
export function relazioniAmmesse(morto: number | null | undefined, annoCorrente: number): Relazione[] {
  const libera = liberaPerDiritti(morto, annoCorrente);
  return RELAZIONI.map((r) => r.valore).filter((v) => v !== 'altro' || libera);
}

export type StatoDiritti = { libera: boolean; frase: string };
/** La frase sotto la domanda. Per una poesia libera non c'è niente da dichiarare (`frase` vuota). */
export function dirittiDi(nomeAutore: string, nato: number | null, morto: number | null, annoCorrente: number): StatoDiritti {
  const nome = nomeAutore.trim();
  if (liberaPerDiritti(morto, annoCorrente)) return { libera: true, frase: '' };
  if (morto === null) {
    return { libera: false, frase: `Senza l'anno di morte la poesia${nome ? ` di ${nome}` : ''} si tratta come protetta: ci serve il sì dell'autore o dei suoi eredi.${nato === null ? '' : ' Se l\'autore è vivo, lascia vuoto «Morto nel».'}` };
  }
  return { libera: false, frase: `${nome || 'L\'autore'} è morto nel ${morto}: la poesia è protetta fino al ${protettaFino(morto)}.` };
}

// ---- elenco chiuso degli argomenti --------------------------------------------------------------------------------
export const ARGOMENTI: [chiave: string, nome: string][] = [
  ['natura', 'Natura'], ['casa-famiglia', 'Casa e famiglia'], ['lavoro-campagna', 'Lavoro e campagna'],
  ['nostalgia', 'Nostalgia'], ['amore', 'Amore'], ['fede-feste', 'Fede e feste'],
];
export const ARGOMENTI_MAX = 3;

// ---- il testo, riga per riga -------------------------------------------------------------------------------------
export const RIGHE_MAX = 80;
export const RIGA_MAX = 300;
const VIETATI = /[<>{}\p{Cc}]/u;

export type Coppia = { text: string; translation: string };
export type ErroreRighe = 'testo_vuoto' | 'traduzione_vuota' | 'righe_diverse' | 'troppe_righe' | 'riga_lunga' | 'segni_vietati';
export type EsitoRighe = { coppie: Coppia[]; errore: ErroreRighe | null; righeTesto: number; righeTraduzione: number };

/** Le righe scritte (senza quelle vuote, che nel modulo separano le strofe) e a quali righe del testo corrispondono. */
const righeDi = (t: string) => t.replace(/\r\n?/g, '\n').split('\n').map((r) => r.trim()).filter(Boolean);

/** Testo e traduzione, un verso per riga: devono avere lo stesso numero di righe, e la traduzione c'è sempre. */
export function righeInCoppia(testo: string, traduzione: string): EsitoRighe {
  const a = righeDi(testo);
  const b = righeDi(traduzione);
  const fine = (errore: ErroreRighe | null): EsitoRighe => ({ coppie: errore ? [] : a.map((text, i) => ({ text, translation: b[i] })), errore, righeTesto: a.length, righeTraduzione: b.length });
  if (!a.length) return fine('testo_vuoto');
  if (!b.length) return fine('traduzione_vuota');
  if (a.length > RIGHE_MAX || b.length > RIGHE_MAX) return fine('troppe_righe');
  if ([...a, ...b].some((r) => r.length > RIGA_MAX)) return fine('riga_lunga');
  if ([...a, ...b].some((r) => VIETATI.test(r))) return fine('segni_vietati');
  if (a.length !== b.length) return fine('righe_diverse');
  return fine(null);
}

export function messaggioRighe(e: EsitoRighe, cosa = 'il testo'): { campo: 'testo' | 'traduzione'; testo: string } | null {
  switch (e.errore) {
    case 'testo_vuoto': return { campo: 'testo', testo: `Scrivi ${cosa}.` };
    case 'traduzione_vuota': return { campo: 'traduzione', testo: 'La traduzione in italiano ci vuole: scrivila riga per riga.' };
    case 'righe_diverse': return { campo: 'traduzione', testo: `Il testo ha ${e.righeTesto} ${e.righeTesto === 1 ? 'riga' : 'righe'} e la traduzione ${e.righeTraduzione}: una riga in italiano per ogni riga.` };
    case 'troppe_righe': return { campo: 'testo', testo: `Al massimo ${RIGHE_MAX} righe.` };
    case 'riga_lunga': return { campo: 'testo', testo: `Una riga può avere al massimo ${RIGA_MAX} caratteri.` };
    case 'segni_vietati': return { campo: 'testo', testo: 'Non vanno i segni < > { }.' };
    default: return null;
  }
}

// ---- i dati del modulo e il loro controllo ------------------------------------------------------------------------
export type Tipo = 'poesia' | 'filastrocca' | 'canto' | 'ninna-nanna' | 'indovinelli';
export type Origine = 'quaderno' | 'foglio' | 'stampata' | 'orale';

export type DatiAutore = { id: string; nome: string; paese: string; nato: string; circa: boolean; morto: string; chiEra: string };
export type DatiContributo = {
  tipo: Tipo; titolo: string; paese: string; lingua: string; testo: string; traduzione: string;
  quando: string; argomenti: string[]; origine: Origine | ''; origineNota: string;
  autore: DatiAutore; relazione: Relazione | ''; parola: string; consenso: boolean; nomeAutore: boolean;
  risposta: string; rispostaTraduzione: string; note: string;
};

export const CHI_ERA_MAX = 400;
export const TITOLO_MIN = 2;
export const TITOLO_MAX = 120;
export const NOME_MAX = 120;
export const PAESE_MAX = 120;
export const QUANDO_MAX = 80;
export const NOTA_ORIGINE_MAX = 200;
export const RISPOSTA_MAX = 120;
export const NOTE_MAX = 2000;
export const NASCITA_MIN = 1000;
/** Titoli, nomi e paesi rifiutano anche { } & e le virgolette (come i soprannomi). */
const SEGNI_TITOLO = /[<>{}&"\p{Cc}]/u;

/** Il titolo quando chi scrive non ne mette uno: la prima riga, senza i segni che il server non accetta, accorciata a una parola intera. */
export function titoloDa(testo: string): string {
  const prima = righeDi(testo)[0] ?? '';
  const pulita = prima.replace(/[<>{}&"\p{Cc}]/gu, '').replace(/\s+/g, ' ').trim();
  if (pulita.length <= TITOLO_MAX) return pulita;
  const taglio = pulita.slice(0, TITOLO_MAX);
  const spazio = taglio.lastIndexOf(' ');
  return (spazio > TITOLO_MIN ? taglio.slice(0, spazio) : taglio).trim();
}

export type Errori = Partial<Record<
  'titolo' | 'paese' | 'lingua' | 'testo' | 'traduzione' | 'quando' | 'argomenti' | 'origine' | 'origine-nota' | 'autore-nome' | 'autore-paese' | 'autore-nato' | 'autore-morto'
  | 'chi-era' | 'relazione' | 'consenso' | 'nome-autore' | 'risposta' | 'risposta-traduzione' | 'note', string>>;

/** I campi che mancano o non vanno, uno per campo, nel testo che si mostra accanto. Vuoto = si può mandare. */
export function controllaContributo(d: DatiContributo, annoCorrente: number): Errori {
  const e: Errori = {};
  const poesia = d.tipo === 'poesia';
  const indovinello = d.tipo === 'indovinelli';
  if (d.titolo.trim() && (d.titolo.trim().length < TITOLO_MIN || d.titolo.trim().length > TITOLO_MAX || SEGNI_TITOLO.test(d.titolo)))
    e.titolo = d.titolo.trim().length > TITOLO_MAX ? `Al massimo ${TITOLO_MAX} caratteri.` : 'Un titolo di almeno due caratteri, senza i segni < > { } & ".';
  else if (!d.titolo.trim() && titoloDa(d.testo).length < TITOLO_MIN && d.testo.trim()) e.titolo = 'Scrivi un titolo: dalla prima riga non si ricava.';
  if (d.paese.trim().length > PAESE_MAX) e.paese = `Al massimo ${PAESE_MAX} caratteri.`;
  if (!d.lingua) e.lingua = 'Scegli la lingua.';

  const r = righeInCoppia(d.testo, d.traduzione);
  const m = messaggioRighe(r, indovinello ? 'la domanda' : poesia ? 'la poesia' : 'il testo');
  if (m) e[m.campo] = m.testo;
  if (indovinello) {
    if (!d.risposta.trim()) e.risposta = 'Scrivi la risposta.';
    else if (d.risposta.trim().length > RISPOSTA_MAX || VIETATI.test(d.risposta)) e.risposta = `Al massimo ${RISPOSTA_MAX} caratteri, senza i segni < > { }.`;
    if (!d.rispostaTraduzione.trim()) e['risposta-traduzione'] = 'La risposta in italiano ci vuole.';
    else if (d.rispostaTraduzione.trim().length > RISPOSTA_MAX || VIETATI.test(d.rispostaTraduzione)) e['risposta-traduzione'] = `Al massimo ${RISPOSTA_MAX} caratteri, senza i segni < > { }.`;
    if (righeDi(d.testo).length > 1 || righeDi(d.traduzione).length > 1) e.testo ??= 'Un indovinello alla volta, su una riga sola.';
  } else {
    if (d.argomenti.length < 1) e.argomenti = 'Scegli almeno un argomento.';
    else if (d.argomenti.length > ARGOMENTI_MAX) e.argomenti = `Al massimo ${ARGOMENTI_MAX} argomenti.`;
  }
  if (d.quando.trim().length > QUANDO_MAX || (d.quando.trim() && SEGNI_TITOLO.test(d.quando))) e.quando = `Al massimo ${QUANDO_MAX} caratteri, senza i segni < > { } & ".`;

  if (d.note.trim().length > NOTE_MAX) e.note = `Al massimo ${NOTE_MAX} caratteri.`;
  else if (/[<>]/.test(d.note)) e.note = 'Non vanno i segni < >.';

  if (!d.origine) e.origine = 'Dicci da dove viene.';
  else if (d.origine === 'stampata' && !d.origineNota.trim()) e['origine-nota'] = 'Scrivi dove è stampata: titolo del libro o del giornale, anno.';
  else if (d.origineNota.trim().length > NOTA_ORIGINE_MAX) e['origine-nota'] = `Al massimo ${NOTA_ORIGINE_MAX} caratteri.`;

  if (poesia) {
    const nato = annoDa(d.autore.nato);
    const morto = annoDa(d.autore.morto);
    if (!d.autore.id) {
      const nome = d.autore.nome.trim();
      if (!nome) e['autore-nome'] = 'Scrivi il nome dell\'autore.';
      else if (nome.length < 2 || nome.length > NOME_MAX || SEGNI_TITOLO.test(nome)) e['autore-nome'] = `Da due a ${NOME_MAX} caratteri, senza i segni < > { } & ".`;
      const paese = d.autore.paese.trim();
      if (!paese) e['autore-paese'] = 'Scrivi il paese dell\'autore.';
      else if (paese.length > PAESE_MAX || SEGNI_TITOLO.test(paese)) e['autore-paese'] = `Al massimo ${PAESE_MAX} caratteri, senza i segni < > { } & ".`;
      if (nato === null) e['autore-nato'] = 'Scrivi l\'anno di nascita (anche circa).';
      else if (nato < NASCITA_MIN || nato > annoCorrente) e['autore-nato'] = `Un anno fra ${NASCITA_MIN} e ${annoCorrente}.`;
      if (d.autore.morto.trim()) {
        if (morto === null) e['autore-morto'] = 'Scrivi l\'anno con quattro cifre, o lascia vuoto.';
        else if (morto > annoCorrente) e['autore-morto'] = 'L\'anno di morte è nel futuro.';
        else if (nato !== null && morto < nato) e['autore-morto'] = 'L\'anno di morte viene prima di quello di nascita.';
      }
      if (d.autore.chiEra.length > CHI_ERA_MAX) e['chi-era'] = `Al massimo ${CHI_ERA_MAX} caratteri.`;
    }
    if (!d.relazione) e.relazione = 'Scegli chi sei per l\'autore.';
    else if (!relazioniAmmesse(morto, annoCorrente).includes(d.relazione)) e.relazione = 'Per una poesia ancora protetta serve l\'autore, un erede o il permesso scritto degli eredi.';
    if (d.parola.trim().length > PAROLA_EREDE_MAX) e.relazione = `La parola può avere al massimo ${PAROLA_EREDE_MAX} caratteri.`;
    if (!d.nomeAutore) e['nome-autore'] = 'Il nome dell\'autore deve comparire con la poesia: spunta la casella.';
  }
  if (!d.consenso) e.consenso = 'Per pubblicarlo serve il tuo sì alla licenza.';
  return e;
}

/** I campi della richiesta al server (forma del contratto). Un testo facoltativo vuoto non si manda mai: il server rifiuta le stringhe vuote. */
export function costruisciRichiesta(d: DatiContributo): Record<string, unknown> {
  const piena = (s: string) => s.trim() || undefined;
  const indovinello = d.tipo === 'indovinelli';
  const r = righeInCoppia(d.testo, d.traduzione);
  const body: Record<string, unknown> = {
    kind: d.tipo,
    title: piena(d.titolo) ?? titoloDa(d.testo),
    language: d.lingua,
    place: piena(d.paese),
    when: indovinello || d.tipo === 'poesia' ? undefined : piena(d.quando),
    origin: { kind: d.origine, note: piena(d.origineNota) },
    consent: d.consenso,
    note: piena(d.note),
  };
  if (indovinello) {
    body.riddles = [{ question: righeDi(d.testo)[0], translation: righeDi(d.traduzione)[0], answer: d.risposta.trim(), answerTranslation: d.rispostaTraduzione.trim() }];
  } else {
    body.topics = d.argomenti;
    body.verses = r.coppie;
  }
  if (d.tipo === 'poesia') {
    if (d.autore.id) body.authorId = d.autore.id;
    else {
      body.newAuthor = {
        name: d.autore.nome.trim(), place: d.autore.paese.trim(), born: annoDa(d.autore.nato), bornApprox: d.autore.circa || undefined,
        died: annoDa(d.autore.morto) ?? undefined, bio: piena(d.autore.chiEra),
      };
    }
    body.relation = d.relazione;
    body.relationWord = d.relazione === 'erede' ? piena(d.parola) : undefined;
  }
  return body;
}

// ---- risposte del server -----------------------------------------------------------------------------------------
type Campo = keyof Errori | 'invio';
/** I nomi dei campi della richiesta (`errors` di 422 invalid_text) e il campo del modulo che li mostra. */
const CAMPO_DEL_SERVER: Record<string, Campo> = {
  title: 'titolo', language: 'lingua', place: 'paese', when: 'quando', topics: 'argomenti', verses: 'testo', riddles: 'testo', author: 'autore-nome',
  'newAuthor.name': 'autore-nome', 'newAuthor.place': 'autore-paese', born: 'autore-nato', died: 'autore-morto', bio: 'chi-era', bioBy: 'chi-era',
  relation: 'relazione', relationWord: 'relazione', origin: 'origine', note: 'note', kind: 'invio',
};
const TESTO_CAMPO: Partial<Record<Campo, string>> = {
  titolo: 'Il titolo non va: due o più caratteri, senza i segni < > { } & ".', lingua: 'Scegli una lingua dall\'elenco.', paese: 'Il paese non va: controlla.',
  quando: 'Quando si diceva: al massimo 80 caratteri, senza i segni < > { } & ".', argomenti: 'Da uno a tre argomenti, dall\'elenco.',
  testo: 'Qualcosa non va nelle righe: controlla il testo e la traduzione, una riga in italiano per ogni riga.',
  'autore-nome': 'Il nome dell\'autore non va: controlla.', 'autore-paese': 'Il paese dell\'autore non va: controlla.', 'autore-nato': 'L\'anno di nascita non va.',
  'autore-morto': 'L\'anno di morte non va.', 'chi-era': '«Chi era» non va: al massimo 400 caratteri.', relazione: 'Scegli chi sei per l\'autore.',
  origine: 'Dicci da dove viene (e per una stampata dove).', note: 'Le note non vanno: al massimo 2000 caratteri, senza i segni < >.',
};
const ERRORI_SERVER: Record<string, [campo: Campo, testo: string]> = {
  rights_required: ['relazione', 'Per questa poesia serve la dichiarazione dei diritti: scegli chi sei per l\'autore (autore, erede o permesso degli eredi).'],
  consent_required: ['consenso', 'Per pubblicarlo serve il tuo sì alla licenza.'],
  author_exists: ['autore-nome', 'C\'è già un autore con questo nome, paese e anno di nascita: l\'abbiamo scelto qui sotto, controlla e manda di nuovo.'],
  already_proposed: ['invio', 'Lo hai già mandato: sta aspettando un curatore.'],
  not_pending: ['invio', 'Non si può più cambiare: il curatore l\'ha già letto.'],
  too_many_requests: ['invio', 'Hai mandato molte proposte in poco tempo: riprova fra un po\'.'],
  not_found: ['invio', 'Non trovo qualcosa che serve (la lingua o l\'autore scelto): ricarica la pagina.'],
  profile_incomplete: ['invio', 'Prima completa il tuo profilo.'],
};
export type RispostaErrore = { campo: Campo; testo: string; altri: [Campo, string][]; autoreId?: string };
/** Cosa dire e dove, dalla risposta del server. Un codice sconosciuto va in fondo al modulo, con il testo che non perde niente. */
export function leggiErroreServer(status: number, dati: { error?: string; errors?: string[]; authorId?: string; place?: string; language?: string; expected?: string; accepted?: string[] } | null | undefined): RispostaErrore {
  const codice = dati?.error;
  const mismatch = disaccordoDelServer(dati);
  if (mismatch) return { campo: 'lingua', testo: mismatch, altri: [] };
  const noto = codice ? ERRORI_SERVER[codice] : undefined;
  if (noto) return { campo: noto[0], testo: noto[1], altri: [], autoreId: codice === 'author_exists' ? dati?.authorId : undefined };
  if (codice === 'invalid_text' && Array.isArray(dati?.errors) && dati!.errors!.length) {
    const visti: [Campo, string][] = [];
    for (const nome of dati!.errors!) {
      const campo = CAMPO_DEL_SERVER[nome] ?? 'invio';
      if (visti.some(([c]) => c === campo)) continue;
      visti.push([campo, TESTO_CAMPO[campo] ?? 'Qualcosa non va nei testi: non vanno i segni < >. Controlla e riprova.']);
    }
    return { campo: visti[0][0], testo: visti[0][1], altri: visti.slice(1) };
  }
  if (status === 429) return { campo: 'invio', testo: ERRORI_SERVER.too_many_requests[1], altri: [] };
  if (status === 422 || status === 400) return { campo: 'invio', testo: 'Qualcosa non va nei testi: non vanno i segni < >. Controlla e riprova.', altri: [] };
  return { campo: 'invio', testo: 'Non sono riuscito a mandarlo. Quello che hai scritto è ancora qui: riprova fra poco.', altri: [] };
}

// ---- chi ha inserito ---------------------------------------------------------------------------------------------
/** «Anna, erede dell'autore». `relazione` è il testo del server: «l'autore», «erede», «erede, nipote», «con il permesso degli eredi» o niente. */
export function inseritoDa(nome: string, relazione: string | null | undefined): string {
  const rel = (relazione ?? '').trim();
  const detto = rel === 'l\'autore' ? 'che l\'ha scritta' : rel.startsWith('erede') ? rel.replace(/^erede/, 'erede dell\'autore') : rel;
  return `${nome}${detto ? `, ${detto}` : ''}`;
}
/** «Inserita da Anna, erede dell'autore». */
export const inseritaDa = (tipo: string, nome: string, relazione: string | null | undefined) => `${tipo === 'indovinelli' ? 'Inserito' : 'Inserita'} da ${inseritoDa(nome, relazione)}`;

/** Da dove viene, a parole: la risposta data nel modulo. */
export function origineTesto(kind: string, nota: string | null | undefined): string {
  const base: Record<string, string> = { quaderno: 'Un quaderno o un manoscritto di famiglia, scritto a mano.', foglio: 'Un foglio sciolto, una lettera o un biglietto.', stampata: 'Stampato', orale: 'A voce: chi l\'ha inserito lo scrive come se lo ricorda.' };
  const t = base[kind] ?? '';
  const n = (nota ?? '').trim();
  return kind === 'stampata' ? `Stampato${n ? `: ${n}` : ''}.` : [t, n].filter(Boolean).join(' ');
}

// ---- le mie proposte e la coda -----------------------------------------------------------------------------------
export type StatoContributo = 'pending' | 'approved' | 'rejected' | 'withdrawn' | 'removed';
export const STATO_TESTO: Record<string, string> = { pending: 'In revisione', approved: 'Pubblicata', rejected: 'Non accettata', withdrawn: 'Ritirata da te', removed: 'Tolta' };
export const TIPO_TESTO: Record<string, string> = { poesia: 'Poesia', filastrocca: 'Filastrocca', canto: 'Canto', 'ninna-nanna': 'Ninna nanna', indovinelli: 'Indovinello' };
export const indirizzoModulo = (tipo: string) => `/cultura/aggiungi/${tipo === 'poesia' ? 'poesia' : tipo === 'indovinelli' ? 'indovinello' : 'filastrocca'}/`;
export const indirizzoModifica = (tipo: string, id: string) => `${indirizzoModulo(tipo)}?modifica=${encodeURIComponent(id)}`;
