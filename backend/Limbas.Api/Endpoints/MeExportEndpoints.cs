// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// «Scarica i miei dati» (GDPR, portabilità): un JSON con i dati dell'account e i contributi della persona che lo chiede, solo suoi.
/// Mai password, hash, sessioni, ciò che è di altri (chi ha segnalato, chi ha sostenuto un suo testo) né le note interne dello staff.
/// Le voci portano il collegamento all'ascolto (il file lo serve la rotta di sempre, riservata a chi ha diritto di ascoltarlo).
/// </summary>
public static class MeExportEndpoints
{
    public const string Policy = "me-export";

    public static void MapMeExport(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/me/export", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);

            var proposals = await (from p in db.Proposals.AsNoTracking() join u in db.Units on p.UnitId equals u.Id
                                   where p.AuthorId == user.Id && p.Origin == ProposalOrigin.User
                                   orderby p.CreatedAt
                                   select new { p.Id, p.LanguageCode, p.Text, status = p.Status.ToString().ToLower(), p.Place, p.RejectionReason, p.CreatedAt, p.DecidedAt, unit = u.Text }).ToListAsync(ct);
            var voices = await db.Recordings.AsNoTracking().Where(r => r.AuthorId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Id, r.ProposalId, status = r.Status.ToString().ToLower(), r.Place, r.OtherSpeaker, r.DurationMs, r.ConsentVersion, r.ConsentAt, r.Reason, r.CreatedAt, hasFile = r.FileName != null }).ToListAsync(ct);
            var supports = await db.Supports.AsNoTracking().Where(s => s.UserId == user.Id).OrderBy(s => s.CreatedAt)
                .Select(s => new { s.ProposalId, s.CreatedAt, s.RecordingId }).ToListAsync(ct);
            var reports = await db.Reports.AsNoTracking().Where(r => r.ReporterId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.ProposalId, r.RecordingId, r.Reason, r.Note, r.CreatedAt }).ToListAsync(ct);
            var culture = await db.CultureItems.AsNoTracking().Where(i => i.SubmittedBy == user.Id).OrderBy(i => i.SubmittedAt)
                .Select(i => new { i.Id, i.Kind, i.Title, i.LanguageCode, i.Place, i.Note, i.Status, i.SubmittedAt }).ToListAsync(ct);
            var readings = await db.CultureReadings.AsNoTracking().Where(r => r.AuthorId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Id, r.ItemId, status = r.Status.ToString().ToLower(), r.OtherSpeaker, r.DurationMs, r.ConsentVersion, r.ConsentAt, r.Reason, r.CreatedAt, hasFile = r.FileName != null }).ToListAsync(ct);
            var cultureReports = await db.CultureReports.AsNoTracking().Where(r => r.ReporterId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.ItemId, r.Reason, r.Note, r.CreatedAt }).ToListAsync(ct);
            var sayings = await (from d in db.Sayings.AsNoTracking() join p in db.Proposals on d.ProposalId equals p.Id
                                 where p.AuthorId == user.Id orderby p.CreatedAt
                                 select new { proposalId = d.ProposalId, d.Kind, d.Meaning, d.Literal, d.Usage, d.Source, d.BookTitle, d.BookAuthor, d.BookYear, d.BookPage }).ToListAsync(ct);
            var meanings = await (from d in db.WordDetails.AsNoTracking() join p in db.Proposals on d.ProposalId equals p.Id
                                  where p.AuthorId == user.Id orderby p.CreatedAt
                                  select new { proposalId = d.ProposalId, d.Meaning }).ToListAsync(ct);
            var curators = await db.Curators.AsNoTracking().Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).OrderBy(c => c).ToListAsync(ct);

            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"limbas-i-miei-dati.json\"";
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(new
            {
                generatedAt = clock.GetUtcNow(),
                account = new
                {
                    email = user.Email, username = user.Username, nickname = user.Nickname, showName = user.ShowName,
                    hasPassword = user.PasswordHash != null, createdAt = user.CreatedAt, emailConfirmedAt = user.EmailConfirmedAt,
                    consentVersion = user.ConsentVersion, consentAt = user.ConsentAt, hasAvatar = user.AvatarFile != null,
                    isAdmin = user.IsAdmin, curatorLanguages = curators,
                },
                proposals,
                voices = voices.Select(v => new { v.Id, v.ProposalId, v.status, v.Place, v.OtherSpeaker, v.DurationMs, v.ConsentVersion, v.ConsentAt, v.Reason, v.CreatedAt, audioUrl = v.hasFile ? $"/v1/voices/{v.Id}/audio" : null }),
                supports,
                reports,
                cultureContributions = culture,
                cultureReadings = readings.Select(v => new { v.Id, v.ItemId, v.status, v.OtherSpeaker, v.DurationMs, v.ConsentVersion, v.ConsentAt, v.Reason, v.CreatedAt, audioUrl = v.hasFile ? $"/v1/culture/readings/{v.Id}/audio" : null }),
                cultureReports,
                sayings,
                meanings,
            });
        }).RequireRateLimiting(Policy);
    }
}
