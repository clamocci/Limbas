// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le rotte delle sezioni di «Cultura»: `/items` (elenco con filtri e faccette), `/authors` e `/authors/{id}`.
/// Pubbliche, con la stessa policy di limite e la stessa cache delle altre rotte `/v1/culture`.
/// Un errore di richiesta non entra mai in cache. Le parole `items` e `authors` non possono essere id di elementi (`CultureLoader.ReservedIds`: il caricamento le rifiuta).
/// </summary>
public static class CultureSectionEndpoints
{
    public static void MapCultureSections(this RouteGroupBuilder group)
    {
        group.MapGet("/items", async (string? section, string? kind, string? language, string? place, string? topic, string? q, string? author, int? offset, int? limit,
            HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            var kinds = CultureSections.KindsOf(section);
            if (kinds is null) return Results.BadRequest(new { error = "invalid_section" });
            if (!string.IsNullOrEmpty(kind) && (section != CultureSections.Rhymes || !CultureKinds.RhymeGroup.Contains(kind))) return Results.BadRequest(new { error = "invalid_kind" });
            if (!string.IsNullOrEmpty(topic) && !CultureTopics.Exists(topic)) return Results.BadRequest(new { error = "invalid_topic" });
            Guid? authorId = null;
            if (!string.IsNullOrEmpty(author)) { if (!Guid.TryParse(author, out var parsed)) return Results.BadRequest(new { error = "invalid_author" }); authorId = parsed; }
            if (Folded(q) is not { } folded) return Results.BadRequest(new { error = "q_too_long" });
            var filter = new CultureQueries.ItemFilter(kinds, Blank(kind), Blank(language), Blank(place), Blank(topic), folded, authorId);
            var (skip, take) = Window(offset, limit);
            var page = await CultureQueries.Items(db, filter, skip, take, ct);
            PublicEndpoints.Cache(ctx);
            return Results.Ok(page);
        });

        group.MapGet("/authors", async (string? language, string? place, string? q, int? offset, int? limit, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            if (Folded(q) is not { } folded) return Results.BadRequest(new { error = "q_too_long" });
            var (skip, take) = Window(offset, limit);
            var page = await CultureQueries.Authors(db, Blank(language), Blank(place), folded, skip, take, ct);
            PublicEndpoints.Cache(ctx);
            return Results.Ok(page);
        });

        group.MapGet("/authors/{id}", async (string id, HttpContext ctx, LimbasDb db, Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            // Un id che non è un id, uno sconosciuto e un autore senza poesie visibili hanno la stessa risposta.
            var found = Guid.TryParse(id, out var guid) ? await CultureQueries.Author(db, guid, ct) : null;
            if (found is null) return Results.NotFound(new { error = "not_found" });
            PublicEndpoints.Cache(ctx);
            metrics.View(ctx, "autore_cultura", guid.ToString());
            return Results.Ok(found);
        });
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>`q` già senza maiuscole né accenti; vuoto = nessun filtro; null = troppo lungo (60 caratteri, spazi ai lati esclusi).</summary>
    private static string? Folded(string? q) => q is not null && q.Trim().Length > CultureQueries.QueryMax ? null : CultureKeys.Fold(q);

    private static (int Skip, int Take) Window(int? offset, int? limit) =>
        (Math.Max(0, offset ?? 0), limit is null or < 1 ? CultureQueries.DefaultLimit : Math.Min(limit.Value, CultureQueries.MaxLimit));
}
