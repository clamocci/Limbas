// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Limbas.Contracts;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

public static class MacondoEndpoints
{
    public static void MapMacondo(this IEndpointRouteBuilder app)
    {
        app.MapPut("/v1/projects/{slug}/source", UploadSource);
        app.MapGet("/v1/catalogs/{slug}/{language}/latest", GetCatalog);
    }

    private static async Task<IResult> UploadSource(
        string slug, bool? force, string? section, HttpRequest request,
        LimbasDb db, SourceImporter importer, CancellationToken ct)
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

        try
        {
            return Results.Ok(await importer.ImportAsync(project, upload, force ?? false, ct, section));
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

    private static async Task<IResult> GetCatalog(
        string slug, string language, HttpRequest request, HttpResponse response, CatalogBuilder builder, CancellationToken ct)
    {
        var catalog = await builder.BuildAsync(slug, language, ct);
        if (catalog is null) return Results.NotFound(new { error = "not_found" });

        // L'ETag copre tutta la risposta (anche ringraziamenti e revisione della sorgente), non solo `entries`.
        var body = JsonSerializer.Serialize(catalog);
        var etag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant()}\"";
        response.Headers.ETag = etag;
        response.Headers.CacheControl = "no-cache";   // si può tenere, ma va riconfermato con l'ETag
        if (request.Headers.IfNoneMatch.Any(v => v == etag)) return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Ok(catalog);
    }
}
