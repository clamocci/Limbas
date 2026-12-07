// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Limbas.Infrastructure.Auth;

/// <summary>Toglie ciò che non serve più: sessioni, link e accessi esterni scaduti (le righe di external_logins degli utenti cancellati se ne vanno a cascata), indirizzi mai confermati (privacy, §4).</summary>
public static class Cleanup
{
    public static async Task RunOnceAsync(LimbasDb db, DateTimeOffset now, CancellationToken ct)
    {
        await db.Sessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(ct);
        await db.LoginTokens.Where(t => t.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        await db.ExternalLoginStates.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(ct);
        // Chi ha chiesto un link e non l'ha mai usato: dopo 24 ore l'indirizzo sparisce.
        await db.Users.Where(u => !u.IsAdmin && u.EmailConfirmedAt == null && u.CreatedAt < now.AddHours(-24)
                && !db.Proposals.Any(p => p.AuthorId == u.Id)
                && !db.Curators.Any(c => c.UserId == u.Id))
            .ExecuteDeleteAsync(ct);
    }
}

public class CleanupService(IServiceScopeFactory scopes, TimeProvider clock, ILogger<CleanupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await Cleanup.RunOnceAsync(scope.ServiceProvider.GetRequiredService<LimbasDb>(), clock.GetUtcNow(), stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError("Pulizia non riuscita: {Tipo}", e.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
