// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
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
    public record Meaning(Guid Id, string Category, string? Example, string? Text = null);

    public static void MapWords(this IEndpointRouteBuilder app)
    {
        // I suggerimenti del modulo: parole italiane dell'archivio che ci sono davvero (accese). Una parola in attesa non compare.
        app.MapGet("/v1/words/suggest", async (string? q, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            var text = TextRules.Normalize(q?.Trim() ?? "").ToLowerInvariant();
            if (text.Length < 2 || text.Length > TextRules.MaxWordLength) return Results.BadRequest(new { error = "invalid_query" });
            var pattern = PublicEndpoints.Fold(text).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var found = await db.Units.FromSqlInterpolated($"""SELECT * FROM limbas.units WHERE "ProjectId" = {ArchiveId} AND unaccent(lower("Text")) LIKE {pattern}""")
                .AsNoTracking().Where(u => u.Active)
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
        }).LimitBody(BodyLimits.Voice).CountSubmission("parola").OnePerUser();
    }

    private static Guid ArchiveId => PublicEndpoints.ArchiveId;

    /// <summary>L'elenco ha «nome m» e «nome f»: il modulo dice «nome».</summary>
    private static bool SameCategory(string context, string category) => context == category || (category == "nome" && context.StartsWith("nome", StringComparison.Ordinal));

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
            if (PlaceLanguage.Mismatch(place, lang.Code) is { } mismatch) return No(mismatch);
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

            // La parola si confronta senza accenti e maiuscole (come la pagina): «eta» è «età». Se una è identica, vince.
            var folded = PublicEndpoints.Fold(italian);
            var cands = await db.Units.FromSqlInterpolated($"""SELECT * FROM limbas.units WHERE "ProjectId" = {ArchiveId} AND unaccent(lower("Text")) = {folded}""")
                .AsNoTracking().Select(u => new { u.Id, u.Text, u.Context, u.Active, u.AddedByPeople }).ToListAsync(ct);
            var exact = cands.Where(u => u.Text.ToLowerInvariant() == italian).ToList();
            if (exact.Count > 0) cands = exact;
            var live = cands.Where(u => u.Active).ToList();
            var newMeaning = Field("newMeaning") == "true";
            Guid? unit = null;
            if (Guid.TryParse(Field("unitId"), out var wanted))
            {
                // L'unità scelta dalla pagina: una parola accesa dell'archivio che, senza accenti, è questa.
                var chosen = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == wanted && u.ProjectId == ArchiveId && u.Active, ct);
                if (chosen is null || PublicEndpoints.Fold(chosen.Text) != folded) return No(Results.Json(new { error = "invalid_text", errors = new[] { "unitId" } }, statusCode: 422));
                if (!newMeaning) unit = chosen.Id;
            }
            if (newMeaning)
            {
                // «Intendo un altro significato»: serve dire che parola è e cosa vuol dire, perché il curatore la distingua dalle altre.
                if (meaning is null) return No(Bad("meaning"));
                if (category.Length == 0) return No(Bad("category"));
                var same = live.Where(u => SameCategory(u.Context, category)).OrderBy(u => u.Context).FirstOrDefault();
                if (same is not null) unit = same.Id;
            }
            else if (unit is null && live.Count > 1)
                return No(Results.Json(new
                {
                    error = "meaning_required",
                    meanings = live.OrderBy(u => u.Text).ThenBy(u => u.Context).Select(u => new Meaning(u.Id, u.Context, Examples.Find(u.Text, u.Context), u.Text)),
                }, statusCode: 409));
            else if (unit is null && live.Count == 1) unit = live[0].Id;

            if (unit is null)
            {
                // Nessuna parola accesa: una uguale in attesa, o una dell'elenco spenta (si riprende: da qui passa dal curatore), oppure nuova.
                var waiting = cands.Where(u => !u.Active && (category.Length == 0 || SameCategory(u.Context, category))).OrderBy(u => u.Context).ToList();
                if (waiting.Count == 1 || (waiting.Count > 1 && category.Length == 0)) unit = waiting[0].Id;
                else
                {
                    if (category.Length == 0) return No(Bad("category"));
                    unit = await EnsureUnit(db, ArchiveId, italian, category, ct);
                }
                // Una parola dell'elenco spenta diventa «aggiunta da una persona»: spenta finché non ha una forma approvata, e il caricamento non la tocca più.
                await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE limbas.units SET "AddedByPeople" = TRUE WHERE "Id" = {unit.Value} AND NOT "Active" AND NOT "AddedByPeople" """, ct);
            }
            unitId = unit.Value;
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
