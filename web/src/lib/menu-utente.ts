// SPDX-License-Identifier: AGPL-3.0-or-later
// Il menu dell'utente nella testata (mockup approvato, schermate 5 e 13). Il disegno sta in layouts/Base.astro; qui il comportamento.
// Il comportamento della tendina sta in menu-tendina.ts (lo condivide «Contribuisci»); qui il pannello del telefono, «Esci» e gli attributi del bottone.
import { creaTendina } from './menu-tendina';
let fatto = false;

export function initUserMenu(pannello: HTMLElement | null): void {
  if (fatto) return;
  fatto = true;
  const box = document.getElementById('user-slot');
  const btn = document.getElementById('user-btn') as HTMLButtonElement | null;
  const menu = document.getElementById('user-menu');
  if (!box || !btn || !menu) return;
  creaTendina({
    box, btn, menu,
    attivo: () => !btn.hidden,
    clicTelefono: () => {
      if (!pannello) return false;
      pannello.hidden = false;
      document.getElementById('menu-tel')?.setAttribute('aria-expanded', 'true');
      document.getElementById('mp-utente')?.scrollIntoView({ block: 'nearest' });
      return true;
    },
  });

  // Sul telefono il bottone apre il pannello, non il menu: lo dice anche ai lettori di schermo.
  const mq = matchMedia('(max-width: 860px)');
  const sincronizza = () => {
    if (mq.matches && pannello) {
      btn.setAttribute('aria-haspopup', 'true');
      btn.setAttribute('aria-controls', 'menu-pannello');
      btn.setAttribute('aria-expanded', String(!pannello.hidden));
    } else {
      btn.setAttribute('aria-haspopup', 'menu');
      btn.setAttribute('aria-controls', 'user-menu');
      btn.setAttribute('aria-expanded', String(!menu.hidden));
    }
  };
  mq.addEventListener('change', sincronizza);
  if (pannello) new MutationObserver(sincronizza).observe(pannello, { attributes: true, attributeFilter: ['hidden'] });
  sincronizza();

  // «Esci»: dal menu e dal pannello del telefono.
  const esci = async () => { try { await fetch('/api/v1/auth/logout', { method: 'POST', credentials: 'same-origin' }); } catch { /* senza rete si esce lo stesso dalla pagina */ } try { localStorage.removeItem('limbas.testata'); } catch { /* niente memoria */ } location.href = '/'; };
  document.querySelectorAll('.mu-esci, .mp-esci').forEach((b) => b.addEventListener('click', esci));
}

/** «Contribuisci» nella barra del computer: stessa tendina del menu dell'utente (sul telefono le sue azioni stanno nel pannello). */
export function initContribuisci(): void {
  const box = document.getElementById('contrib-box');
  const btn = document.getElementById('contrib-btn');
  const menu = document.getElementById('contrib-menu');
  if (!box || !btn || !menu) return;
  creaTendina({ box, btn, menu });
}

/** «Cultura» nella barra del computer: la freccia accanto al link apre la tendina con le sezioni, come «Contribuisci». */
export function initCultura(): void {
  const box = document.getElementById('cu-box');
  const btn = document.getElementById('cu-btn');
  const menu = document.getElementById('cu-menu');
  if (!box || !btn || !menu) return;
  creaTendina({ box, btn, menu });
}

/** «Il progetto» nella barra del computer (Chi siamo, Contattaci): stessa tendina di «Contribuisci». */
export function initProgetto(): void {
  const box = document.getElementById('progetto-box');
  const btn = document.getElementById('progetto-btn');
  const menu = document.getElementById('progetto-menu');
  if (!box || !btn || !menu) return;
  creaTendina({ box, btn, menu });
}

/** Il pannello del telefono: «Cultura», «Contribuisci» e «Il progetto» sono fisarmoniche, una aperta alla volta. Alla riapertura del pannello si torna allo stato di partenza (aperto solo il gruppo che contiene la pagina). */
export function initPannelloGruppi(pannello: HTMLElement | null): void {
  if (!pannello) return;
  const gruppi = [...pannello.querySelectorAll<HTMLElement>('.mp-gr')];
  const partenza = new Map(gruppi.map((g) => [g, g.classList.contains('aperto')]));
  const imposta = (g: HTMLElement, aperto: boolean) => {
    g.classList.toggle('aperto', aperto);
    g.querySelector('.mp-gb')?.setAttribute('aria-expanded', String(aperto));
  };
  for (const g of gruppi) {
    const bottone = g.querySelector<HTMLButtonElement>('.mp-gb');
    bottone?.addEventListener('click', () => {
      const apri = !g.classList.contains('aperto');
      for (const altro of gruppi) imposta(altro, altro === g && apri);
    });
    g.addEventListener('keydown', (e) => {
      if (e.key !== 'Escape' || !g.classList.contains('aperto')) return;
      e.stopPropagation();
      imposta(g, false);
      bottone?.focus();
    });
  }
  new MutationObserver(() => {
    if (!pannello.hidden) for (const [g, aperto] of partenza) imposta(g, aperto);
  }).observe(pannello, { attributes: true, attributeFilter: ['hidden'] });
}
