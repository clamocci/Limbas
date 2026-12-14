// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Limbas.Api.Metrics;
using Limbas.Api.Numbers;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le statistiche di visite e ricerche (docs delle metriche, contratto fasi 1-2): il segnale anonimo del sito e le letture per chi amministra.
/// </summary>
public static class MetricsEndpoints
{
    public const string Policy = "metrics";
    public const string SignalRoute = "/v1/m";
    private static readonly string[] SearchPlaces = ["home", "archivio"];
    private static readonly string[] FilterPlaces = ["atlante", "archivio", "frasi", "cultura"];

    public static void MapMetrics(this IEndpointRouteBuilder app)
    {
        // È una GET perché il ruolo «lettura» del gate ferma tutto il resto. Risponde sempre 204, qualunque cosa arrivi.
        app.MapGet(SignalRoute, async (HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, MetricsRecorder metrics, MetricsOptions options,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            try
            {
                if (options.Enabled && !MetricsRecorder.IsRobot(ctx)) await Signal(ctx, db, cache, config, metrics, options, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logs.CreateLogger(nameof(MetricsEndpoints)).LogWarning("Segnale non contato: {Tipo}", e.GetType().Name);
            }
            return Results.NoContent();
        }).RequireRateLimiting(Policy);

        Read(app, "visits", (ctx, db, _, _, period, head, ct) => TrafficReport.VisitsAsync(db, period, head, Rome.Today(ctx.RequestServices.GetRequiredService<TimeProvider>()), ct));
        Read(app, "searches", (ctx, db, cache, config, period, head, ct) =>
            TrafficReport.SearchesAsync(db, cache, config, period, head, ctx.RequestServices.GetRequiredService<MetricsOptions>().SearchMinVisitors, ct));
        Read(app, "consultation", (_, db, cache, config, period, head, ct) => TrafficReport.ConsultationAsync(db, cache, config, period, head, ct));
        Read(app, "contributions", (_, db, _, _, period, head, ct) => TrafficReport.ContributionsAsync(db, period, head, ct));
        Read(app, "technical", (_, db, _, _, period, head, ct) => TrafficReport.TechnicalAsync(db, period, head, ct));

        // Cosa cresce nell'archivio: viene dal database, non dalle visite, quindi non dipende dall'interruttore del conteggio.
        app.MapGet("/v1/admin/metrics/archive", async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var (period, bad) = NumbersPeriod.Parse(from, to, clock);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await ArchiveReport.BuildAsync(db, period, ct));
        });

        app.MapGet("/v1/admin/metrics.csv", async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var (period, bad) = NumbersPeriod.Parse(from, to, clock);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            ctx.Response.Headers.CacheControl = "no-store";
            var csv = await TrafficReport.CsvAsync(db, period, ct);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8",
                $"limbas-numeri-{PeriodDto.Day(period.From)}-{PeriodDto.Day(period.To)}.csv");
        });
    }

    private static void Read<T>(IEndpointRouteBuilder app, string name,
        Func<HttpContext, LimbasDb, IMemoryCache, IConfiguration, NumbersPeriod, TrafficReport.Head, CancellationToken, Task<T>> build) =>
        app.MapGet("/v1/admin/metrics/" + name, async (string? from, string? to, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            IMemoryCache cache, IConfiguration config, MetricsOptions options, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var (period, bad) = NumbersPeriod.Parse(from, to, clock);
            if (period is null) return Results.Json(new { error = bad }, statusCode: 400);
            ctx.Response.Headers.CacheControl = "no-store";
            var head = await TrafficReport.HeadAsync(db, period, options.Enabled, ct);
            return Results.Ok(await build(ctx, db, cache, config, period, head, ct));
        });

    private static async Task Signal(HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, MetricsRecorder metrics, MetricsOptions options, CancellationToken ct)
    {
        var q = ctx.Request.Query;
        string P(string name) => q[name].ToString();
        switch (P("e"))
        {
            case "visita": Visit(ctx, metrics, options, P("p"), P("r"), P("da")); break;
            case "ricerca":
                var text = P("q").Trim();
                if (text.Length > MetricsClassifier.TermMax) text = text[..MetricsClassifier.TermMax];
                var dove = P("dove");
                if (!SearchPlaces.Contains(dove) || text.Length < MetricsClassifier.TermMin) break;
                var (found, matched) = await PublicEndpoints.Classify(db, cache, config, PublicEndpoints.Fold(text), ct);
                metrics.Count("ricerca", dove, found ? "trovato" : "vuota");
                if (MetricsClassifier.CleanTerm(text) is { } term) metrics.Term(ctx, term, found, matched, dove == "home");
                break;
            case "filtro":
                var (where, kind, value) = (P("dove"), P("tipo"), P("v"));
                var ok = kind switch
                {
                    "lingua" => MetricsClassifier.Languages.Contains(value) ? value : null,
                    "comune" => Comuni.Find(value)?.Name,
                    "categoria" => MetricsClassifier.Categories.Contains(value) ? value : null,
                    "sezione" => CultureSections.All.Contains(value) ? value : null,
                    _ => null,
                };
                if (ok is not null && FilterPlaces.Contains(where)) metrics.Count("filtro_" + kind, ok, where);
                break;
            case "modulo_aperto":
                if (MetricsClassifier.Forms.Contains(P("tipo"))) metrics.Count("modulo_aperto", P("tipo"));
                break;
            case "condividi":
                if (P("tipo") is "immagine" or "link") metrics.Count("condividi", P("tipo"));
                break;
        }
    }

    private static void Visit(HttpContext ctx, MetricsRecorder metrics, MetricsOptions options, string page, string referrer, string campaign)
    {
        if (!MetricsClassifier.Pages.Contains(page)) page = MetricsClassifier.Other;
        var agent = ctx.Request.Headers.UserAgent.ToString();
        metrics.Count("visita", page);
        if (MetricsClassifier.IsCampaign(campaign))
        {
            metrics.Count("provenienza", "campagna");
            metrics.Count("campagna", options.Campaigns.Contains(campaign) ? campaign : "altra");
        }
        // Del sito di provenienza resta solo la categoria: il nome non si salva.
        else if (MetricsClassifier.Source(referrer) is { } source) metrics.Count("provenienza", source);
        metrics.Count("dispositivo", MetricsClassifier.Device(agent));
        metrics.Count("lingua_browser", MetricsClassifier.BrowserLanguage(ctx.Request.Headers.AcceptLanguage.ToString()));
        metrics.Visitor(ctx);
    }
}
