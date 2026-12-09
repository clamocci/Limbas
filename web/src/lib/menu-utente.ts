// SPDX-License-Identifier: AGPL-3.0-or-later
// Il menu dell'utente nella testata (mockup approvato, schermate 5 e 13). Il disegno sta in layouts/Base.astro; qui il comportamento.
// Sul computer si apre al passaggio del mouse, al clic e da tastiera (modello «menu button»); sul telefono il bottone apre il pannello.
const telefono = () => matchMedia('(max-width: 860px)').matches;
let fatto = false;

export function initUserMenu(pannello: HTMLElement | null): void {
  if (fatto) return;
  fatto = true;
  const box = document.getElementById('user-slot');
  const btn = document.getElementById('user-btn') as HTMLButtonElement | null;
  const menu = document.getElementById('user-menu');
  if (!box || !btn || !menu) return;
  const voci = () => [...menu.querySelectorAll<HTMLElement>('[role=menuitem]')].filter((v) => !v.hidden);
  let timer: number | undefined;
  let daClic = false;

  const apri = (fuoco?: number) => {
    clearTimeout(timer);
    menu.hidden = false;
    btn.setAttribute('aria-expanded', 'true');
    if (fuoco !== undefined) { const v = voci(); v[(fuoco + v.length) % v.length].focus(); }
  };
  const chiudi = (torna = false) => {
    clearTimeout(timer);
    menu.hidden = true;
    btn.setAttribute('aria-expanded', 'false');
    daClic = false;
    if (torna) btn.focus();
  };

  // Mouse: si apre al passaggio, si chiude poco dopo che il mouse se ne va (così si arriva al menu senza perderlo).
  box.addEventListener('mouseenter', () => { if (!telefono() && !btn.hidden) apri(); });
  box.addEventListener('mouseleave', () => {
    if (telefono()) return;
    timer = window.setTimeout(() => { if (!box.contains(document.activeElement)) chiudi(); }, 250);
  });
  // Clic o tocco: sul computer apre il menu (lo chiude se era già aperto da un clic); sul telefono apre il pannello.
  btn.addEventListener('click', (ev) => {
    if (telefono()) {
      if (pannello) {
        pannello.hidden = false;
        document.getElementById('menu-tel')?.setAttribute('aria-expanded', 'true');
        document.getElementById('mp-utente')?.scrollIntoView({ block: 'nearest' });
      }
      return;
    }
    if (ev.detail === 0) return;                  // Invio e spazio li gestisce keydown
    if (daClic) chiudi(); else { daClic = true; apri(); }
  });
  btn.addEventListener('keydown', (ev) => {
    if (telefono()) return;
    if (ev.key === 'Enter' || ev.key === ' ' || ev.key === 'ArrowDown') { ev.preventDefault(); apri(0); }
    else if (ev.key === 'ArrowUp') { ev.preventDefault(); apri(-1); }
    else if (ev.key === 'Escape') chiudi();
  });
  menu.addEventListener('keydown', (ev) => {
    const i = voci().indexOf(document.activeElement as HTMLElement);
    if (ev.key === 'ArrowDown') { ev.preventDefault(); apri(i + 1); }
    else if (ev.key === 'ArrowUp') { ev.preventDefault(); apri(i - 1); }
    else if (ev.key === 'Home') { ev.preventDefault(); apri(0); }
    else if (ev.key === 'End') { ev.preventDefault(); apri(-1); }
    else if (ev.key === 'Escape') { ev.preventDefault(); chiudi(true); }
    // Con Tab il fuoco esce dal menu: ci pensa focusout (WebKit riporta prima il fuoco altrove).
  });
  // Esc chiude il menu aperto anche se il fuoco è altrove (il mouse l'ha aperto, la tastiera no).
  document.addEventListener('keydown', (ev) => {
    if (ev.key === 'Escape' && !menu.hidden) chiudi(box.contains(document.activeElement));
  });
  document.addEventListener('click', (ev) => { if (!box.contains(ev.target as Node)) chiudi(); });
  box.addEventListener('focusout', (ev) => {
    if (box.contains(ev.relatedTarget as Node)) return;
    setTimeout(() => { if (!box.contains(document.activeElement) && !box.matches(':hover')) chiudi(); }, 0);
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
  const esci = async () => { try { await fetch('/api/v1/auth/logout', { method: 'POST', credentials: 'same-origin' }); } catch { /* senza rete si esce lo stesso dalla pagina */ } try { localStorage.removeItem('limbas.testata'); } catch { /* niente memoria */ } location.href = '/traduci/'; };
  document.querySelectorAll('.mu-esci, .mp-esci').forEach((b) => b.addEventListener('click', esci));
}
