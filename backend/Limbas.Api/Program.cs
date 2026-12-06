// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Endpoints;
using System.Threading.RateLimiting;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInfrastructure(builder.Configuration);

// Dietro Caddy: l'IP vero e lo schema arrivano dalle intestazioni X-Forwarded-*.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// Limiti per IP sull'accesso (il limite per utente sulle proposte è nel codice delle proposte).
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth-link", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:AuthPerHour"], out var n) ? n : 20,
            Window = TimeSpan.FromHours(1),
        }));
});

var app = builder.Build();
app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseMiddleware<OriginCheckMiddleware>();

// `dotnet Limbas.Api.dll project-token macondo`: crea il token di caricamento e lo mostra una volta sola.
if (args is ["project-token", var projectSlug])
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LimbasDb>();
    await db.Database.MigrateAsync();
    var project = await db.Projects.SingleOrDefaultAsync(p => p.Slug == projectSlug);
    if (project is null) { Console.Error.WriteLine($"Progetto '{projectSlug}' inesistente."); return 1; }
    var token = ProjectTokens.Generate();
    project.UploadTokenHash = ProjectTokens.Hash(token);
    await db.SaveChangesAsync();
    Console.WriteLine(token);
    return 0;
}

// In sviluppo e nei contenitori locali lo schema si applica da solo all'avvio.
if (builder.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
}

app.MapGet("/health", async (LimbasDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ok" })
        : Results.Json(new { status = "database_unreachable" }, statusCode: 503));

app.MapMacondo();
app.MapAuth();
app.MapTranslate();

app.Run();
return 0;

public partial class Program;
