// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Ciò che la revisione fa in più per un modo di dire: fonte e permesso, «simili», «lo stesso, altrove».</summary>
public static partial class ReviewEndpoints
{
    private static async Task<(string Text, string Slug)> TextAndProject(LimbasDb db, Guid unitId, CancellationToken ct)
    {
        var found = await (from u in db.Units.AsNoTracking()
                           join pr in db.Projects on u.ProjectId equals pr.Id
                           where u.Id == unitId
                           select new { u.Text, pr.Slug }).SingleAsync(ct);
        return (found.Text, found.Slug);
    }

    /// <summary>Per ogni proposta in coda: i suoi dettagli, i simili già approvati e ciò di cui sarebbe «lo stesso».</summary>
    private static async Task<Dictionary<Guid, object>> SayingsInQueue(LimbasDb db, Guid unitId, string language, List<Proposal> pending, CancellationToken ct)
    {
        var ids = pending.Select(p => p.Id).ToList();
        var details = await db.Sayings.AsNoTracking().Where(d => ids.Contains(d.ProposalId)).ToDictionaryAsync(d => d.ProposalId, ct);
        var permissions = (await db.BookPermissions.AsNoTracking().Select(b => b.Key).ToListAsync(ct)).ToHashSet();
        // ponytail: tutti i modi di dire approvati in memoria, basta finché sono qualche migliaio.
        var approved = await (from p in db.Proposals.AsNoTracking()
                              join d in db.Sayings on p.Id equals d.ProposalId
                              join u in db.Units on p.UnitId equals u.Id
                              where p.Status == ProposalStatus.Approved && u.Active
                              orderby p.DecidedAt
                              select new { p.Id, p.UnitId, p.Text, p.Place, language = p.LanguageCode, d.Meaning, d.Source }).ToListAsync(ct);
        var approvedIds = approved.Select(a => a.Id).ToList();
        var voices = (await db.Recordings.AsNoTracking().Where(r => approvedIds.Contains(r.ProposalId) && r.Status == RecordingStatus.Approved)
            .OrderBy(r => r.DecidedAt).Select(r => new { r.ProposalId, r.Id, r.Place, r.DurationMs }).ToListAsync(ct))
            .ToLookup(r => r.ProposalId, r => new VoiceRef(r.Id, r.Place, r.DurationMs / 1000.0));
        object Row(Guid id, Guid unit, string text, string? place, string code, string meaning, string source) =>
            new { id, unitId = unit, text, place, language = code, meaning, source, voices = voices[id].ToList() };
        var here = approved.Where(a => a.UnitId == unitId).Select(a => Row(a.Id, a.UnitId, a.Text, a.Place, a.language, a.Meaning, a.Source)).ToList();

        return pending.Where(p => details.ContainsKey(p.Id)).ToDictionary(p => p.Id, p =>
        {
            var d = details[p.Id];
            var key = TextRules.NearKey(p.Text);
            return (object)new
            {
                kind = d.Kind, meaning = d.Meaning, literal = d.Literal, usage = d.Usage, source = d.Source,
                bookTitle = d.BookTitle, bookAuthor = d.BookAuthor, bookYear = d.BookYear, bookPage = d.BookPage, copy = d.Copy,
                permission = d.Copy == SayingDetail.Permission ? permissions.Contains(PhraseEndpoints.BookKey(d.BookTitle, d.BookAuthor)) : (bool?)null,
                // Suggerito da chi l'ha mandato (dalla pagina di un altro): lo conferma il curatore.
                suggested = here,
                similar = approved.Where(a => a.language == language && a.UnitId != unitId && TextRules.NearKey(a.Text) == key)
                    .Take(5).Select(a => Row(a.Id, a.UnitId, a.Text, a.Place, a.language, a.Meaning, a.Source)),
            };
        });
    }

    /// <summary>
    /// Prima di approvare un modo di dire: il permesso del libro, le correzioni ai testi italiani e l'unità giusta.
    /// Chi chiama ha già la transazione e il blocco sull'unità di partenza.
    /// </summary>
    private static async Task<IResult?> ApproveSaying(LimbasDb db, ApproveRequest req, Proposal fresh, SayingDetail detail, Guid curator,
        DateTimeOffset now, CancellationToken ct)
    {
        if (detail.Copy == SayingDetail.Permission)
        {
            var key = PhraseEndpoints.BookKey(detail.BookTitle, detail.BookAuthor);
            if (!await db.BookPermissions.AnyAsync(b => b.Key == key, ct)) return Results.Json(new { error = "permission_missing" }, statusCode: 409);
        }

        if (req.Meaning is not null)
        {
            var meaning = TextRules.Normalize(req.Meaning.Trim());
            if (!PhraseEndpoints.Fits(meaning, PhraseEndpoints.MeaningMax)) return Results.Json(new { error = "invalid_text", errors = new[] { "meaning" } }, statusCode: 422);
            detail.Meaning = meaning;
        }
        foreach (var (value, max, set) in new (string?, int, Action<string?>)[]
                 { (req.Literal, PhraseEndpoints.LiteralMax, v => detail.Literal = v), (req.Usage, PhraseEndpoints.MeaningMax, v => detail.Usage = v) })
        {
            if (value is null) continue;
            var text = TextRules.Normalize(value.Trim());
            if (text.Length > 0 && !PhraseEndpoints.Fits(text, max)) return Results.Json(new { error = "invalid_text", errors = new[] { "meaning" } }, statusCode: 422);
            set(text.Length == 0 ? null : text);
        }

        var from = fresh.UnitId;
        Guid to;
        if (req.Join is { } join && join != from)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {join} FOR UPDATE", ct);
            if (!await db.Units.AnyAsync(u => u.Id == join && u.ProjectId == PhraseProjects.SayingsId && u.Active
                    && db.Proposals.Any(p => p.UnitId == u.Id && p.Status == ProposalStatus.Approved), ct))
                return Results.Json(new { error = "invalid_meaning" }, statusCode: 422);
            to = join;
        }
        else if (req.Separate == true && await db.Proposals.AnyAsync(p => p.UnitId == from && p.Id != fresh.Id && p.Status == ProposalStatus.Approved, ct))
        {
            var unit = PhraseEndpoints.NewUnit(detail.Meaning, detail.Kind);
            db.Units.Add(unit);
            to = unit.Id;
        }
        else return null;

        fresh.UnitId = to;
        db.ProposalEvents.Add(Event(fresh.Id, ProposalStatus.Pending, ProposalStatus.Pending, curator, JoinedPrefix + from, now));
        await db.SaveChangesAsync(ct);
        return null;
    }
}
