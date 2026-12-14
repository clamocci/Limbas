// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;

namespace Limbas.Api.Metrics;

/// <summary>La rotta è un invio di contributi: si conta per tipo, riuscito o con il codice HTTP.</summary>
public sealed record CountsSubmission(string Type);

/// <summary>Le misure tecniche (modello della rotta, classe di stato e di durata: mai i valori veri) e gli invii.</summary>
public sealed class MetricsMiddleware(RequestDelegate next, MetricsRecorder metrics)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var started = Stopwatch.GetTimestamp();
        var done = false;
        try { await next(ctx); done = true; }
        finally { Record(ctx, done ? ctx.Response.StatusCode : 500, Stopwatch.GetElapsedTime(started)); }
    }

    private void Record(HttpContext ctx, int status, TimeSpan took)
    {
        if (ctx.GetEndpoint() is not RouteEndpoint endpoint) return;
        var route = "/" + endpoint.RoutePattern.RawText?.TrimStart('/');
        if (!route.StartsWith("/v1/", StringComparison.Ordinal) || route == Endpoints.MetricsEndpoints.SignalRoute) return;
        var kind = status == 429 ? "429" : $"{status / 100}xx";
        var time = took.TotalMilliseconds switch { < 100 => "lt100ms", < 300 => "lt300ms", < 1000 => "lt1s", _ => "ge1s" };
        metrics.Count("api", route, $"{kind}/{time}");
        if (endpoint.Metadata.GetMetadata<CountsSubmission>() is { } submission)
            metrics.Count("invio", submission.Type, status is >= 200 and < 300 ? "ok" : status.ToString());
    }
}

public static class SubmissionExtensions
{
    public static TBuilder CountSubmission<TBuilder>(this TBuilder builder, string type) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new CountsSubmission(type));
}
