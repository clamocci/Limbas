// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Api.Endpoints;

/// <summary>
/// Prenotazione leggera delle parole proposte da `next`: quando una parola va a una persona resta sua per cinque minuti
/// (progetto, lingua, parola) e non va a un'altra nella stessa lingua. Sta in memoria (un solo server); riavviando si perde, ed è solo una cortesia.
/// </summary>
public sealed class UnitReservations(TimeProvider clock)
{
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly Dictionary<(Guid Unit, string Language), (Guid User, Guid Project, DateTimeOffset Until)> _held = [];

    /// <summary>
    /// Sceglie fra le parole proponibili, già in ordine di preferenza: quella già prenotata a questa persona, altrimenti la prima non prenotata da altri,
    /// altrimenti (meglio una doppia che nessuna) la prima. La parola scelta si prenota per la persona, e la sua prenotazione precedente in quel progetto e lingua cade.
    /// </summary>
    public Guid? Claim(IReadOnlyList<Guid> ordered, Guid project, string language, Guid user)
    {
        if (ordered.Count == 0) return null;
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            foreach (var key in _held.Where(x => x.Value.Until <= now).Select(x => x.Key).ToList()) _held.Remove(key);
            var chosen = ordered.FirstOrDefault(u => _held.TryGetValue((u, language), out var h) && h.User == user);
            if (chosen == Guid.Empty) chosen = ordered.FirstOrDefault(u => !_held.ContainsKey((u, language)));
            if (chosen == Guid.Empty) chosen = ordered[0];
            foreach (var key in _held.Where(x => x.Key.Language == language && x.Value.User == user && x.Value.Project == project).Select(x => x.Key).ToList()) _held.Remove(key);
            _held[(chosen, language)] = (user, project, now + Duration);
            return chosen;
        }
    }

    /// <summary>Proposta, saltata o sostenuta: la parola torna libera per gli altri (solo se era prenotata a questa persona).</summary>
    public void Release(Guid unit, string language, Guid user)
    {
        lock (_gate)
            if (_held.TryGetValue((unit, language), out var h) && h.User == user) _held.Remove((unit, language));
    }
}
