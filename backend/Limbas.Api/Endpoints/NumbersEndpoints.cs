// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Numbers;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// I «Numeri» (README «Numeri», fase 0 e §9): solo aggregati di dati che Limbas ha già, nessun tracciamento. Le rotte `/v1/admin/…` sono per chi amministra;
/// `/v1/review/me/numbers` è per ciascun curatore e mostra solo i suoi numeri. Mai l'email di nessuno, mai un nome nelle risposte per i curatori.
/// </summary>
public static class NumbersEndpoints
{
    public static void MapNumbers(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/admin/metrics", async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var (period, bad) = NumbersPeriod.Parse(from, to, clock);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            return NoStore(ctx, await MetricsReport.BuildAsync(db, period, clock, ct, ReviewerStatsEnabled(config)));
        });

        app.MapGet("/v1/admin/reviewers", async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            if (!ReviewerStatsEnabled(config)) return NotEnabled();
            var (period, bad) = NumbersPeriod.Parse(from, to, clock, perPerson: true);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            return NoStore(ctx, await ReviewerReport.BuildListAsync(db, period, clock, ct));
        });

        app.MapGet("/v1/admin/reviewers/{userId:guid}", async (Guid userId, string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            if (!ReviewerStatsEnabled(config)) return NotEnabled();
            var (period, bad) = NumbersPeriod.Parse(from, to, clock, perPerson: true);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            var detail = await ReviewerReport.BuildDetailAsync(db, userId, period, clock, ct);
            return detail is null ? Results.NotFound(new { error = "not_found" }) : NoStore(ctx, detail);
        });

        // I propri numeri: solo chi è curatore, e solo i suoi. Chi amministra non è per questo curatore: i suoi li vede se decide.
        app.MapGet("/v1/review/me/numbers", async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            if (!ReviewerStatsEnabled(config)) return NotEnabled();
            if (!await db.Curators.AnyAsync(c => c.UserId == user.Id, ct)) return Results.Json(new { error = "not_a_curator" }, statusCode: 403);
            var (period, bad) = NumbersPeriod.Parse(from, to, clock, perPerson: true);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            return NoStore(ctx, await ReviewerReport.BuildMeAsync(db, user.Id, period, clock, ct));
        });
    }

    /// <summary>
    /// L'interruttore dei numeri per persona (`Numbers:ReviewerStatsEnabled`, spento di default): si accende solo dopo aver avvisato i curatori (README «Numeri» §9.5-9.6).
    /// `/admin/metrics` non mostra nomi e resta sempre acceso.
    /// </summary>
    internal static bool ReviewerStatsEnabled(IConfiguration config) => config.GetValue("Numbers:ReviewerStatsEnabled", false);

    private static IResult NotEnabled() => Results.Json(new { error = "not_enabled" }, statusCode: 404);

    /// <summary>Numeri di persone e conteggi dello staff: mai in una cache condivisa.</summary>
    private static IResult NoStore<T>(HttpContext ctx, T body)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Ok(body);
    }
}
