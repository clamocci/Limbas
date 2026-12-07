// SPDX-License-Identifier: AGPL-3.0-or-later
// Categorie ed esempi d'uso dell'archivio, uguali nella pagina della parola e in revisione.

/** Che cosa vuol dire la categoria, in parole semplici: serve a scegliere il significato. */
const SPIEGA: Record<string, string> = {
  'nome m': 'indica una persona, un animale o una cosa', 'nome f': 'indica una persona, un animale o una cosa',
  verbo: 'dice un\'azione o uno stato', aggettivo: 'descrive o precisa un nome', avverbio: 'precisa un verbo o un aggettivo',
  pronome: 'sta al posto di un nome', determinante: 'accompagna un nome', preposizione: 'introduce un complemento',
  congiunzione: 'lega parole o frasi', interiezione: 'si dice da sola, per esclamare',
};

export const descriviCategoria = (c: string) => (SPIEGA[c] ? `${c} · ${SPIEGA[c]}` : c);

/** «*questo* libro è mio» → la parola fra asterischi va in evidenza. Restituisce i pezzi, virgolette comprese. */
export function pezziEsempio(testo: string): Node[] {
  const nodi = testo.split('*').map((pezzo, i) => {
    if (!(i % 2)) return document.createTextNode(pezzo);
    const em = document.createElement('em');
    em.textContent = pezzo;
    return em;
  });
  return [document.createTextNode('«'), ...nodi, document.createTextNode('»')];
}
