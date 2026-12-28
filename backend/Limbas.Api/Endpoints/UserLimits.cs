// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Threading.RateLimiting;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;

namespace Limbas.Api.Endpoints;

/// <summary>
/// I limiti per persona che non si leggono dal database: quante cose si possono togliere in un'ora (`RateLimits:RemovalsPerHour`),
/// quante volte si può riscrivere un contributo di Cultura (`RateLimits:CultureEditPerHour`), e la fila che fa passare gli invii
/// della stessa persona uno alla volta, perché i tetti «contati e poi scritti» reggano anche agli invii insieme (il server è uno solo).
/// </summary>
public sealed class UserLimits(IConfiguration config) : IDisposable
{
    private const int MaxWaiting = 20;
    private readonly PartitionedRateLimiter<Guid> _removals = Hourly(config, "RateLimits:RemovalsPerHour", 30);
    private readonly PartitionedRateLimiter<Guid> _cultureEdits = Hourly(config, "RateLimits:CultureEditPerHour", 30);
    private readonly PartitionedRateLimiter<Guid> _turn = PartitionedRateLimiter.Create<Guid, Guid>(user =>
        RateLimitPartition.GetConcurrencyLimiter(user, _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = 1, QueueLimit = MaxWaiting, QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        }));

    private static PartitionedRateLimiter<Guid> Hourly(IConfiguration config, string key, int fallback) =>
        PartitionedRateLimiter.Create<Guid, Guid>(user => RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = config.GetValue(key, fallback),
            Window = TimeSpan.FromHours(1),
        }));

    public bool TryRemoval(Guid user) { using var lease = _removals.AttemptAcquire(user); return lease.IsAcquired; }
    public bool TryCultureEdit(Guid user) { using var lease = _cultureEdits.AttemptAcquire(user); return lease.IsAcquired; }
    public ValueTask<RateLimitLease> TurnAsync(Guid user, CancellationToken ct) => _turn.AcquireAsync(user, 1, ct);

    public void Dispose()
    {
        _removals.Dispose();
        _cultureEdits.Dispose();
        _turn.Dispose();
    }
}

public static class UserLimitFilters
{
    /// <summary>Gli invii di una persona passano uno alla volta.</summary>
    public static RouteHandlerBuilder OnePerUser(this RouteHandlerBuilder builder) => builder.ForUser(async (user, limits, context, next) =>
    {
        using var turn = await limits.TurnAsync(user.Id, context.HttpContext.RequestAborted);
        return turn.IsAcquired ? await next(context) : TooMany();
    });

    /// <summary>Il tetto orario di ciò che si toglie; chi amministra non ha tetto.</summary>
    public static RouteHandlerBuilder LimitRemovals(this RouteHandlerBuilder builder) => builder.ForUser(async (user, limits, context, next) =>
        user.IsAdmin || limits.TryRemoval(user.Id) ? await next(context) : TooMany());

    public static RouteHandlerBuilder LimitCultureEdits(this RouteHandlerBuilder builder) => builder.ForUser(async (user, limits, context, next) =>
        limits.TryCultureEdit(user.Id) ? await next(context) : TooMany());

    private static IResult TooMany() => Results.Json(new { error = "too_many_requests" }, statusCode: 429);

    // Senza sessione passa: a rispondere 401 è la rotta.
    private static RouteHandlerBuilder ForUser(this RouteHandlerBuilder builder,
        Func<User, UserLimits, EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> apply) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var services = context.HttpContext.RequestServices;
            var user = await SessionCookie.UserAsync(context.HttpContext, services.GetRequiredService<AuthService>());
            return user is null ? await next(context) : await apply(user, services.GetRequiredService<UserLimits>(), context, next);
        });
}
