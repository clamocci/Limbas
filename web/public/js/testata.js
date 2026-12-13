// SPDX-License-Identifier: AGPL-3.0-or-later
    (function () {
      const q = (id) => document.getElementById(id);
      function tondo(el, t) {
        el.className = 'utente-tondo' + (t.avatar ? ' con-img' : '');
        if (!t.avatar) { el.textContent = t.iniziale; return; }
        const img = document.createElement('img');
        img.alt = '';
        img.src = '/api/v1/avatars/' + t.avatar;
        img.addEventListener('error', () => { el.className = 'utente-tondo'; el.textContent = t.iniziale; });
        el.replaceChildren(img);
      }
      // t = { iniziale, nome, email?, admin, avatar, revisione, daFare? } oppure null (nessuno è entrato)
      window.limbasUtente = function (t) {
        q('user-entra').hidden = !!t;
        document.documentElement.classList.toggle('con-utente', !!t);
        document.querySelectorAll('[data-solo-anonimo]').forEach((e) => { e.hidden = !!t; });
        q('user-btn').hidden = !t;
        q('mp-utente').hidden = !t;
        if (!t) { q('user-menu').hidden = true; document.querySelectorAll('a[data-extra]').forEach((a) => a.remove()); return; }
        tondo(q('user-tondo'), t);
        tondo(q('mp-tondo'), t);
        for (const id of ['user-nome', 'mu-nome', 'mp-nome']) q(id).textContent = t.nome;
        if (t.email !== undefined) for (const id of ['mu-email', 'mp-email']) q(id).textContent = t.email;
        q('user-btn').setAttribute('aria-label', t.nome + ', il tuo spazio');
        q('mu-admin').hidden = q('mp-admin').hidden = !t.admin;
        // Il gruppo dell'utente nel pannello del telefono parte aperto solo sulle sue pagine, con la voce corrente segnata.
        const dove = location.pathname.endsWith('/') ? location.pathname : location.pathname + '/';
        const mio = ['/profilo/', '/amministrazione/', '/traduci/contributi/'].includes(dove);
        const gu = q('mp-utente');
        // Lo stato di partenza si imposta solo a pannello chiuso: un gruppo che la persona ha aperto non si richiude.
        // Il dato `data-apri` si scrive sempre (è ciò che il pannello legge alla prossima apertura); la grafica solo a pannello chiuso.
        const chiuso = q('menu-pannello').hidden;
        if (mio) document.querySelectorAll('#menu-pannello .mp-gr').forEach((g) => { g.dataset.apri = '0'; if (chiuso) { g.classList.remove('aperto'); g.querySelector('.mp-gb').setAttribute('aria-expanded', 'false'); } });
        gu.dataset.apri = mio ? '1' : '0';
        if (chiuso) { gu.classList.toggle('aperto', mio); q('mp-b-utente').setAttribute('aria-expanded', String(mio)); }
        for (const a of gu.querySelectorAll('a')) { if (a.getAttribute('href') === dove) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); }
        // '' = chi amministra senza essere curatore di una lingua: la scheda c'è lo stesso.
        const href = t.revisione ? '/revisione/?lingua=' + encodeURIComponent(t.revisione) : t.revisione === '' ? '/revisione/' : null;
        for (const a of document.querySelectorAll('a[data-extra]')) if (a.dataset.extra !== href) a.remove();
        if (href) {
          for (const box of [document.querySelector('.nav-voci'), q('pannello-voci')]) {
            if (box.querySelector('a[data-extra]')) continue;
            const a = document.createElement('a');
            a.textContent = 'Revisione';
            a.href = href;
            a.dataset.extra = href;
            if (box.classList.contains('nav-voci')) a.setAttribute('style', 'color:inherit; text-decoration:none; border-bottom:1.5px solid transparent; padding-bottom:4px;');
            const ultima = box.querySelector('#progetto-box, #mp-progetto');
            if (ultima) box.insertBefore(a, ultima); else box.append(a);
          }
        }
        // Il numero delle cose da fare; a zero non si scrive niente.
        for (const a of document.querySelectorAll('a[data-extra]')) {
          if (!(t.daFare > 0)) { a.textContent = 'Revisione'; a.removeAttribute('aria-label'); continue; }
          const n = document.createElement('b');
          n.className = 'da-fare';
          n.textContent = String(t.daFare);
          a.replaceChildren('Revisione ', n);
          a.setAttribute('aria-label', 'Revisione, ' + (t.daFare === 1 ? '1 cosa da fare' : t.daFare + ' cose da fare'));
        }
      };
      try {
        const t = JSON.parse(localStorage.getItem('limbas.testata'));
        if (t) window.limbasUtente(t);
      } catch { /* senza memoria del browser la testata si riempie dopo, come sempre */ }
    })();
