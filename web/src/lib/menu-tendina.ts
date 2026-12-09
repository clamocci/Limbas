// SPDX-License-Identifier: AGPL-3.0-or-later
// Il comportamento dei menu a tendina della testata (modello «menu button»): si apre al passaggio del mouse, al clic e da tastiera,
// si chiude con Esc, con un clic fuori o quando il fuoco esce. Lo usano il menu dell'utente e «Contribuisci»; il disegno sta in layouts/Base.astro.
export const telefono = () => matchMedia('(max-width: 860px)').matches;

type Opzioni = {
  box: HTMLElement; btn: HTMLElement; menu: HTMLElement;
  /** Sul telefono il bottone fa altro (apre il pannello): se risponde true il clic è già gestito. */
  clicTelefono?: () => boolean;
  /** Il bottone può non esserci (utente non entrato): allora il menu non si apre. */
  attivo?: () => boolean;
};

export function creaTendina({ box, btn, menu, clicTelefono, attivo = () => true }: Opzioni) {
  const voci = () => [...menu.querySelectorAll<HTMLElement>('[role=menuitem]')].filter((v) => !v.hidden);
  let timer: number | undefined;
  let daClic = false;

  const apri = (fuoco?: number) => {
    clearTimeout(timer);
    menu.hidden = false;
    box.classList.add('aperto');
    btn.setAttribute('aria-expanded', 'true');
    if (fuoco !== undefined) { const v = voci(); v[(fuoco + v.length) % v.length].focus(); }
  };
  const chiudi = (torna = false) => {
    clearTimeout(timer);
    menu.hidden = true;
    box.classList.remove('aperto');
    btn.setAttribute('aria-expanded', 'false');
    daClic = false;
    if (torna) btn.focus();
  };

  // Mouse: si apre al passaggio, si chiude poco dopo che il mouse se ne va (così si arriva al menu senza perderlo).
  box.addEventListener('mouseenter', () => { if (!telefono() && attivo()) apri(); });
  box.addEventListener('mouseleave', () => {
    if (telefono()) return;
    timer = window.setTimeout(() => { if (!box.contains(document.activeElement)) chiudi(); }, 250);
  });
  // Clic o tocco: sul computer apre il menu (lo chiude se era già aperto da un clic).
  btn.addEventListener('click', (ev) => {
    if (telefono()) { clicTelefono?.(); return; }
    if ((ev as MouseEvent).detail === 0) return;      // Invio e spazio li gestisce keydown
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
  return { apri, chiudi };
}
