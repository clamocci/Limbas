// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;

namespace Limbas.Infrastructure.Auth;

/// <summary>
/// Le password sbagliate per account e per client, in memoria (il server è uno solo): al decimo errore nella finestra si ferma
/// quel client su quell'account, non l'account di tutti. Il conto sull'account, nel database, resta per i tentativi sparsi.
/// </summary>
public sealed class LoginThrottle(TimeProvider clock)
{
    public const int MaxPerClient = 10;
    private const int PruneAbove = 10_000;

    private sealed record Entry(int Count, DateTimeOffset Start, DateTimeOffset BlockedUntil);

    private readonly ConcurrentDictionary<(Guid User, string Client), Entry> _entries = new();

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

    public void Succeeded(Guid user, string client) => _entries.TryRemove((user, client), out _);

    /// <summary>La password è cambiata: si ricomincia da zero per tutti.</summary>
    public void Forget(Guid user)
    {
        foreach (var key in _entries.Keys)
            if (key.User == user) _entries.TryRemove(key, out _);
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, e) in _entries)
            if (e.BlockedUntil <= now && now - e.Start > AuthService.FailedLoginWindow) _entries.TryRemove(key, out _);
    }
}
