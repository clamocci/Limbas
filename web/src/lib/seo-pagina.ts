// SPDX-License-Identifier: AGPL-3.0-or-later
// Le pagine di una voce (/parola/?p=…, /frase/?id=… e le altre di PER_VOCE) sono un HTML solo: titolo, descrizione e `canonical`
// si scrivono qui quando i dati arrivano. Una voce che non c'è diventa `noindex`. Un errore di rete non tocca niente.

/** Accorcia alla parola intera. */
export function breve(testo: string, massimo = 160): string {
  const t = testo.replace(/\s+/g, ' ').trim();
  if (t.length <= massimo) return t;
  const taglio = t.slice(0, massimo - 1);
  return taglio.slice(0, Math.max(taglio.lastIndexOf(' '), massimo / 2)).replace(/[\s,;:.]+$/, '') + '…';
}

function testa(selettore: string, tag: 'meta' | 'link', attributi: Record<string, string>): void {
  let el = document.head.querySelector(selettore);
  if (!el) el = document.head.appendChild(document.createElement(tag));
  for (const [nome, valore] of Object.entries(attributi)) el.setAttribute(nome, valore);
}

/** `percorso` è l'indirizzo della voce con il suo solo parametro, senza `da`, `aggiungi` e compagnia. */
export function presentaVoce(percorso: string, titolo: string, descrizione: string): void {
  const url = new URL(percorso, import.meta.env.SITE).href;
  const intero = `${titolo} · Limbas`;
  const d = breve(descrizione);
  document.title = intero;
  testa('meta[name="description"]', 'meta', { name: 'description', content: d });
  testa('link[rel="canonical"]', 'link', { rel: 'canonical', href: url });
  for (const [nome, valore] of [['og:title', intero], ['og:description', d], ['og:url', url]]) testa(`meta[property="${nome}"]`, 'meta', { property: nome, content: valore });
  for (const [nome, valore] of [['twitter:title', intero], ['twitter:description', d]]) testa(`meta[name="${nome}"]`, 'meta', { name: nome, content: valore });
}

export function nonIndicizzare(): void {
  testa('meta[name="robots"]', 'meta', { name: 'robots', content: 'noindex' });
}
