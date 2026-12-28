// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api;
using Limbas.Api.Endpoints;
using Limbas.Api.Metrics;
using System.Threading.RateLimiting;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
// Un corpo oltre un megabyte non entra (le rotte dei file hanno il loro tetto: BodyLimits).
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = BodyLimits.Default);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddMemoryCache();     // home e indice della ricerca pubblica, 60 s
builder.Services.AddSingleton<VoiceUploadLimit>();
builder.Services.AddSingleton<UserLimits>();
builder.Services.AddSingleton<UnitReservations>();
builder.Services.AddSingleton<AvatarUploadLimit>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MailBudget>();
builder.Services.AddSingleton<PasswordResetQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PasswordResetQueue>());
// Le statistiche anonime: conteggi in memoria, scritti ogni `Metrics:FlushSeconds`.
builder.Services.AddSingleton<MetricsOptions>();
builder.Services.AddSingleton<MetricsRecorder>();
builder.Services.AddHostedService<MetricsFlushService>();

// Dietro Caddy: l'IP vero e lo schema arrivano dalle intestazioni X-Forwarded-*.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    // Se `Proxy:TrustedNetworks` (CIDR separati da virgola) è impostato, solo quelle reti possono dire l'IP vero.
    // Altrimenti si fida di chiunque: va bene solo se l'API non è raggiungibile se non attraverso Caddy.
    foreach (var cidr in (builder.Configuration["Proxy:TrustedNetworks"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
    if (o.KnownIPNetworks.Count == 0) o.ForwardLimit = 1;
});

// Limiti per IP sull'accesso (il limite per utente sulle proposte è nel codice delle proposte).
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(SocialEndpoints.StartPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:SocialStartPerHour"], out var n) ? n : 200,
            Window = TimeSpan.FromHours(1),
        }));
    // L'avvio dell'accesso social è una navigazione del browser: oltre il limite si torna alla pagina di accesso, non a un 429 nudo.
    o.OnRejected = (ctx, _) =>
    {
        var policy = ctx.HttpContext.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName;
        ctx.HttpContext.RequestServices.GetRequiredService<MetricsRecorder>().Count("429", policy ?? "");
        // Il segnale delle statistiche risponde sempre 204.
        if (policy == MetricsEndpoints.Policy)
        {
            ctx.HttpContext.Response.StatusCode = StatusCodes.Status204NoContent;
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
        }
        if (policy == SocialEndpoints.StartPolicy)
        {
            ctx.HttpContext.Response.Redirect((ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/') + "/entra/?errore=troppi_tentativi");
        }
        return ValueTask.CompletedTask;
    };
    o.AddPolicy(SitemapEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:SitemapPerMinute"], out var n) ? n : 30,
            Window = TimeSpan.FromMinutes(1),
        }));
    o.AddPolicy(MetricsEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:MetricsPerMinute"], out var n) ? n : 60,
            Window = TimeSpan.FromMinutes(1),
        }));
    // Home e ricerca pubbliche: anonime, un limite per IP ampio (la cache di 60 s ne assorbe gran parte).
    o.AddPolicy(PublicEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:PublicPerMinute"], out var n) ? n : 120,
            Window = TimeSpan.FromMinutes(1),
        }));
    // L'ascolto delle voci: il browser ne chiede i pezzi uno alla volta.
    o.AddPolicy(VoiceEndpoints.AudioPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(AvatarEndpoints.ReadPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(AuthEndpoints.LoginPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:LoginPerHour"], out var n) ? n : 30,
            Window = TimeSpan.FromHours(1),
        }));
    o.AddPolicy(MeExportEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:ExportPerHour"], out var n) ? n : 5,
            Window = TimeSpan.FromHours(1),
        }));
    o.AddPolicy(ContactEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:ContactPerHour"], out var n) ? n : 15,
            Window = TimeSpan.FromHours(1),
        }));
    o.AddPolicy(CuratorApplicationEndpoints.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:CuratorApplicationPerHour"], out var n) ? n : 10,
            Window = TimeSpan.FromHours(1),
        }));
    o.AddPolicy("auth-link", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientKey.Of(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = int.TryParse(builder.Configuration["RateLimits:AuthPerHour"], out var n) ? n : 20,
            Window = TimeSpan.FromHours(1),
        }));
});

var app = builder.Build();
// Le forme di un volume di proprietà riservata, in produzione, solo con il permesso scritto (deploy/PRODUZIONE.md).
var allowReserved = !app.Environment.IsProduction() || app.Configuration.GetValue("Publication:AllowReservedForms", false);
_ = app.Services.GetRequiredService<SocialConfig>();    // configurazione dell'accesso con Macondo: se non è ammessa, l'avvio fallisce qui
app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseMiddleware<MetricsMiddleware>();
app.UseMiddleware<BodyLimitMiddleware>();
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

// `dotnet Limbas.Api.dll load-source macondo /file.json [--force]`: lo stesso caricamento della rotta `…/source`, ma dal server.
// Solo qui si può forzare un caricamento che spegnerebbe più della metà delle frasi (`--force`).
if (args is ["load-source", var sourceSlug, var sourceFile, .. var sourceOptions] && sourceOptions is [] or ["--force"])
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LimbasDb>();
    await db.Database.MigrateAsync();
    var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == sourceSlug);
    if (project is null) { Console.Error.WriteLine($"Progetto '{sourceSlug}' inesistente."); return 1; }
    try
    {
        await using var stream = File.OpenRead(sourceFile);
        var upload = await System.Text.Json.JsonSerializer.DeserializeAsync<Limbas.Contracts.SourceUpload>(stream, System.Text.Json.JsonSerializerOptions.Web);
        if (upload is null) { Console.Error.WriteLine("JSON non valido."); return 1; }
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.SourceImporter>()
            .ImportAsync(project, upload, force: sourceOptions.Length > 0, CancellationToken.None);
        Console.WriteLine("Caricamento riuscito: " + System.Text.Json.JsonSerializer.Serialize(r, System.Text.Json.JsonSerializerOptions.Web));
        return 0;
    }
    catch (System.Text.Json.JsonException)
    {
        Console.Error.WriteLine("JSON non valido.");
        return 1;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll load-words /file.tsv`: carica i lemmi nel progetto «archivio» (si può rilanciare: non duplica).
if (args is ["load-words", var wordsFile])
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
    try
    {
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.WordLoader>().LoadAsync(wordsFile);
        Console.WriteLine($"Aggiunte {r.Added}, riattivate {r.Reactivated}, spente {r.Deactivated}, invariate {r.Unchanged}.");
        return 0;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll load-course /cartella`: una lezione dei corsi (parole.tsv, verbi.tsv, frasi.tsv) come schede (si può rilanciare).
if (args is ["load-course", var courseDirectory])
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
    try
    {
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.CourseLoader>().LoadAsync(courseDirectory);
        Console.WriteLine($"Schede {r.Cards}, nuove {r.NewCards}, parole aggiunte all'archivio {r.NewWords}.");
        return 0;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll load-culture /cartella`: i contenuti di «Cultura» (file .json) con fonte e verificato: true; si può rilanciare.
if (args is ["load-culture", var cultureFile])
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
    try
    {
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.CultureLoader>().LoadAsync(cultureFile);
        Console.WriteLine($"Aggiunti {r.Added} (autori nuovi {r.AuthorsAdded}), aggiornati {r.Updated}, invariati {r.Unchanged}, spenti {r.SwitchedOff}, ignorati {r.Ignored.Count}.");
        foreach (var i in r.Ignored) Console.WriteLine($"  ignorato: {i.File} · {i.Id} · {i.Reason}");
        return 0;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll load-forms /file.tsv sdc`: forme già note da una fonte scritta, approvate (si può rilanciare).
if (args is ["load-forms", var formsFile, var formsLanguage])
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
    try
    {
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.WordLoader>().LoadFormsAsync(formsFile, formsLanguage, allowReserved);
        Console.WriteLine($"Aggiunte {r.Added}, già presenti {r.AlreadyThere}, saltate {r.Skipped}.");
        return 0;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll load-sayings /file.tsv sdc`: modi di dire dal volume riservato (si può rilanciare).
if (args is ["load-sayings", var sayingsFile, var sayingsLanguage])
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
    try
    {
        var r = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.WordLoader>().LoadSayingsAsync(sayingsFile, sayingsLanguage, allowReserved);
        Console.WriteLine($"Aggiunti {r.Added}, già presenti {r.AlreadyThere}.");
        return 0;
    }
    catch (Limbas.Infrastructure.Macondo.SourceException e)
    {
        Console.Error.WriteLine($"{e.Code}: {System.Text.Json.JsonSerializer.Serialize(e.Details)}");
        return 1;
    }
}

// `dotnet Limbas.Api.dll exclude-reserved`: toglie dalla pubblicazione le forme non autorizzate (riservate e Wikizionario italiano).
if (args is ["exclude-reserved"])
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LimbasDb>();
    await db.Database.MigrateAsync();
    Console.WriteLine($"Tolte dalla pubblicazione {await Limbas.Infrastructure.ReservedForms.ExcludeAsync(db)} forme non autorizzate (parole e modi di dire).");
    return 0;
}

// In sviluppo e nei contenitori locali lo schema si applica da solo all'avvio.
if (builder.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    await MigrateWithRetryAsync(scope.ServiceProvider.GetRequiredService<LimbasDb>(), app.Logger);
}

if (app.Environment.IsProduction())
{
    using var scope = app.Services.CreateScope();
    // Un database copiato da una macchina di sviluppo non va in rete con le forme riservate dentro: l'API non parte.
    if (await Limbas.Infrastructure.ReservedForms.CountAsync(scope.ServiceProvider.GetRequiredService<LimbasDb>(), allowReserved) is > 0 and var blocked)
        throw new InvalidOperationException($"{blocked} forme non autorizzate nel database (proprietà riservata, o prese dal Wikizionario italiano): "
            + "non si pubblicano. Vedi deploy/PRODUZIONE.md (exclude-reserved).");
}

// Il primo amministratore si crea da `Admin:Email` (poi assegna i curatori dalla pagina Amministrazione).
if (AuthService.NormalizeEmail(builder.Configuration["Admin:Email"]) is { } adminEmail)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LimbasDb>();
    if (builder.Configuration.GetValue("Database:MigrateOnStartup", false)) await MigrateWithRetryAsync(db, app.Logger);
    var admin = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == adminEmail);
    if (admin is null)
        db.Users.Add(new Limbas.Domain.User { Id = Guid.NewGuid(), Email = adminEmail, IsAdmin = true, CreatedAt = DateTimeOffset.UtcNow, EmailConfirmedAt = DateTimeOffset.UtcNow });
    else if (!admin.IsAdmin) admin.IsAdmin = true;
    await db.SaveChangesAsync();
}

// Un amministratore senza password non resta senza credenziali: a server avviato gli arriva il link per sceglierla (30 minuti, una volta sola).
// Non blocca l'avvio e non scrive l'indirizzo nel registro.
if (AuthService.NormalizeEmail(builder.Configuration["Admin:Email"]) is { } adminLinkEmail)
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
    {
        try
        {
            using var scope = app.Services.CreateScope();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (await scope.ServiceProvider.GetRequiredService<AuthService>().SendInitialPasswordLinkAsync(adminLinkEmail, cts.Token))
                app.Logger.LogWarning("L'amministratore non ha ancora una password: gli è arrivato il collegamento per sceglierla (vale 30 minuti).");
        }
        catch (Exception e) { app.Logger.LogError(e, "Non sono riuscito a mandare all'amministratore il collegamento per la password."); }
    }));

app.MapGet("/health", async (LimbasDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ok" })
        : Results.Json(new { status = "database_unreachable" }, statusCode: 503));

app.MapMacondo();
app.MapAuth();
app.MapMeExport();
app.MapAvatars();
app.MapSocial();
app.MapTranslate();
app.MapReview();
app.MapReviewMore();
app.MapReviewCopies();
app.MapReviewCourse();
app.MapCourse();
app.MapVoices();
app.MapCultureReadings();
app.MapUnitRemoval();
app.MapInvitations();
app.MapAdmin();
app.MapNumbers();
app.MapMetrics();
Limbas.Api.Numbers.Rome.WarnIfFallback(app.Logger);
app.MapPublic();
app.MapSitemap();
app.MapContact();
app.MapCuratorApplications();
app.MapArchive();
app.MapPhrases();
app.MapWords();
app.MapCulture();
app.MapCultureContributions();
app.MapReviewCulture();

app.Run();
return 0;

public partial class Program
{
    /// <summary>
    /// Dopo il riavvio di un server o di Docker l'API può partire prima che il database accetti connessioni:
    /// si riprova per circa un minuto invece di uscire (o peggio, restare mezza viva). Si riprova solo per errori di connessione: un errore SQL vero esce subito.
    /// </summary>
    internal static async Task MigrateWithRetryAsync(LimbasDb db, ILogger log)
    {
        const int attempts = 12;
        for (var attempt = 1; ; attempt++)
        {
            try { await db.Database.MigrateAsync(); return; }
            catch (Npgsql.NpgsqlException e) when (e.IsTransient && attempt < attempts)
            {
                log.LogWarning(e, "Database non ancora pronto, tentativo {N} di {Max}", attempt, attempts);
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }
}
