// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Auth;

namespace Limbas.Api.Endpoints;

public static class SessionCookie
{
    public const string Name = "limbas_session";

    public static void Set(HttpContext ctx, string token)
    {
        ctx.Response.Cookies.Append(Name, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = !ctx.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment(),
            Path = "/",                                   // Caddy toglie /api: il cookie vale su tutto il sito
            MaxAge = AuthService.SessionLifetime,
        });
    }

    public static void Clear(HttpContext ctx) => ctx.Response.Cookies.Delete(Name, new CookieOptions { Path = "/" });

    public static string? Read(HttpContext ctx) => ctx.Request.Cookies[Name];

    /// <summary>L'utente della sessione, o null. Il profilo può essere ancora incompleto.</summary>
    public static Task<User?> UserAsync(HttpContext ctx, AuthService auth) =>
        auth.UserForSessionAsync(Read(ctx), ctx.RequestAborted);
}

/// <summary>Sulle scritture con cookie si verifica l'Origin (piano §6.2): niente richieste mosse da altri siti.</summary>
public class OriginCheckMiddleware(RequestDelegate next, IConfiguration config)
{
    private readonly HashSet<string> _allowed = (config["Web:AllowedOrigins"] ?? config["Web:BaseUrl"] ?? "http://limbas.localhost")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(o => o.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext ctx)
    {
        var m = ctx.Request.Method;
        var safe = HttpMethods.IsGet(m) || HttpMethods.IsHead(m) || HttpMethods.IsOptions(m);
        // Il caricamento di Macondo usa un token nell'intestazione, non il cookie.
        // Quella rotta non usa i cookie: risponde 401 senza token.
        var tokenRoute = ctx.Request.Path.StartsWithSegments("/v1/projects") && ctx.Request.Path.Value!.EndsWith("/source");
        // Il callback di Apple è un POST fra siti (form_post): non ha il nostro Origin ed è protetto dallo state legato al cookie.
        var appleCallback = HttpMethods.IsPost(m) && ctx.Request.Path.Value == "/v1/auth/apple/callback";
        if (!safe && !tokenRoute && !appleCallback)
        {
            var origin = ctx.Request.Headers.Origin.ToString().TrimEnd('/');
            if (origin.Length == 0 || !_allowed.Contains(origin))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = "bad_origin" });
                return;
            }
        }
        await next(ctx);
    }
}
