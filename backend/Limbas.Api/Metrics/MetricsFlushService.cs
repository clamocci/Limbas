// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Persistence;

namespace Limbas.Api.Metrics;

/// <summary>Ogni `Metrics:FlushSeconds` secondi, e allo spegnimento, scrive i conteggi nel database.</summary>
public sealed class MetricsFlushService(IServiceScopeFactory scopes, MetricsRecorder metrics, MetricsOptions options, ILogger<MetricsFlushService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.FlushSeconds));
        while (await timer.WaitForNextTickAsync(stop)) await FlushAsync(stop);
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await FlushAsync(limit.Token);
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await metrics.FlushAsync(scope.ServiceProvider.GetRequiredService<LimbasDb>(), ct);
        }
        // Mai il messaggio: può contenere i valori scritti (testi cercati).
        catch (Exception e) { log.LogError("Scrittura delle statistiche non riuscita: {Tipo}", e.GetType().Name); }
    }
}
