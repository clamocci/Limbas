// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Atlante e Archivio: tutte le parole dell'archivio che hanno almeno una forma approvata, con lingua e paese di ciascuna.
/// Anonimo, con gli stessi limiti e la stessa cache delle altre pagine pubbliche; nessun nome, email o id.
/// </summary>
public static class ArchiveEndpoints
{
    /// <summary>`Imported`: la forma viene da una fonte scritta, non da una persona. `Credit`: fonte, indirizzo e licenza.</summary>
    public record ArchiveForm(string Text, string Language, string? Place, bool Imported, Credit? Credit);
    public record ArchiveWord(string Italian, string Category, IReadOnlyList<ArchiveForm> Forms);

    public static void MapArchive(this IEndpointRouteBuilder app)
    {
        // ponytail: tutto in una risposta, filtri e conteggi li fa la pagina. Regge qualche decina di migliaia di forme;
        // oltre, servono filtri e pagine sul server.
        app.MapGet("/v1/archive", async (HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var seconds = int.TryParse(config["Public:CacheSeconds"], out var s) ? s : PublicEndpoints.CacheSecondsDefault;
            if (seconds <= 0 || !cache.TryGetValue("public:archive", out List<ArchiveWord>? words) || words is null)
            {
                words = await Load(db, ct);
                if (seconds > 0) cache.Set("public:archive", words, TimeSpan.FromSeconds(seconds));
            }
            ctx.Response.Headers.CacheControl = "public, max-age=60";
            return Results.Ok(new { words });
        }).RequireRateLimiting(PublicEndpoints.Policy);
    }

    private static async Task<List<ArchiveWord>> Load(LimbasDb db, CancellationToken ct)
    {
        var rows = await (from p in db.Proposals.AsNoTracking()
                          join u in db.Units on p.UnitId equals u.Id
                          join pr in db.Projects on u.ProjectId equals pr.Id
                          where pr.Slug == PublicEndpoints.ArchiveSlug && u.Active && p.Status == ProposalStatus.Approved
                          orderby u.Text, u.Context, u.Id, p.LanguageCode, p.DecidedAt, p.Text
                          select new { p.UnitId, u.Text, u.Context, p.LanguageCode, Form = p.Text, p.Place, p.Origin, p.License, p.Source, p.SourceUrl, p.CuratorId }).ToListAsync(ct);
        return rows.GroupBy(r => r.UnitId)
            .Select(g => new ArchiveWord(g.First().Text, g.First().Context, g
                // Il paese esce col nome dell'elenco dei comuni; ciò che non c'è resta com'è scritto (la mappa lo ignora).
                .Select(r => new ArchiveForm(r.Form, r.LanguageCode, Comuni.Find(r.Place)?.Name ?? r.Place, r.Origin == ProposalOrigin.Import,
                    Credit.Of(r.License, r.Source, r.SourceUrl, r.CuratorId)))
                .ToList()))
            .ToList();
    }
}
