// SPDX-License-Identifier: AGPL-3.0-or-later
    if (document.documentElement.classList.contains('lettura')) {
      const fascia = document.createElement('div');
      fascia.className = 'fascia-lettura';
      fascia.setAttribute('role', 'status');
      fascia.textContent = 'Stai guardando Limbas in sola lettura: non si può proporre né entrare con un account.';
      document.body.prepend(fascia);
    }
