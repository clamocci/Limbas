// SPDX-License-Identifier: AGPL-3.0-or-later
// Ciò che il sito ricorda nel browser (testata, bozze di Cultura, contatori di «Oggi») sta tutto sotto «limbas.».
// All'uscita e alla cancellazione dell'account si toglie tutto: su un computer condiviso non deve restare niente di una persona.

/** Toglie da localStorage ogni chiave `limbas.*`. Senza memoria disponibile non fa niente. */
export function dimenticaTutto(): void {
  try {
    for (const k of Object.keys(localStorage)) if (k.startsWith('limbas.')) localStorage.removeItem(k);
  } catch { /* niente memoria */ }
}
