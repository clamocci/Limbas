// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Limbas.Contracts;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

public static class MacondoEndpoints
{
    public static void MapMacondo(this IEndpointRouteBuilder app)
    {
        app.MapPut("/v1/projects/{slug}/source", UploadSource).LimitBody(BodyLimits.Source).RequireRateLimiting(PublicEndpoints.Policy);
        // Pubblico e anonimo: limite per IP come le altre rotte pubbliche, e il catalogo in cache per poco (si rifà dopo ogni approvazione).
        app.MapGet("/v1/catalogs/{slug}/{language}/latest", GetCatalog).RequireRateLimiting(PublicEndpoints.Policy);
    }

    private static async Task<IResult> UploadSource(
        string slug, string? section, HttpRequest request,
        LimbasDb db, SourceImporter importer, IMemoryCache cache, TimeProvider clock, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == slug, ct);
        var header = request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "";
        // Stessa risposta se il progetto non esiste o il token è sbagliato.
        if (project is null || token.Length == 0 || !ProjectTokens.Matches(project.UploadTokenHash, token))
            return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);

        // Il corpo si legge solo dopo aver controllato il token.
        SourceUpload? upload;
        try { upload = await request.ReadFromJsonAsync<SourceUpload>(ct); }
        catch (JsonException) { upload = null; }
        if (upload is null)
            return Results.Json(new { error = "invalid_payload", details = new[] { "JSON non valido" } }, statusCode: StatusCodes.Status400BadRequest);

        // Da qui la guardia «too_many_removed» non si salta: forzare si può solo sul server (`load-source … --force`, vedi Program.cs).
        try
        {
            var result = await importer.ImportAsync(project, upload, force: false, ct, section);
            PublicEndpoints.Forget(cache, clock.GetUtcNow());
            return Results.Ok(result);
        }
        catch (SourceException e) when (e.Code == "too_many_removed")
        {
            return Results.Json(new { error = e.Code, details = e.Details }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (SourceException e)
        {
            return Results.Json(new { error = e.Code, details = e.Details }, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Un catalogo già pronto con il suo ETag: la risposta e il 304 si fanno da qui, senza rifare niente.</summary>
    private sealed record CachedCatalog(CatalogResponse Catalog, string ETag);

    private static async Task<IResult> GetCatalog(
        string slug, string language, HttpRequest request, HttpResponse response, CatalogBuilder builder, IMemoryCache cache, IConfiguration config, CancellationToken ct)
    {
        var seconds = PublicEndpoints.CatalogCacheSeconds(config);
        var key = PublicEndpoints.CatalogKey("catalog", slug, language);
        if (seconds <= 0 || !cache.TryGetValue(key, out CachedCatalog? cached) || cached is null)
        {
            var catalog = await builder.BuildAsync(slug, language, ct);
            if (catalog is null) return Results.NotFound(new { error = "not_found" });   // ciò che non esiste non si tiene in cache: le chiavi restano poche
            // L'ETag copre tutta la risposta (anche ringraziamenti e revisione della sorgente), non solo `entries`.
            var body = JsonSerializer.Serialize(catalog);
            cached = new CachedCatalog(catalog, $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant()}\"");
            if (seconds > 0) cache.Set(key, cached, TimeSpan.FromSeconds(seconds));
        }
        response.Headers.ETag = cached.ETag;
        response.Headers.CacheControl = "no-cache";   // si può tenere, ma va riconfermato con l'ETag
        if (request.Headers.IfNoneMatch.Any(v => v == cached.ETag)) return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Ok(cached.Catalog);
    }
}
