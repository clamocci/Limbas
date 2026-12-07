// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Threading.RateLimiting;

namespace Limbas.Api.Endpoints;

/// <summary>Quanti invii di una voce può tentare una persona in un'ora (`RateLimits:VoicePostPerHour`), riusciti o no.</summary>
public sealed class VoiceUploadLimit(IConfiguration config) : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(user =>
        RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = config.GetValue("RateLimits:VoicePostPerHour", 60),
            Window = TimeSpan.FromHours(1),
        }));

    public bool Try(Guid user)
    {
        using var lease = _limiter.AttemptAcquire(user);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
