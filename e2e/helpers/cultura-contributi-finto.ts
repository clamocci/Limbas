// SPDX-License-Identifier: AGPL-3.0-or-later
// Il server finto dei contributi di «Cultura» (S2): risponde alle rotte di inserimento, «I miei contributi» e revisione del curatore con le forme del contratto
// (docs/Da fare/2026-12-10-cultura/contratto-sezioni.md, «Chiarimenti del server S2»), con dati inventati segnati [ESEMPIO]. Applica le regole che contano
// (diritti a 70 anni, consenso, traduzione riga per riga, autore già esistente) e, quando il curatore approva, mette la poesia fra quelle pubbliche del
// server finto di S1 (cultura-finto.ts), così «inserisci → approva → compare» si prova senza il server vero. Nessuna richiesta esce dal browser.
import type { Page, Route } from '@playwright/test';
import { AUTORI, POESIE, type AutoreDati, type Poesia } from './cultura-finto';

type Richiesta = Record<string, any>;
export type Contributo = { id: string; status: 'pending' | 'approved' | 'rejected' | 'withdrawn'; richiesta: Richiesta; di: 'anna' | 'bruno'; submittedAt: string; reason: string | null; consentAt: string };
export type Stato = {
  /** Chi guarda: `anna` inserisce, `bruno` è curatore del nuorese, `nessuno` non è entrato. Si cambia a metà prova. */
  chi: 'anna' | 'bruno' | 'nessuno';
  contributi: Contributo[];
  /** Le richieste di inserimento e modifica ricevute, per le asserzioni. */
  invii: { metodo: string; id: string | null; corpo: Richiesta }[];
  /** Quante delle prossime POST rispondere con un errore del server (la bozza non si deve perdere). */
  guasti: number;
  ripristina: () => void;
};

const COMUNI = [{ name: 'Bitti', province: 'NU', language: 'nuorese' }, { name: 'Sanluri', province: 'SU', language: 'sro' }, { name: 'Ozieri', province: 'SS', language: 'src' }];
const LINGUE: Record<string, string> = { nuorese: 'Sardo nuorese', src: 'Sardo logudorese', sro: 'Sardo campidanese', sdn: 'Gallurese' };
const TEMI: Record<string, string> = { natura: 'Natura', 'casa-famiglia': 'Casa e famiglia', 'lavoro-campagna': 'Lavoro e campagna', nostalgia: 'Nostalgia', amore: 'Amore', 'fede-feste': 'Fede e feste' };
const piega = (s: string) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').trim().replace(/\s+/g, ' ').toLowerCase();
const anno = () => new Date().getFullYear();
const libera = (morto: number | null | undefined) => typeof morto === 'number' && anno() - morto > 70;
const NOME: Record<string, string> = { anna: 'Anna', bruno: 'Bruno' };

const diritti = (nome: string, morto: number | null | undefined) => (morto == null
  ? { licence: 'CC BY-SA 4.0', free: false, protectedUntil: null, text: `La poesia è di ${nome}, ancora protetta dal diritto d'autore, e si pubblica con il suo consenso.` }
  : libera(morto) ? { licence: 'CC BY-SA 4.0', free: true, protectedUntil: null, text: `La poesia è libera da diritti: l'autore è morto nel ${morto}, più di 70 anni fa.` }
    : { licence: 'CC BY-SA 4.0', free: false, protectedUntil: morto + 70, text: `La poesia è di ${nome} e dei suoi eredi fino al ${morto + 70}.` });

const relazioneTesto = (r: string, parola?: string) => (r === 'autore' ? 'l\'autore' : r === 'erede' ? (parola ? `erede, ${parola}` : 'erede') : r === 'permesso' ? 'con il permesso degli eredi' : null);

/** Installa il server finto dei contributi sopra quello pubblico di S1 (va chiamato dopo `installaCulturaFinta`). */
export async function installaContributiFinti(page: Page, iniziale: Stato['chi'] = 'anna'): Promise<Stato> {
  const aggiunte: Poesia[] = [];
  const autoriAggiunti: AutoreDati[] = [];
  const stato: Stato = {
    chi: iniziale, contributi: [], invii: [], guasti: 0,
    ripristina: () => {
      for (const p of aggiunte) { const i = POESIE.indexOf(p); if (i >= 0) POESIE.splice(i, 1); }
      for (const a of autoriAggiunti) { const i = AUTORI.indexOf(a); if (i >= 0) AUTORI.splice(i, 1); }
    },
  };
  let n = 0;

  const forma = (c: Contributo) => ({ id: c.id, status: c.status, reason: c.reason, ...c.richiesta, consent: true });
  const errore = (route: Route, status: number, corpo: unknown) => route.fulfill({ status, json: corpo });

  /** Il controllo di forma del server, per ciò che i test toccano. */
  function controlla(r: Richiesta): { status: number; corpo: unknown } | null {
    const campi: string[] = [];
    if (!['poesia', 'filastrocca', 'canto', 'ninna-nanna', 'indovinelli'].includes(r.kind)) campi.push('kind');
    if (typeof r.title !== 'string' || r.title.length < 2 || /[<>{}&"]/.test(r.title)) campi.push('title');
    if (r.kind === 'indovinelli') { if (!Array.isArray(r.riddles) || !r.riddles.length) campi.push('riddles'); }
    else {
      if (!Array.isArray(r.verses) || !r.verses.length || r.verses.some((v: any) => !v.text?.trim() || !v.translation?.trim())) campi.push('verses');
      if (!Array.isArray(r.topics) || r.topics.length < 1 || r.topics.length > 3) campi.push('topics');
    }
    if (!['quaderno', 'foglio', 'stampata', 'orale'].includes(r.origin?.kind) || (r.origin?.kind === 'stampata' && !r.origin?.note)) campi.push('origin');
    if (campi.length) return { status: 422, corpo: { error: 'invalid_text', errors: campi } };
    if (r.kind === 'poesia') {
      if ((r.authorId == null) === (r.newAuthor == null)) return { status: 422, corpo: { error: 'invalid_text', errors: ['author'] } };
      const morto = r.authorId ? AUTORI.find((a) => a.id === r.authorId)?.died : r.newAuthor?.died;
      if (r.authorId && !AUTORI.some((a) => a.id === r.authorId)) return { status: 404, corpo: { error: 'not_found' } };
      if (r.relation === 'altro' && !libera(morto)) return { status: 422, corpo: { error: 'rights_required' } };
      if (!r.relation) return { status: 422, corpo: { error: 'rights_required' } };
      if (r.newAuthor) {
        const uguale = AUTORI.find((a) => piega(a.name) === piega(r.newAuthor.name) && piega(a.place) === piega(r.newAuthor.place) && a.born === r.newAuthor.born);
        if (uguale) return { status: 409, corpo: { error: 'author_exists', authorId: uguale.id } };
      }
    }
    if (r.consent !== true) return { status: 422, corpo: { error: 'consent_required' } };
    return null;
  }

  function dettaglioCurat(c: Contributo) {
    const r = c.richiesta;
    const esistente = r.authorId ? AUTORI.find((a) => a.id === r.authorId) : null;
    const na = r.newAuthor;
    const nome = esistente?.name ?? na?.name;
    const morto = esistente?.died ?? na?.died;
    const omonimi = nome ? AUTORI.filter((a) => piega(a.name) === piega(nome) && a !== esistente).map((a) => ({
      id: a.id, name: a.name, place: a.place, born: a.born, died: a.died ?? null, poemCount: POESIE.filter((p) => AUTORI[p.autore - 1] === a).length, visible: true })) : [];
    return {
      item: {
        id: c.id, kind: r.kind, title: r.title, language: { code: r.language, name: LINGUE[r.language] }, place: r.place ?? null, when: r.when ?? null,
        topics: (r.topics ?? []).map((k: string) => ({ key: k, label: TEMI[k] })), verses: r.verses ?? [], riddles: (r.riddles ?? []).map((x: any) => ({ question: x.question, italian: x.translation, answer: x.answer, answerItalian: x.answerTranslation })),
        origin: r.origin,
      },
      author: nome ? {
        id: esistente?.id ?? 'nuovo', name: nome, place: esistente?.place ?? na.place, born: esistente?.born ?? na.born, bornApprox: !!na?.bornApprox, died: morto ?? null,
        bio: na?.bio ?? null, bioBy: null, isNew: !esistente, sameName: omonimi,
      } : null,
      rights: r.kind === 'poesia' ? diritti(nome, morto) : null,
      status: c.status, reason: c.reason, mine: c.di === (stato.chi === 'bruno' ? 'bruno' : 'anna') && stato.chi !== 'nessuno', by: NOME[c.di], submittedAt: c.submittedAt,
      relation: r.relation ?? null, relationWord: r.relationWord ?? null, consentAt: c.consentAt, consentVersion: 'cultura-2026-12-11-bozza', showBio: !!morto, openReports: 0,
    };
  }

  function pubblica(c: Contributo, correzioni: Richiesta, unisciA: string | null) {
    const r = { ...c.richiesta, ...correzioni };
    if (r.kind !== 'poesia') return;
    let autore: AutoreDati | undefined = unisciA ? AUTORI.find((a) => a.id === unisciA) : r.authorId ? AUTORI.find((a) => a.id === r.authorId) : undefined;
    if (!autore) {
      const na = { ...r.newAuthor, ...(correzioni.author ?? {}) };
      autore = { id: `00000000-0000-4000-8000-${String(900 + autoriAggiunti.length).padStart(12, '0')}`, name: na.name, place: na.place, born: na.born, died: na.died ?? undefined, bornApprox: na.bornApprox, bio: na.bio, bioBy: undefined };
      AUTORI.push(autore);
      autoriAggiunti.push(autore);
    }
    const poesia: Poesia = {
      id: c.id, title: r.title, lingua: r.language, autore: AUTORI.indexOf(autore) + 1, temi: r.topics, versi: r.verses.map((v: any) => [v.text, v.translation]), fonte: 'Contributo, 2026',
      contributo: { name: NOME[c.di], relation: relazioneTesto(r.relation, r.relationWord), origin: r.origin, rights: diritti(autore.name, autore.died) },
    };
    POESIE.unshift(poesia);
    aggiunte.push(poesia);
  }

  await page.route('**/api/v1/**', async (route: Route) => {
    const u = new URL(route.request().url());
    const p = u.pathname.replace('/api/v1', '');
    const m = route.request().method();
    const json = (corpo: unknown, status = 200) => route.fulfill({ status, json: corpo });
    const corpo = () => (route.request().postDataJSON() ?? {}) as Richiesta;
    const io = stato.chi;

    if (p === '/me') {
      if (io === 'nessuno') return json({ error: 'unauthorized' }, 401);
      return json({ email: `${io}@esempio.it`, nickname: NOME[io], showName: true, avatar: null, profileComplete: true, isAdmin: false, curatorLanguages: io === 'bruno' ? ['nuorese'] : [] });
    }
    if (p === '/comuni') return json(COMUNI);

    if (p === '/culture/authors/suggest') {
      if (io === 'nessuno') return json({ error: 'unauthorized' }, 401);
      const nome = piega(u.searchParams.get('name') ?? '');
      const paese = piega(u.searchParams.get('place') ?? '');
      const trovati = nome.length < 2 ? [] : AUTORI.filter((a) => piega(a.name) === nome).map((a) => ({
        id: a.id, name: a.name, place: a.place, born: a.born, bornApprox: !!a.bornApprox, died: a.died ?? null, poemCount: POESIE.filter((x) => AUTORI[x.autore - 1] === a).length, samePlace: !!paese && piega(a.place) === paese }))
        .sort((x, y) => Number(y.samePlace) - Number(x.samePlace));
      return json({ authors: trovati });
    }

    if (p === '/culture/contributions' && m === 'POST') {
      if (io === 'nessuno') return json({ error: 'unauthorized' }, 401);
      const c = corpo();
      stato.invii.push({ metodo: 'POST', id: null, corpo: c });
      if (stato.guasti > 0) { stato.guasti--; return errore(route, 500, { error: 'boom' }); }
      const sbagliato = controlla(c);
      if (sbagliato) return errore(route, sbagliato.status, sbagliato.corpo);
      const id = `c-${String(++n).padStart(12, '0')}`;
      stato.contributi.unshift({ id, status: 'pending', richiesta: c, di: io === 'bruno' ? 'bruno' : 'anna', submittedAt: new Date().toISOString(), reason: null, consentAt: new Date().toISOString() });
      return json({ id, status: 'pending' }, 201);
    }
    const uno = /^\/culture\/contributions\/([^/]+)$/.exec(p);
    if (uno) {
      const c = stato.contributi.find((x) => x.id === uno[1] && x.di === (io === 'bruno' ? 'bruno' : 'anna'));
      if (io === 'nessuno') return json({ error: 'unauthorized' }, 401);
      if (!c) return json({ error: 'not_found' }, 404);
      if (m === 'GET') return json(forma(c));
      if (c.status !== 'pending') return json({ error: 'not_pending' }, 409);
      if (m === 'DELETE') { c.status = 'withdrawn'; return route.fulfill({ status: 204 }); }
      if (m === 'PUT') {
        const nuovo = corpo();
        stato.invii.push({ metodo: 'PUT', id: c.id, corpo: nuovo });
        const sbagliato = controlla(nuovo);
        if (sbagliato) return errore(route, sbagliato.status, sbagliato.corpo);
        c.richiesta = nuovo;
        return route.fulfill({ status: 204 });
      }
    }
    if (p === '/me/culture') {
      if (io === 'nessuno') return json({ error: 'unauthorized' }, 401);
      return json({ items: stato.contributi.filter((c) => c.di === (io === 'bruno' ? 'bruno' : 'anna')).map((c) => ({
        id: c.id, kind: c.richiesta.kind, title: c.richiesta.title, language: { code: c.richiesta.language, name: LINGUE[c.richiesta.language] }, place: c.richiesta.place ?? null,
        status: c.status, reason: c.reason, submittedAt: c.submittedAt, decidedAt: null,
        author: c.richiesta.newAuthor ? { name: c.richiesta.newAuthor.name, place: c.richiesta.newAuthor.place, born: c.richiesta.newAuthor.born } : null })) });
    }

    // ---- il curatore
    if (p === '/review/summary') return json({ decidedToday: 0, languages: [{ code: 'nuorese', pending: stato.contributi.filter((c) => c.status === 'pending').length, oldest: null, reports: 0 }] });
    if (p === '/review/culture') {
      if (io !== 'bruno') return json({ error: 'not_a_curator' }, 403);
      const attesa = stato.contributi.filter((c) => c.status === 'pending' && c.richiesta.language === (u.searchParams.get('language') ?? ''));
      return json({ remaining: attesa.length, items: attesa.map((c) => ({ id: c.id, kind: c.richiesta.kind, title: c.richiesta.title, place: c.richiesta.place ?? null, submittedAt: c.submittedAt, mine: c.di === 'bruno', by: NOME[c.di] })) });
    }
    const rev = /^\/review\/culture\/([^/]+)(?:\/(approve|reject|remove))?$/.exec(p);
    if (rev) {
      if (io !== 'bruno') return json({ error: 'not_a_curator' }, 403);
      const c = stato.contributi.find((x) => x.id === rev[1]);
      if (!c) return json({ error: 'not_found' }, 404);
      if (m === 'GET') return json(dettaglioCurat(c));
      stato.invii.push({ metodo: rev[2] ?? m, id: c.id, corpo: corpo() });
      if (c.di === 'bruno') return json({ error: 'own_contribution' }, 403);
      if (rev[2] === 'remove') {
        if (c.status !== 'approved') return json({ error: 'not_approved' }, 409);
        c.status = 'removed'; c.reason = String(corpo().reason ?? '');
        return route.fulfill({ status: 204 });
      }
      if (c.status !== 'pending') return json({ error: 'already_decided' }, 409);
      if (rev[2] === 'approve') {
        const { mergeInto, ...correzioni } = corpo();
        pubblica(c, correzioni, mergeInto ?? null);
        c.status = 'approved';
        return route.fulfill({ status: 204 });
      }
      if (rev[2] === 'reject') {
        const motivo = String(corpo().reason ?? '').trim();
        if (!motivo) return json({ error: 'invalid_text', errors: ['reason'] }, 422);
        c.status = 'rejected'; c.reason = motivo;
        return route.fulfill({ status: 204 });
      }
    }
    return route.fallback();
  });
  return stato;
}
