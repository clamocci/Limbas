// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Threading.Channels;
using Limbas.Infrastructure.Auth;

namespace Limbas.Api;

/// <summary>
/// «Password dimenticata» si lavora dopo la risposta: cercare l'account e mandare la posta non cambiano il tempo di chi chiede.
/// La fila è in memoria e limitata: se è piena, o il server si ferma, la richiesta si rifà dal sito.
/// </summary>
public sealed class PasswordResetQueue(IServiceScopeFactory scopes, MailBudget budget, ILogger<PasswordResetQueue> log) : BackgroundService
{
    private const int Capacity = 500;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(Capacity) { SingleReader = true });
    private int _pending;

    public void Enqueue(string normalizedEmail)
    {
        Interlocked.Increment(ref _pending);
        if (_queue.Writer.TryWrite(normalizedEmail)) return;
        Interlocked.Decrement(ref _pending);
        log.LogWarning("Fila delle nuove password piena: richiesta scartata.");
    }

    /// <summary>Attende che la fila sia vuota e l'ultima richiesta finita.</summary>
    public async Task WhenIdleAsync(CancellationToken ct = default)
    {
        while (Volatile.Read(ref _pending) > 0) await Task.Delay(10, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AuthService>().ForgotPasswordAsync(email, MayMail, budget.ReturnReset, stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Senza il messaggio dell'eccezione: può contenere l'indirizzo.
                log.LogError("Nuova password non lavorata: {Tipo}", e.GetType().Name);
            }
            finally { Interlocked.Decrement(ref _pending); }
        }
    }

    private bool MayMail()
    {
        if (budget.TryReset()) return true;
        log.LogWarning("Tetto orario della posta per le nuove password esaurito.");
        return false;
    }
}
