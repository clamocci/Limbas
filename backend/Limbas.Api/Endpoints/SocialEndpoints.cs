// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Auth;

namespace Limbas.Api.Endpoints;

/// <summary>Accesso con Google e Apple (authorization code lato server). Dal browser l'API sta sotto /api: Caddy lo toglie.</summary>
public static class SocialEndpoints
{
    /// <summary>Solo l'avvio ha un limite (per IP, a parte da quello del link via email): i callback li chiama il provider, e lo state li protegge già.</summary>
    public const string StartPolicy = "social-start";

    private static string CookieName(string provider) => "limbas_oidc_" + provider;

    public static void MapSocial(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/auth/providers", (SocialConfig social) =>
            Results.Ok(new { providers = SocialConfig.Names.Where(social.Providers.ContainsKey).ToArray() }));

        app.MapGet("/v1/auth/{provider}/start", async (string provider, string? next, HttpContext ctx, SocialConfig social, SocialLoginService svc, IConfiguration config, CancellationToken ct) =>
        {
            if (!social.Providers.TryGetValue(provider, out var p)) return Results.NotFound();
            SocialStart start;
            try { start = await svc.StartAsync(p, next, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested)       // compreso il timeout di HttpClient
            {
                ctx.RequestServices.GetRequiredService<ILogger<SocialLoginService>>().LogWarning("Avvio accesso {Provider} non riuscito: {Tipo}", provider, e.GetType().Name);
                return Redirect(config, "/entra/?errore=non_riuscito");
            }
            ctx.Response.Cookies.Append(CookieName(provider), start.Binding, CookieFor(ctx, p, SocialLoginService.FlowLifetime));
            return Results.Redirect(start.Url);
        }).RequireRateLimiting(StartPolicy);

        app.MapGet("/v1/auth/{provider}/callback", async (string provider, HttpContext ctx, SocialConfig social, SocialLoginService svc, IConfiguration config, CancellationToken ct) =>
        {
            if (provider != "google" || !social.Providers.TryGetValue(provider, out var p)) return Results.NotFound();
            var q = ctx.Request.Query;
            return await Finish(ctx, svc, config, p, q["state"], q["code"], q["error"], ct);
        });

        // Il form_post di Apple è un POST fra siti: l'Origin non c'è (esente nel middleware), la difesa è lo state legato al cookie.
        app.MapPost("/v1/auth/{provider}/callback", async (string provider, HttpContext ctx, SocialConfig social, SocialLoginService svc, IConfiguration config, CancellationToken ct) =>
        {
            if (provider != "apple" || !social.Providers.TryGetValue(provider, out var p)) return Results.NotFound();
            if (!ctx.Request.HasFormContentType) return Redirect(config, "/entra/?errore=non_riuscito");
            var f = await ctx.Request.ReadFormAsync(ct);
            return await Finish(ctx, svc, config, p, f["state"], f["code"], f["error"], ct);
        });
    }

    private static async Task<IResult> Finish(HttpContext ctx, SocialLoginService svc, IConfiguration config, SocialProvider p,
        string? state, string? code, string? error, CancellationToken ct)
    {
        var binding = ctx.Request.Cookies[CookieName(p.Name)];
        ctx.Response.Cookies.Delete(CookieName(p.Name), CookieFor(ctx, p, null));
        var outcome = await svc.CompleteAsync(p, state, binding, code, error, ct);
        if (outcome.Session is null)
        {
            var next = outcome.Next is null ? "" : "&next=" + Uri.EscapeDataString(outcome.Next);
            return Redirect(config, $"/entra/?errore={outcome.Error}{next}");
        }
        SessionCookie.Set(ctx, outcome.Session);
        // Profilo da completare (soprannome e consenso): lo fa la pagina /entra/, che lo capisce da /v1/me.
        return Redirect(config, outcome.ProfileComplete ? outcome.Next! : "/entra/?next=" + Uri.EscapeDataString(outcome.Next!));
    }

    private static CookieOptions CookieFor(HttpContext ctx, SocialProvider p, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        // Il callback di Apple è un POST da un altro sito: serve SameSite=None (e quindi Secure). Per Google basta Lax.
        SameSite = p.FormPost ? SameSiteMode.None : SameSiteMode.Lax,
        Secure = p.FormPost || !ctx.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment(),
        Path = "/",                                      // Caddy toglie /api: il path visto dal browser è /api/v1/auth/..., "/" li copre entrambi
        MaxAge = maxAge,
    };

    private static IResult Redirect(IConfiguration config, string path) =>
        Results.Redirect((config["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/') + path);
}
