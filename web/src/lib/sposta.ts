// SPDX-License-Identifier: AGPL-3.0-or-later
// «Sposta su un altro significato»: il pannello con le altre voci della stessa parola italiana.
import { api } from './traduci';
import { mk, bottone } from './staff';
import { descriviCategoria, pezziEsempio } from './categorie';

export type Significato = { id: string; context: string; example: string | null };

export function pannelloSposta(box: HTMLElement, opts: {
  proposta: string;
  testo: string;
  italiano: string;
  significati: Significato[];
  annulla: () => void;
  spostata: () => void;
}) {
  box.textContent = '';
  let scelto = opts.significati.length === 1 ? opts.significati[0].id : '';
  const errore = mk('div', 'errore');
  errore.setAttribute('role', 'alert');
  errore.hidden = true;

  const titolo = mk('span', 'etichetta', `Sposta «${opts.testo}» su un altro significato di «${opts.italiano}»`);
  titolo.id = `${box.id}-t`;
  const elenco = mk('div', 'scelta-tipo');
  elenco.setAttribute('role', 'radiogroup');
  elenco.setAttribute('aria-labelledby', titolo.id);

  const ok = bottone('btn btn-pieno', 'Sposta', async () => {
    ok.disabled = true;
    errore.hidden = true;
    const r = await api(`/v1/proposals/${opts.proposta}/move`, { body: { unitId: scelto } });
    if (r.ok) { opts.spostata(); return; }
    const codice = (r.data as any)?.error;
    errore.textContent = codice === 'duplicate_variant' ? 'In quel significato questa forma c\'è già, con lo stesso paese.'
      : codice === 'own_proposal' ? 'È una tua proposta: la sposta un altro curatore.'
      : codice === 'not_movable' ? 'Nel frattempo è cambiata: ricarica la pagina.' : 'Non sono riuscito a spostarla. Riprova.';
    errore.hidden = false;
    ok.disabled = false;
  });
  ok.disabled = !scelto;

  for (const s of opts.significati) {
    const radio = mk('input');
    radio.type = 'radio';
    radio.name = `${box.id}-significato`;
    radio.value = s.id;
    radio.checked = s.id === scelto;
    const testo = mk('span', '');
    if (s.example) testo.append(mk('span', 'es-it', ...pezziEsempio(s.example)));
    testo.append(mk('span', 'cat', descriviCategoria(s.context)));
    const riga = mk('label', radio.checked ? 'on' : '', radio, mk('span', 'dot'), testo);
    radio.addEventListener('change', () => {
      scelto = s.id;
      ok.disabled = false;
      for (const l of elenco.children) l.classList.toggle('on', l === riga);
    });
    elenco.append(riga);
  }

  box.append(titolo, elenco, errore, mk('div', 'pannello-azioni', bottone('btn btn-vuoto', 'Annulla', opts.annulla), ok));
  box.hidden = false;
  box.scrollIntoView({ block: 'nearest' });
  elenco.querySelector('input')?.focus({ preventScroll: true });
}
