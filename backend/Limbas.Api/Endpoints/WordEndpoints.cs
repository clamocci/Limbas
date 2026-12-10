// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// «Aggiungi una parola»: una parola che su Limbas non c'è. Tre casi, e li decide il server:
/// la parola italiana c'è già (la forma si aggiunge a quella), la parola italiana è nuova (entrano lei e la forma, in attesa),
/// in italiano non c'è una parola uguale (nasce un'unità del progetto `locali`, con cosa vuol dire).
/// Niente è pubblico finché un curatore non approva: l'unità nuova nasce spenta e il database la accende con la prima forma approvata.
/// </summary>
public static class WordEndpoints
{
    public record Meaning(Guid Id, string Category, string? Example);

    public static void MapWords(this IEndpointRouteBuilder app)
    {
        // I suggerimenti del modulo: parole italiane dell'archivio che ci sono davvero (accese). Una parola in attesa non compare.
        app.MapGet("/v1/words/suggest", async (string? q, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            var text = TextRules.Normalize(q?.Trim() ?? "").ToLowerInvariant();
            if (text.Length < 2 || text.Length > TextRules.MaxWordLength) return Results.BadRequest(new { error = "invalid_query" });
            var pattern = text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var found = await db.Units.AsNoTracking()
                .Where(u => u.ProjectId == ArchiveId && u.Active && EF.Functions.ILike(u.Text, pattern))
                .OrderBy(u => u.Text.Length).ThenBy(u => u.Text).ThenBy(u => u.Context).Take(30)
                .Select(u => new { u.Id, u.Text, u.Context }).ToListAsync(ct);
            PublicEndpoints.Cache(ctx);
            var words = found.GroupBy(u => u.Text).Take(8)
                .Select(g => new { text = g.Key, meanings = g.Select(u => new Meaning(u.Id, u.Context, g.Count() > 1 ? Examples.Find(u.Text, u.Context) : null)).ToList() });
            return Results.Ok(new { words });
        }).RequireRateLimiting(PublicEndpoints.Policy);

        app.MapPost("/v1/words", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var (form, bad) = await VoiceEndpoints.ReadVoiceForm(ctx, ct);
            if (bad is not null) return bad;
            var hasVoice = form!.Files.GetFile("audio") is not null;
            // Lo stesso tetto delle voci: conta ogni tentativo con la voce, prima di leggere il file.
            if (hasVoice && !uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);

            var now = clock.GetUtcNow();
            var (draft, meaning, refused) = await Prepare(db, form, user!, now, hasVoice, ct);
            if (refused is not null) return refused;

            void Also(Proposal proposal)
            {
                if (meaning is not null) db.WordDetails.Add(new WordDetail { ProposalId = proposal.Id, Meaning = meaning });
            }

            IResult result;
            if (hasVoice)
                result = await VoiceEndpoints.SaveWithVoice(form, user!, _ => Task.FromResult<(TranslateEndpoints.Draft?, IResult?)>((draft, null)), Also, db, clock, store, converter, ct);
            else
            {
                // Sotto il blocco dell'unità: due invii insieme della stessa forma ne lasciano una sola.
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {draft!.UnitId} FOR UPDATE", ct);
                var lower = draft.Text.ToLower();
                var lowerPlace = draft.Place?.ToLower();
                var duplicate = await db.Proposals.AsNoTracking().Where(p => p.UnitId == draft.UnitId && p.LanguageCode == draft.Language
                    && p.Text.ToLower() == lower && (p.Place == null ? lowerPlace == null : p.Place.ToLower() == lowerPlace)
                    && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved))
                    .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
                if (duplicate is not null) return Results.Json(new { error = "already_proposed" }, statusCode: 409);
                var saved = TranslateEndpoints.NewProposal(db, draft, user!.Id, now);
                Also(saved);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                result = Results.Json(new { id = saved.Id, warnings = draft.Warnings }, statusCode: 201);
            }
            return result;
        });
    }

    private static Guid ArchiveId => PublicEndpoints.ArchiveId;

    private static IResult Bad(params string[] errors) => Results.Json(new { error = "invalid_text", errors }, statusCode: 422);

    /// <summary>
    /// Controlla il modulo e trova (o prepara) l'unità. Restituisce la bozza della proposta e cosa vuol dire.
    /// Una parola italiana che esiste e non è accesa (nessuna forma approvata) è «in attesa»: la forma si aggiunge a quella, senza doppioni.
    /// </summary>
    private static async Task<(TranslateEndpoints.Draft?, string?, IResult?)> Prepare(LimbasDb db, IFormCollection form, User user, DateTimeOffset now, bool hasVoice, CancellationToken ct)
    {
        static (TranslateEndpoints.Draft?, string?, IResult?) No(IResult why) => (null, null, why);
        string Field(string name) => form[name].ToString().Replace("\r\n", "\n").Trim();

        var language = Field("language");
        var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
        var archive = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == ArchiveId, ct);
        if (lang is null || !lang.ListedIn(archive)) return No(Results.NotFound(new { error = "not_found" }));
        if (!lang.OpenIn(archive)) return No(Results.Json(new { error = "language_closed" }, statusCode: 403));
        if (await db.Proposals.CountAsync(p => p.AuthorId == user.Id && p.CreatedAt > now.AddHours(-1), ct) >= TranslateEndpoints.MaxProposalsPerHour)
            return No(Results.Json(new { error = "too_many_requests" }, statusCode: 429));

        var check = TextRules.CheckWord("", Field("text"));
        if (!check.Ok) return No(Bad([.. check.Errors]));
        string? place = null;
        if (Field("comune") is { Length: > 0 } c)
        {
            place = Comuni.Find(c)?.Name;
            if (place is null) return No(Bad("comune"));
        }
        // La voce serve a ritrovare dove si dice così: senza il paese non passa (e non resta niente in giro per un invio rifiutato).
        if (hasVoice && place is null) return No(Bad("comune_required"));
        var meaning = Field("meaning") is { Length: > 0 } m ? TextRules.Normalize(m) : null;
        if (meaning is not null && !PhraseEndpoints.Fits(meaning, WordProjects.MeaningMax)) return No(Bad("meaning"));
        var category = Field("category").ToLowerInvariant();
        if (category.Length > 0 && !WordProjects.Categories.Contains(category)) return No(Bad("category"));

        Guid unitId;
        if (Field("none") == "true")
        {
            // In italiano non c'è una parola uguale: la spiegazione è obbligatoria, e la forma è il titolo.
            if (meaning is null) return No(Bad("meaning"));
            if (category.Length == 0) return No(Bad("category"));
            var unit = await EnsureUnit(db, WordProjects.LocalId, check.Normalized.ToLowerInvariant(), category, ct);
            unitId = unit;
        }
        else
        {
            var italian = TextRules.Normalize(Field("italian")).ToLowerInvariant();
            if (italian.Length == 0) return No(Bad("italian"));
            if (TextRules.CheckWord("", italian) is { Ok: false } badWord) return No(Bad([.. badWord.Errors.Select(e => "italian_" + e)]));

            var known = await db.Units.AsNoTracking().Where(u => u.ProjectId == ArchiveId && u.Text.ToLower() == italian)
                .Select(u => new { u.Id, u.Context, u.Active, u.AddedByPeople }).ToListAsync(ct);
            var live = known.Where(u => u.Active).ToList();
            Guid? picked = Guid.TryParse(Field("unitId"), out var wanted) ? wanted : null;
            if (live.Count > 0)
            {
                // Con più significati serve quello scelto.
                if (picked is not null && live.All(u => u.Id != picked)) return No(Results.Json(new { error = "invalid_text", errors = new[] { "unitId" } }, statusCode: 422));
                if (picked is null && live.Count > 1)
                    return No(Results.Json(new
                    {
                        error = "meaning_required",
                        meanings = live.OrderBy(u => u.Context).Select(u => new Meaning(u.Id, u.Context, Examples.Find(italian, u.Context))),
                    }, statusCode: 409));
                unitId = picked ?? live[0].Id;
            }
            else
            {
                // Una parola uguale in attesa: la forma si aggiunge a quella (se dice che parola è, quella con la stessa categoria).
                var waiting = known.Where(u => u.AddedByPeople && (category.Length == 0 || u.Context == category)).ToList();
                if (waiting.Count == 1 || (waiting.Count > 1 && category.Length == 0)) unitId = waiting.OrderBy(u => u.Context).First().Id;
                else
                {
                    if (category.Length == 0) return No(Bad("category"));
                    // Una parola dell'elenco spenta (tolta dall'elenco) non si riporta in vita da qui.
                    if (known.Any(u => !u.AddedByPeople && u.Context == category)) return No(Bad("italian"));
                    unitId = await EnsureUnit(db, ArchiveId, italian, category, ct);
                }
            }
        }
        return (new TranslateEndpoints.Draft(unitId, lang.Code, true, check.Normalized, place, check.Warnings), meaning, null);
    }

    /// <summary>
    /// L'unità nuova (spenta, «aggiunta da una persona»), o quella che c'è già. Due invii insieme della stessa parola nuova trovano la stessa unità:
    /// l'inserimento ignora il conflitto sull'unicità e poi si legge.
    /// </summary>
    private static async Task<Guid> EnsureUnit(LimbasDb db, Guid projectId, string text, string category, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var section = WordLoader.SectionOf(category);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO limbas.units ("Id", "ProjectId", "Text", "Context", "Section", "Priority", "Active", "Core", "AddedByPeople")
            VALUES ({id}, {projectId}, {text}, {category}, {section}, 0, FALSE, FALSE, TRUE)
            ON CONFLICT DO NOTHING
            """, ct);
        return await db.Units.AsNoTracking().Where(u => u.ProjectId == projectId && u.Text == text && u.Context == category).Select(u => u.Id).SingleAsync(ct);
    }
}
