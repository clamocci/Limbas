// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// I corsi, lato di chi traduce: le lezioni con quanto è fatto, la prossima scheda, e la risposta a una scheda con più forme
/// (verbo, nome, aggettivo), che è una sola proposta con le sue forme. Le frasi e le parole che non cambiano usano la via di sempre
/// (`POST /v1/units/{id}/proposals`), perché la loro risposta è un testo solo.
/// </summary>
public static class CourseEndpoints
{
    /// <summary>`Forms` = chiave del campo → testo; le caselle lasciate vuote si omettono o restano vuote. `Comune` è «dove si dice così».</summary>
    public record CardProposalRequest(string? Language, Dictionary<string, string?>? Forms, string? Comune = null);

    public static void MapCourse(this IEndpointRouteBuilder app)
    {
        // Le lezioni di una lingua, con quante schede ci sono e quante sono già fatte. Pubblico: sono numeri, mai contenuti.
        app.MapGet("/v1/course/lessons", async (string language, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
            if (lang is null) return Results.NotFound(new { error = "not_found" });
            var cards = await Cards(db, null, ct);
            var done = await DoneAsync(db, cards, language, ct);
            PublicEndpoints.Cache(ctx);
            return Results.Ok(cards.GroupBy(c => c.Card.Lesson).OrderBy(g => g.Key).Select(g => new
            {
                lesson = g.Key, total = g.Count(), done = g.Count(c => done.Contains(c.Card.Id)),
                themes = g.GroupBy(c => c.Card.Theme).Select(t => new { name = t.Key, total = t.Count(), done = t.Count(c => done.Contains(c.Card.Id)) }).ToList(),
            }));
        }).RequireRateLimiting(PublicEndpoints.Policy);

        // La prossima scheda della lezione: stessa forma di /v1/projects/{slug}/next, più la scheda.
        app.MapGet("/v1/course/next", async (string language, int? lesson, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == CourseProject.Id, ct);
            var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
            if (lang is null || !lang.ListedIn(project)) return Results.NotFound(new { error = "not_found" });
            if (!lang.OpenIn(project)) return Results.Json(new { error = "language_closed" }, statusCode: 403);
            var cards = await Cards(db, lesson, ct);
            if (cards.Count == 0) return Results.NotFound(new { error = "lesson_not_found" });

            var done = await DoneAsync(db, cards, language, ct);
            var answered = await AnsweredAsync(db, cards, language, user.Id, ct);
            var skips = await db.Skips.AsNoTracking().Where(s => s.UserId == user.Id && s.LanguageCode == language)
                .ToDictionaryAsync(s => s.UnitId, s => s.SkippedAt, ct);
            var open = cards.Where(c => !done.Contains(c.Card.Id) && !answered.Contains(c.Card.UnitId)).ToList();
            var fresh = open.Where(c => !skips.ContainsKey(c.Card.UnitId)).ToList();
            var pick = fresh.FirstOrDefault();
            var repeated = false;
            if (pick is null)       // finite le altre, si ripropongono le saltate: dalla meno recente, così saltandola di nuovo passa in fondo
            {
                pick = open.OrderBy(c => skips[c.Card.UnitId]).ThenBy(c => c.Card.Position).FirstOrDefault();
                repeated = pick is not null;
            }
            if (pick is null)
                return Results.Ok(new { unit = (object?)null, approved = Array.Empty<object>(), proposals = Array.Empty<object>(), remaining = 0, finished = true, card = (object?)null });

            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == pick.Card.UnitId, ct);
            var pending = await db.Proposals.AsNoTracking()
                .Where(p => p.UnitId == unit.Id && p.LanguageCode == language && p.Status == ProposalStatus.Pending && p.AuthorId != user.Id)
                .Select(p => new
                {
                    p.Id, p.Text, p.Place, FromApp = p.Origin == ProposalOrigin.Import,
                    Supports = db.Supports.Count(s => s.ProposalId == p.Id),
                    SupportedByMe = db.Supports.Any(s => s.ProposalId == p.Id && s.UserId == user.Id),
                }).OrderByDescending(p => p.Supports).ThenBy(p => p.Text).ToListAsync(ct);
            var approved = await db.Proposals.AsNoTracking()
                .Where(p => p.UnitId == unit.Id && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
                .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text).Select(p => new { p.Id, p.Text, p.Place, Wikimedia = p.License == FormLicenses.CcBySa }).ToListAsync(ct);
            var forms = pick.HasFields ? await CourseView.FormsAsync(db, pending.Select(p => p.Id).Concat(approved.Select(a => a.Id)), ct) : [];
            var known = pick.Card.WordUnitId is { } word && pick.Card.WordUnitId != pick.Card.UnitId
                ? (await CourseView.WordFormsAsync(db, word, language, ct)).Select(f => (object)new { text = f.Text, place = f.Place }).ToList() : [];

            return Results.Ok(new
            {
                unit = new
                {
                    id = unit.Id, text = unit.Text, context = unit.Context, section = pick.Card.Theme, note = unit.Note,
                    sectionName = pick.Card.Theme, screen = unit.Screen, maxLength = unit.MaxLength,
                },
                approved = approved.Select(a => new { text = a.Text, place = a.Place, wikimedia = a.Wikimedia, forms = CourseView.FormsDto(pick, forms.GetValueOrDefault(a.Id)) }),
                proposals = pending.Select(p => new
                {
                    id = p.Id, text = p.Text, place = p.Place, fromApp = p.FromApp, supports = p.Supports, supportedByMe = p.SupportedByMe,
                    forms = CourseView.FormsDto(pick, forms.GetValueOrDefault(p.Id)),
                }),
                remaining = fresh.Count, finished = false, repeatedSkipped = repeated,
                card = CourseView.CardDto(pick, await CourseView.BaseVerbAsync(db, pick.Card, language, ct), known),
            });
        });

        // Una scheda compilata: una sola proposta con le sue forme.
        app.MapPost("/v1/course/cards/{unitId:guid}/proposals", async (Guid unitId, CardProposalRequest req, HttpContext ctx,
            AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var card = await CourseView.ByUnitAsync(db, unitId, ct);
            if (card is null) return Results.NotFound(new { error = "not_found" });
            // Una parola che non cambia e una frase hanno una risposta sola: la via di sempre.
            if (!card.HasFields) return Results.Json(new { error = "no_fields" }, statusCode: 422);

            var now = clock.GetUtcNow();
            var (unit, lang, project, refused) = await TranslateEndpoints.Preflight(db, unitId, req.Language, user!, now, ct);
            if (refused is not null) return refused;
            var check = CourseRules.Check(card.Card.Kind, unit!.Text, card.Keys, req.Forms);
            if (!check.Ok) return Results.Json(new { error = "invalid_forms", errors = check.Errors }, statusCode: 422);
            var (place, bad) = TranslateEndpoints.ResolvePlace(project!.AllowsVariants, req.Comune, null);
            if (bad is not null) return bad;
            if (PlaceLanguage.Mismatch(place, lang!.Code) is { } mismatch) return mismatch;

            var lower = check.Summary.ToLower();
            var lowerPlace = place?.ToLower();
            var duplicate = await db.Proposals.AsNoTracking().Where(p => p.UnitId == unitId && p.LanguageCode == lang!.Code
                && p.Text.ToLower() == lower && (p.Place == null ? lowerPlace == null : p.Place.ToLower() == lowerPlace)
                && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved))
                .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            if (duplicate is not null) return Results.Json(new { error = "already_proposed", proposalId = duplicate }, statusCode: 409);

            var proposal = TranslateEndpoints.NewProposal(db, new TranslateEndpoints.Draft(unitId, lang!.Code, project.AllowsVariants, check.Summary, place,
                CourseView.Flat(check.Warnings)), user!.Id, now);
            db.ProposalForms.AddRange(check.Forms.Select(f => new ProposalForm { ProposalId = proposal.Id, Key = f.Key, Text = f.Value }));
            await db.SaveChangesAsync(ct);
            return Results.Json(new { id = proposal.Id, warnings = check.Warnings }, statusCode: 201);
        }).CountSubmission("parole").OnePerUser();
    }

    /// <summary>Le schede delle lezioni, nell'ordine, con i campi; fuori quelle la cui unità è spenta.</summary>
    internal static async Task<List<CardInfo>> Cards(LimbasDb db, int? lesson, CancellationToken ct)
    {
        var cards = await db.CourseCards.AsNoTracking().Where(c => (lesson == null || c.Lesson == lesson) && db.Units.Any(u => u.Id == c.UnitId && u.Active))
            .OrderBy(c => c.Lesson).ThenBy(c => c.Position).ToListAsync(ct);
        var ids = cards.Select(c => c.Id).ToList();
        var fields = (await db.CourseFields.AsNoTracking().Where(f => ids.Contains(f.CardId)).OrderBy(f => f.Position).ToListAsync(ct)).ToLookup(f => f.CardId);
        return cards.Select(c => new CardInfo(c, fields[c.Id].ToList())).ToList();
    }

    /// <summary>
    /// Le schede fatte in una lingua: una proposta approvata completa (tutti i campi pieni) o, senza campi, una proposta approvata.
    /// </summary>
    internal static async Task<HashSet<Guid>> DoneAsync(LimbasDb db, IReadOnlyList<CardInfo> cards, string language, CancellationToken ct)
    {
        var units = cards.Select(c => c.Card.UnitId).ToList();
        var approved = await db.Proposals.AsNoTracking().Where(p => units.Contains(p.UnitId) && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
            .Select(p => new { p.Id, p.UnitId }).ToListAsync(ct);
        var ids = approved.Select(p => p.Id).ToList();
        var filled = (await db.ProposalForms.AsNoTracking().Where(f => ids.Contains(f.ProposalId)).Select(f => new { f.ProposalId, f.Key }).ToListAsync(ct))
            .ToLookup(f => f.ProposalId, f => f.Key);
        var byUnit = approved.ToLookup(p => p.UnitId);
        return cards.Where(c => c.HasFields ? byUnit[c.Card.UnitId].Any(p => CourseRules.IsComplete(c.Keys, filled[p.Id])) : byUnit[c.Card.UnitId].Any())
            .Select(c => c.Card.Id).ToHashSet();
    }

    /// <summary>
    /// Le schede (per unità) a cui questa persona ha già risposto: una sua proposta in attesa o approvata, un «Va bene così» a una proposta
    /// viva, una sua proposta corretta da un curatore e approvata. Come nelle parole: ciò che si è già detto non si chiede due volte.
    /// </summary>
    internal static async Task<HashSet<Guid>> AnsweredAsync(LimbasDb db, IReadOnlyList<CardInfo> cards, string language, Guid userId, CancellationToken ct)
    {
        var units = cards.Select(c => c.Card.UnitId).ToList();
        var own = await db.Proposals.AsNoTracking().Where(p => units.Contains(p.UnitId) && p.LanguageCode == language && p.AuthorId == userId
            && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved)).Select(p => p.UnitId).ToListAsync(ct);
        var supported = await (from s in db.Supports.AsNoTracking()
                               join p in db.Proposals on s.ProposalId equals p.Id
                               where s.UserId == userId && units.Contains(p.UnitId) && p.LanguageCode == language
                                     && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)
                               select p.UnitId).ToListAsync(ct);
        var corrected = await (from c in db.Proposals.AsNoTracking()
                               join o in db.Proposals on c.OriginalProposalId equals (Guid?)o.Id
                               where units.Contains(c.UnitId) && c.LanguageCode == language && c.Status == ProposalStatus.Approved && o.AuthorId == userId
                               select c.UnitId).ToListAsync(ct);
        return own.Concat(supported).Concat(corrected).ToHashSet();
    }
}
