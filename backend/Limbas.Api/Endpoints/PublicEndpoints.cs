// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Pagine pubbliche (home e ricerca dell'archivio): anonime, limitate per IP, in cache 60 secondi.
/// Escono solo proposte approvate; un nome esce solo se la persona lo mostra (ShowName, soprannome, consenso, non sospesa) e la proposta non lo nasconde; mai email né id.
/// </summary>
public static class PublicEndpoints
{
    public const string Policy = "public-read";
    public const string ArchiveSlug = "archivio";
    public const string MacondoSlug = "macondo";
    public const int LatestCount = 8;
    public const int LeaderboardSize = 10;
    public const int SearchMax = 20;
    public const int LetterMax = 100;
    public const int QueryMin = 2;
    public const int QueryMax = 60;

    public record Form(string Text, string Language, string LanguageName, string? Place);
    public record Entry(string Italian, string Category, IReadOnlyList<Form> Forms);
    public record Latest(string Italian, string Text, string Language, string LanguageName, string? Place, DateTimeOffset ApprovedAt);
    public record Leader(string Name, int Approved);

    public static void MapPublic(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireRateLimiting(Policy);

        group.MapGet("/home", async (HttpContext ctx, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var archiveId = await ProjectId(db, ArchiveSlug, ct);
            var archiveApproved = db.Proposals.AsNoTracking().Where(p => p.Status == ProposalStatus.Approved
                && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == archiveId && u.Active));

            var counts = new
            {
                words = await archiveApproved.Select(p => p.UnitId).Distinct().CountAsync(ct),
                forms = await archiveApproved.CountAsync(ct),
                contributors = await db.Proposals.AsNoTracking()
                    .Where(p => p.Status == ProposalStatus.Approved && p.AuthorId != null)
                    .Select(p => p.AuthorId).Distinct().CountAsync(ct),
            };

            // In evidenza: una parola con forme approvate, la stessa per tutto il giorno (UTC).
            var now = clock.GetUtcNow();
            var candidates = await archiveApproved.Select(p => p.UnitId).Distinct().OrderBy(id => id).ToListAsync(ct);
            Entry? featured = null;
            if (candidates.Count > 0)
            {
                var day = (long)(now.UtcDateTime.Date - DateTime.UnixEpoch).TotalDays;
                var unitId = candidates[(int)(day % candidates.Count)];
                featured = (await Entries(db, [unitId], ct)).Single();
            }

            var latest = await (from p in archiveApproved
                                join u in db.Units on p.UnitId equals u.Id
                                join l in db.Languages on p.LanguageCode equals l.Code
                                orderby p.DecidedAt descending, p.Id
                                select new Latest(u.Text, p.Text, l.Code, l.Name, p.Place, p.DecidedAt!.Value))
                               .Take(LatestCount).ToListAsync(ct);

            var monthStart = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var leaderboard = new
            {
                month = await Leaderboard(db, monthStart, monthStart.AddMonths(1), ct),
                all = await Leaderboard(db, null, null, ct),
            };

            object? macondo = null;
            var macondoId = await ProjectId(db, MacondoSlug, ct);
            var lang = await db.Languages.AsNoTracking().Where(l => l.OpenForProposals).OrderBy(l => l.Code).FirstOrDefaultAsync(ct);
            if (lang is not null)
            {
                var units = db.Units.AsNoTracking().Where(u => u.ProjectId == macondoId && u.Active);
                macondo = new
                {
                    language = lang.Code, languageName = lang.Name,
                    approved = await units.CountAsync(u => db.Proposals.Any(p => p.UnitId == u.Id && p.LanguageCode == lang.Code && p.Status == ProposalStatus.Approved), ct),
                    total = await units.CountAsync(ct),
                };
            }

            Cache(ctx);
            return Results.Ok(new { counts, featured, latest, leaderboard, macondo });
        });

        group.MapGet("/search", async (string? q, string? letter, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            q = q?.Trim() ?? "";
            letter = letter?.Trim() ?? "";
            var archiveId = await ProjectId(db, ArchiveSlug, ct);
            var active = db.Units.AsNoTracking().Where(u => u.ProjectId == archiveId && u.Active);

            List<Guid> ids;
            int total;
            if (q.Length > 0)
            {
                if (q.Length < QueryMin || q.Length > QueryMax) return Invalid();
                var fq = await db.Database.SqlQuery<string>($"SELECT limbas.fold({q}) AS \"Value\"").SingleAsync(ct);
                // Corrisponde l'italiano o una forma approvata; prima chi inizia con q, poi chi lo contiene.
                var matches = active.Select(u => new
                {
                    u.Id,
                    Key = LimbasDb.Fold(u.Text),
                    Starts = LimbasDb.Fold(u.Text).StartsWith(fq)
                        || db.Proposals.Any(p => p.UnitId == u.Id && p.Status == ProposalStatus.Approved && LimbasDb.Fold(p.Text).StartsWith(fq)),
                    Contains = LimbasDb.Fold(u.Text).Contains(fq)
                        || db.Proposals.Any(p => p.UnitId == u.Id && p.Status == ProposalStatus.Approved && LimbasDb.Fold(p.Text).Contains(fq)),
                }).Where(x => x.Contains);
                total = await matches.CountAsync(ct);
                ids = await matches.OrderByDescending(x => x.Starts).ThenBy(x => x.Key).ThenBy(x => x.Id)
                    .Select(x => x.Id).Take(SearchMax).ToListAsync(ct);
            }
            else if (letter.Length == 1 && char.IsAsciiLetter(letter[0]))
            {
                var fl = letter.ToLowerInvariant();
                var matches = active.Where(u => db.Proposals.Any(p => p.UnitId == u.Id && p.Status == ProposalStatus.Approved)
                    && LimbasDb.Fold(u.Text).StartsWith(fl));
                total = await matches.CountAsync(ct);
                ids = await matches.OrderBy(u => LimbasDb.Fold(u.Text)).ThenBy(u => u.Id).Select(u => u.Id).Take(LetterMax).ToListAsync(ct);
            }
            else return Invalid();

            Cache(ctx);
            return Results.Ok(new { results = await Entries(db, ids, ct), total });
        });
    }

    private static IResult Invalid() => Results.BadRequest(new { error = "invalid_query" });

    private static void Cache(HttpContext ctx) => ctx.Response.Headers.CacheControl = "public, max-age=60";

    private static Task<Guid> ProjectId(LimbasDb db, string slug, CancellationToken ct) =>
        db.Projects.AsNoTracking().Where(p => p.Slug == slug).Select(p => p.Id).SingleAsync(ct);

    /// <summary>Le unità nell'ordine dato, ciascuna con tutte le sue forme approvate (anche nessuna).</summary>
    private static async Task<List<Entry>> Entries(LimbasDb db, List<Guid> ids, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Text, u.Context }).ToDictionaryAsync(u => u.Id, ct);
        var forms = await (from p in db.Proposals.AsNoTracking()
                           join l in db.Languages on p.LanguageCode equals l.Code
                           where ids.Contains(p.UnitId) && p.Status == ProposalStatus.Approved
                           orderby p.LanguageCode, p.DecidedAt, p.Text
                           select new { p.UnitId, Form = new Form(p.Text, l.Code, l.Name, p.Place) }).ToListAsync(ct);
        var byUnit = forms.ToLookup(f => f.UnitId, f => f.Form);
        return ids.Select(id => new Entry(units[id].Text, units[id].Context, byUnit[id].ToList())).ToList();
    }

    /// <summary>
    /// Chi ha scritto più proposte approvate (su entrambi i progetti), dentro [start, end) se dato.
    /// Contano solo le proposte con il nome visibile, di persone mostrabili; le altre si escludono, non si anonimizzano.
    /// </summary>
    private static async Task<List<Leader>> Leaderboard(LimbasDb db, DateTimeOffset? start, DateTimeOffset? end, CancellationToken ct)
    {
        var rows = await (from p in db.Proposals.AsNoTracking()
                          join u in db.Users on p.AuthorId equals u.Id
                          where p.Status == ProposalStatus.Approved && !p.AuthorNameHidden
                                && u.ShowName && u.Nickname != null && u.ConsentAt != null && !u.IsSuspended
                                && db.Units.Any(x => x.Id == p.UnitId && db.Projects.Any(pr => pr.Id == x.ProjectId && (pr.Slug == ArchiveSlug || pr.Slug == MacondoSlug)))
                                && (start == null || p.DecidedAt >= start) && (end == null || p.DecidedAt < end)
                          group p by new { u.Id, u.Nickname } into g
                          select new { g.Key.Nickname, Count = g.Count() }).ToListAsync(ct);
        return rows.OrderByDescending(r => r.Count)
            .ThenBy(r => r.Nickname, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Nickname, StringComparer.Ordinal)
            .Take(LeaderboardSize).Select(r => new Leader(r.Nickname!, r.Count)).ToList();
    }
}
