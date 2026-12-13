// SPDX-License-Identifier: AGPL-3.0-or-later
// Chi vede «Togli» sulle pagine pubbliche. È solo per non mostrare un tasto inutile: decide sempre il server.
type Chi = { profileComplete: boolean; isAdmin: boolean; curatorLanguages: string[] } | null | undefined;

/** L'amministratore sempre; il curatore se tutte le lingue del contenuto sono sue (senza forme, basta essere curatore). */
export function puoTogliere(me: Chi, lingue: string[]): boolean {
  if (!me?.profileComplete) return false;
  return !!me.isAdmin || (me.curatorLanguages.length > 0 && lingue.every((l) => me.curatorLanguages.includes(l)));
}
