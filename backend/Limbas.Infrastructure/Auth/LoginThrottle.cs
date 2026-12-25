// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;

namespace Limbas.Infrastructure.Auth;

/// <summary>
/// Le password sbagliate per account e per client, in memoria (il server è uno solo): al decimo errore nella finestra si ferma
/// quel client su quell'account, non l'account di tutti. Il conto sull'account, nel database, resta per i tentativi sparsi.
/// Si ricorda anche da quali client l'accesso è riuscito (per <see cref="KnownLifetime"/>, fino al riavvio): a loro il blocco dell'account
/// non si applica, così chi sbaglia apposta da fuori non tiene fuori il proprietario. La soglia per client vale comunque.
/// </summary>
public sealed class LoginThrottle(TimeProvider clock)
{
    public const int MaxPerClient = 10;
    private const int PruneAbove = 10_000;

    private sealed record Entry(int Count, DateTimeOffset Start, DateTimeOffset BlockedUntil);

    public static readonly TimeSpan KnownLifetime = TimeSpan.FromDays(30);

    private readonly ConcurrentDictionary<(Guid User, string Client), Entry> _entries = new();
    private readonly ConcurrentDictionary<(Guid User, string Client), DateTimeOffset> _known = new();

    /// <summary>Da questo client l'accesso a questo account è riuscito di recente.</summary>
    public bool IsKnown(Guid user, string client) => _known.TryGetValue((user, client), out var until) && until > clock.GetUtcNow();

    public bool IsBlocked(Guid user, string client) => _entries.TryGetValue((user, client), out var e) && e.BlockedUntil > clock.GetUtcNow();

    public void Failed(Guid user, string client)
    {
        var now = clock.GetUtcNow();
        if (_entries.Count > PruneAbove) Prune(now);
        _entries.AddOrUpdate((user, client), _ => new Entry(1, now, default), (_, e) =>
        {
            var fresh = now - e.Start > AuthService.FailedLoginWindow;
            var count = fresh ? 1 : e.Count + 1;
            return new Entry(count, fresh ? now : e.Start, count >= MaxPerClient ? now + AuthService.LockDuration : e.BlockedUntil);
        });
    }

    public void Succeeded(Guid user, string client)
    {
        _entries.TryRemove((user, client), out _);
        if (client == "?") return;      // senza indirizzo non c'è un client da riconoscere
        var now = clock.GetUtcNow();
        if (_known.Count > PruneAbove)
            foreach (var (key, until) in _known)
                if (until <= now) _known.TryRemove(key, out _);
        _known[(user, client)] = now + KnownLifetime;
    }

    /// <summary>La password è cambiata o l'account se ne va: si ricomincia da zero per tutti, client riconosciuti compresi.</summary>
    public void Forget(Guid user)
    {
        foreach (var key in _entries.Keys)
            if (key.User == user) _entries.TryRemove(key, out _);
        foreach (var key in _known.Keys)
            if (key.User == user) _known.TryRemove(key, out _);
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, e) in _entries)
            if (e.BlockedUntil <= now && now - e.Start > AuthService.FailedLoginWindow) _entries.TryRemove(key, out _);
    }
}
