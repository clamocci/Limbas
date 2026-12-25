// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// La revisione dei contributi di «Cultura»: la decide il curatore della lingua del contributo (come per le proposte), mai chi l'ha inserito.
/// Coda, dettaglio, approva (con le correzioni a testo, traduzione, argomenti e autore; l'unione con un autore esistente è sempre un gesto esplicito),
/// rifiuta e toglie con un motivo che arriva a chi ha inserito, segnalazioni di ciò che è già pubblico. Ogni decisione resta nel registro dello staff.
/// </summary>
public static class ReviewCultureEndpoints
{
    public record ApproveAuthorIn(string? Name, string? Place, int? Born, bool? BornApprox, int? Died, string? Bio, string? BioBy, bool? ShowBio);
    /// <summary>Le correzioni del curatore: ciò che manca resta com'era. `MergeInto` mette la poesia su un autore già pubblico.</summary>
    public record ApproveCultureRequest(string? Title, string? Place, string? When, List<string>? Topics, List<VerseIn>? Verses, List<RiddleIn>? Riddles,
        ApproveAuthorIn? Author, Guid? MergeInto, string? Note = null, Guid? ReadingId = null, bool? ReadingApproved = null, string? ReadingReason = null, DateTimeOffset? UpdatedAt = null);
    public record DecisionRequest(string? Reason);
    /// <summary>Una riga corretta: si riconosce da ruolo e posizione. Ciò che manca resta com'era; righe non se ne aggiungono né se ne tolgono.</summary>
    public record LineFix(string? Role, int Position, string? Text, string? Translation, string? Answer, string? AnswerTranslation);
    public record CorrectCultureRequest(string? Title, string? Place, string? Note, List<string>? Topics, List<LineFix>? Lines);

    public static void MapReviewCulture(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/review/culture", async (string language, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;
            var rows = await db.CultureItems.AsNoTracking().Where(i => i.LanguageCode == language && i.Status == CultureStatus.Pending)
                .OrderBy(i => i.SubmittedAt).ThenBy(i => i.Id).ToListAsync(ct);
            var people = await CultureQueries.Submitters(db, rows, ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new
            {
                remaining = rows.Count,
                items = rows.Select(i => new
                {
                    id = i.Id, kind = i.Kind, title = i.Title, place = i.Place, submittedAt = i.SubmittedAt, mine = i.SubmittedBy == user!.Id,
                    by = people.TryGetValue(i.SubmittedBy ?? Guid.Empty, out var p) ? Display(p) : "una persona",
                }),
            });
        });

        app.MapGet("/v1/review/culture/reports", async (string language, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Curator(ctx, auth, db, language, ct, adminToo: true);
            if (error is not null) return error;
            var open = await (from r in db.CultureReports.AsNoTracking()
                              join i in db.CultureItems.AsNoTracking() on r.ItemId equals i.Id
                              where r.ClosedAt == null && i.LanguageCode == language && i.Status == CultureStatus.Approved && i.Active
                              orderby r.CreatedAt
                              select new { r.ItemId, i.Title, i.Kind, r.Reason, r.Note, r.CreatedAt }).ToListAsync(ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            // Una voce per elemento, senza dire chi ha segnalato.
            return Results.Ok(new
            {
                items = open.GroupBy(r => r.ItemId).Select(g => new
                {
                    id = g.Key, title = g.First().Title, kind = g.First().Kind, items = g.Select(r => new { reason = r.Reason, note = r.Note, at = r.CreatedAt }),
                }),
            });
        });

        app.MapGet("/v1/review/culture/{id}", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, item) = await Load(id, ctx, auth, db, ct);
            if (error is not null) return error;
            // Ritirato da chi l'aveva inserito: non lo rilegge più nessun altro.
            if (item!.Status == CultureStatus.Withdrawn && item.SubmittedBy != user!.Id) return Results.NotFound(new { error = "not_found" });
            var year = CultureContributionForm.Year(clock);
            var language = await db.Languages.AsNoTracking().Where(l => l.Code == item!.LanguageCode).Select(l => l.Name).SingleAsync(ct);
            var detail = await CultureEndpoints.BuildDetail(db, item!, language, year, ct);
            var people = await CultureQueries.Submitters(db, [item!], ct);
            var author = item!.AuthorId is { } authorId ? await db.CultureAuthors.AsNoTracking().SingleOrDefaultAsync(a => a.Id == authorId, ct) : null;
            object? authorView = null;
            if (author is not null)
            {
                var visible = await CultureContributionEndpoints.IsVisible(db, author.Id, ct);
                var same = await db.CultureAuthors.AsNoTracking().Where(a => a.NameKey == author.NameKey && a.Id != author.Id).OrderBy(a => a.PlaceKey).ThenBy(a => a.BornYear).ToListAsync(ct);
                var counts = await db.CultureItems.AsNoTracking().Where(i => i.Active && i.Status == CultureStatus.Approved && i.AuthorId != null && same.Select(a => a.Id).Contains(i.AuthorId.Value))
                    .GroupBy(i => i.AuthorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
                authorView = new
                {
                    id = author.Id, name = author.Name, place = author.Place, born = author.BornYear, bornApprox = author.BornApprox, died = author.DiedYear,
                    bio = author.Bio, bioBy = author.BioBy, showBio = author.ShowBio, isNew = !visible,
                    sameName = same.Select(a => new { id = a.Id, name = a.Name, place = a.Place, born = a.BornYear, died = a.DiedYear, poemCount = counts.GetValueOrDefault(a.Id), visible = counts.GetValueOrDefault(a.Id) > 0 }),
                };
            }
            ctx.Response.Headers.CacheControl = "private, no-store";
            var reading = await db.CultureReadings.AsNoTracking().Where(r => r.ItemId == id && (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved))
                .Select(r => new { id = r.Id, seconds = r.DurationMs / 1000.0, status = r.Status.ToString().ToLower(), otherSpeaker = r.OtherSpeaker, consentAt = r.ConsentAt, consentVersion = r.ConsentVersion })
                .FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                // Un pezzo dei file tolto dallo staff resta «approved» nel database (vincolo): qui si dice com'è davvero.
                reading, item = detail, status = RemovedImported(item) ? CultureStatus.Removed : item.Status, reason = item.DecisionNote, mine = item.SubmittedBy == user!.Id,
                by = people.TryGetValue(item.SubmittedBy ?? Guid.Empty, out var p) ? Display(p) : "una persona",
                submittedAt = item.SubmittedAt, publishedAt = PublishedAt(item), relation = item.AuthorRelation, relationWord = item.RelationWord,
                consentAt = item.RightsConsentAt, consentVersion = item.RightsConsentVersion, showBio = item.ShowBio,
                rights = detail.Rights, author = authorView,
                openReports = await db.CultureReports.CountAsync(r => r.ItemId == id && r.ClosedAt == null, ct),
                // Da rimandare con «Approva»: dice quale versione del testo si è letta.
                updatedAt = item.UpdatedAt,
            });
        });

        app.MapPost("/v1/review/culture/{id}/approve", async (string id, ApproveCultureRequest? req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IMemoryCache cache, AudioStore store, CancellationToken ct) =>
        {
            var (user, error, peek) = await Load(id, ctx, auth, db, ct);
            if (error is not null) return error;
            if (peek!.SubmittedBy == user!.Id) return Results.Json(new { error = "own_contribution" }, statusCode: 403);
            var now = clock.GetUtcNow();
            var year = CultureContributionForm.Year(clock);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = {id} FOR UPDATE", ct);
            var item = await db.CultureItems.SingleAsync(i => i.Id == id, ct);
            if (item.Status != CultureStatus.Pending) return Results.Json(new { error = "already_decided" }, statusCode: 409);
            // Si approva il testo che si è letto: se chi l'ha inserito l'ha cambiato nel frattempo, va riletto.
            if (req?.UpdatedAt != item.UpdatedAt) return Results.Json(new { error = "contribution_changed" }, statusCode: 409);
            // La registrazione si decide insieme al testo, e proprio quella che il curatore ha ascoltato.
            var reading = await db.CultureReadings.SingleOrDefaultAsync(r => r.ItemId == id && r.Status == RecordingStatus.Pending, ct);
            string? readingFile = null;
            if (reading is not null)
            {
                if (req?.ReadingId is null || req.ReadingApproved is null) return Results.Json(new { error = "reading_undecided" }, statusCode: 409);
                if (req.ReadingId != reading.Id) return Results.Json(new { error = "reading_changed" }, statusCode: 409);
                var why = Reason(req.ReadingReason);
                if (req.ReadingApproved == false && why is null) return Results.Json(new { error = "reason_required" }, statusCode: 400);
                reading.Status = req.ReadingApproved.Value ? RecordingStatus.Approved : RecordingStatus.Rejected;
                reading.DecidedById = user.Id;
                reading.DecidedAt = now;
                if (req.ReadingApproved == false) { reading.Reason = why; readingFile = reading.FileName; reading.FileName = null; }
            }
            else if (req?.ReadingId is not null) return Results.Json(new { error = "reading_changed" }, statusCode: 409);
            var oldAuthor = item.AuthorId;
            var refused = await Correct(db, item, req!, now, year, ct);
            if (refused is not null) return refused;

            item.Status = CultureStatus.Approved;
            item.Active = true;
            item.DecidedBy = user.Id;
            item.DecidedAt = now;
            item.DecisionNote = null;
            // Da qui è «l'ultimo arrivato»: l'ordine dei più recenti conta dall'approvazione.
            item.LoadedAt = now;
            item.UpdatedAt = now;
            db.Record(now, user.Id, StaffActionKinds.CultureApproved, language: item.LanguageCode,
                detail: Described(item) + (reading is null ? "" : reading.Status == RecordingStatus.Approved ? ", con la registrazione" : ", senza la registrazione"));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Json(new { error = "author_exists" }, statusCode: 409);
            }
            if (oldAuthor is { } old && old != item.AuthorId) await CultureContributionEndpoints.DropIfOrphan(db, old, ct);
            await tx.CommitAsync(ct);
            store.Delete(readingFile);
            CultureEndpoints.Forget(cache, clock);
            return Results.NoContent();
        });

        app.MapPost("/v1/review/culture/{id}/reject", async (string id, DecisionRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var (user, error, peek) = await Load(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var reason = Reason(req.Reason);
            if (reason is null) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            if (peek!.SubmittedBy == user!.Id) return Results.Json(new { error = "own_contribution" }, statusCode: 403);
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.CultureItems.Where(i => i.Id == id && i.Status == CultureStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, CultureStatus.Rejected).SetProperty(i => i.Active, false).SetProperty(i => i.DecisionNote, reason)
                    .SetProperty(i => i.DecidedBy, user.Id).SetProperty(i => i.DecidedAt, now).SetProperty(i => i.UpdatedAt, now), ct);
            if (changed == 0) return Results.Json(new { error = "already_decided" }, statusCode: 409);
            var files = await CultureReadingEndpoints.CloseAsync(db, id, RecordingStatus.Rejected, now, ct, user.Id, reason);
            db.Record(now, user.Id, StaffActionKinds.CultureRejected, language: peek.LanguageCode, detail: Described(peek), reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            foreach (var file in files) store.Delete(file);
            return Results.NoContent();
        });

        // Un elemento già pubblico che non doveva esserlo: si toglie con un motivo, chi l'ha inserito lo legge. Anche i pezzi dei file.
        app.MapPost("/v1/review/culture/{id}/remove", async (string id, DecisionRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IMemoryCache cache, AudioStore store, CancellationToken ct) =>
        {
            var (user, error, peek) = await Load(id, ctx, auth, db, ct, adminToo: true);
            if (error is not null) return error;
            var reason = Reason(req.Reason);
            if (reason is null) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            var now = clock.GetUtcNow();
            // Il database ammette lo stato «removed» solo per i contributi. Un pezzo dei file si spegne e tiene il motivo:
            // è il motivo a dire al caricamento successivo di non riaccenderlo (CultureLoader).
            var status = CultureContributions.IsContribution(peek!.SourceFile) ? CultureStatus.Removed : CultureStatus.Approved;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.CultureItems.Where(i => i.Id == id && i.Status == CultureStatus.Approved && i.Active)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, status).SetProperty(i => i.Active, false).SetProperty(i => i.DecisionNote, reason)
                    .SetProperty(i => i.DecidedBy, user!.Id).SetProperty(i => i.DecidedAt, now).SetProperty(i => i.UpdatedAt, now), ct);
            if (changed == 0) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            await db.CultureReports.Where(r => r.ItemId == id && r.ClosedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user!.Id).SetProperty(r => r.Outcome, "removed"), ct);
            var files = await CultureReadingEndpoints.CloseAsync(db, id, RecordingStatus.Removed, now, ct, user!.Id, reason,
                keepFiles: !user.IsAdmin && !await db.CultureReadings.AnyAsync(r => r.ItemId == id && r.AuthorId == user.Id, ct));
            db.Record(now, user!.Id, StaffActionKinds.CultureRemoved, language: peek.LanguageCode, detail: Described(peek), reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            foreach (var file in files) store.Delete(file);
            CultureEndpoints.Forget(cache, clock);
            return Results.NoContent();
        }).LimitRemovals();

        // «Correggi…» di un elemento segnalato: resta sul sito, con i testi giusti, e le segnalazioni si chiudono. Come per l'approvazione,
        // decide un curatore della lingua che non l'ha inserito. Le curiosità (schede e introduzione) si correggono nei file.
        app.MapPost("/v1/review/culture/{id}/correct", async (string id, CorrectCultureRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error, peek) = await Load(id, ctx, auth, db, ct);
            if (error is not null) return error;
            if (peek!.SubmittedBy == user!.Id) return Results.Json(new { error = "own_contribution" }, statusCode: 403);
            if (peek.Kind == CultureKinds.Curiosity) return Results.Json(new { error = "not_correctable" }, statusCode: 422);
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = {id} FOR UPDATE", ct);
            var item = await db.CultureItems.SingleAsync(i => i.Id == id, ct);
            if (item.Status != CultureStatus.Approved || !item.Active) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            var closed = await db.CultureReports.Where(r => r.ItemId == id && r.ClosedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user.Id).SetProperty(r => r.Outcome, "kept"), ct);
            if (closed == 0) return Results.Json(new { error = "already_closed" }, statusCode: 409);
            var refused = await Fix(db, item, req, ct);
            if (refused is not null) return refused;     // la transazione si annulla: le segnalazioni restano aperte

            item.CorrectedAt = now;
            item.UpdatedAt = now;
            db.Record(now, user.Id, StaffActionKinds.CultureCorrected, language: item.LanguageCode, detail: Described(item));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            CultureEndpoints.Forget(cache, clock);
            return Results.NoContent();
        });

        // «Lascia com'è»: chiude tutte le segnalazioni aperte su quell'elemento.
        app.MapPost("/v1/review/culture/{id}/reports/close", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, item) = await Load(id, ctx, auth, db, ct, adminToo: true);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var closed = await db.CultureReports.Where(r => r.ItemId == id && r.ClosedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user!.Id).SetProperty(r => r.Outcome, "kept"), ct);
            if (closed == 0) return Results.Json(new { error = "already_closed" }, statusCode: 409);
            db.Record(now, user!.Id, StaffActionKinds.CultureReportsClosed, language: item!.LanguageCode, detail: $"{closed}|{Described(item)}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Da quando è sul sito: un contributo dall'approvazione, un pezzo dei file dal caricamento.</summary>
    private static DateTimeOffset PublishedAt(CultureItem i) => CultureContributions.IsContribution(i.SourceFile) ? i.DecidedAt ?? i.LoadedAt : i.LoadedAt;

    /// <summary>
    /// Scrive le sole correzioni arrivate, controllando solo ciò che cambia: un pezzo dei file ha campi che un contributo non potrebbe avere
    /// (righe più lunghe, altri ruoli) e non per questo non si corregge. Torna la risposta da dare se qualcosa non va.
    /// </summary>
    private static async Task<IResult?> Fix(LimbasDb db, CultureItem item, CorrectCultureRequest req, CancellationToken ct)
    {
        var contribution = CultureContributions.IsContribution(item.SourceFile);
        var errors = new List<string>();
        var changed = false;

        if (req.Title is not null)
        {
            var title = CultureContributionForm.Line(req.Title, CultureContributionForm.TitleMin, contribution ? CultureContributionForm.TitleMax : 200, contribution);
            if (title is null) errors.Add("title");
            else if (title != item.Title) { item.Title = title; changed = true; }
        }
        if (req.Place is not null)
        {
            var place = string.IsNullOrWhiteSpace(req.Place) ? null : CultureContributionForm.Line(req.Place, 1, CultureContributionForm.PlaceMax, true);
            if (place is null && !string.IsNullOrWhiteSpace(req.Place)) errors.Add("place");
            else if (!SamePlace(place, item.Place))
            {
                if (PlaceLanguage.Mismatch(place, item.LanguageCode) is { } mismatch) return mismatch;
                item.Place = place;
                changed = true;
            }
        }
        if (req.Note is not null)
        {
            var note = CultureContributionForm.Paragraphs(req.Note, contribution ? CultureContributions.ExplanationMax : 1000, errors, "note");
            if (!errors.Contains("note") && note != item.Note) { item.Note = note; changed = true; }
        }

        var lines = await db.CultureLines.Where(l => l.ItemId == item.Id).ToListAsync(ct);
        var lineMax = contribution ? CultureContributionForm.LineMax : 1000;
        foreach (var fix in req.Lines ?? [])
        {
            var line = lines.SingleOrDefault(l => l.Role == fix.Role && l.Position == fix.Position);
            if (line is null) { errors.Add("lines"); break; }
            string Clean(string? value, string old, int max)
            {
                if (value is null) return old;
                var text = CultureContributionForm.Line(value, 1, max, false);
                if (text is null) errors.Add("lines");
                return text ?? old;
            }
            var text = Clean(fix.Text, line.Text, lineMax);
            var translation = Clean(fix.Translation, line.Translation, lineMax);
            var riddle = line.Role == CultureLineRoles.Riddle;
            var answer = riddle ? Clean(fix.Answer, line.Answer ?? "", contribution ? CultureContributionForm.AnswerMax : 500) : line.Answer;
            var answerTranslation = riddle ? Clean(fix.AnswerTranslation, line.AnswerTranslation ?? "", contribution ? CultureContributionForm.AnswerMax : 500) : line.AnswerTranslation;
            if ((text, translation, answer, answerTranslation) == (line.Text, line.Translation, line.Answer, line.AnswerTranslation)) continue;
            (line.Text, line.Translation, line.Answer, line.AnswerTranslation) = (text, translation, answer, answerTranslation);
            changed = true;
        }

        if (req.Topics is not null && CultureKinds.WithTopics.Contains(item.Kind))
        {
            var topics = req.Topics.Select(t => t?.Trim() ?? "").Distinct().ToList();
            if (topics.Count is < 1 or > CultureTopics.MaxPerItem || topics.Any(t => !CultureTopics.Exists(t))) errors.Add("topics");
            else
            {
                var old = await db.CultureItemTopics.Where(t => t.ItemId == item.Id).ToListAsync(ct);
                if (!old.Select(t => t.Topic).Order().SequenceEqual(topics.Order()))
                {
                    db.CultureItemTopics.RemoveRange(old.Where(t => !topics.Contains(t.Topic)));
                    db.CultureItemTopics.AddRange(topics.Where(t => old.All(o => o.Topic != t)).Select(t => new CultureItemTopic { ItemId = item.Id, Topic = t }));
                    changed = true;
                }
            }
        }

        if (errors.Count > 0) return CultureContributionEndpoints.Invalid(errors.Distinct().ToList());
        if (!changed) return Results.Json(new { error = "nothing_changed" }, statusCode: 422);
        item.SearchText = CultureContributionForm.SearchOf(item.Title, lines.Where(l => l.Role is CultureLineRoles.Verse or CultureLineRoles.Riddle).OrderBy(l => l.Position));
        return null;
    }

    private static bool RemovedImported(CultureItem item) => !item.Active && item.Status == CultureStatus.Approved && item.DecisionNote != null;

    /// <summary>Lo stesso paese, anche scritto in un altro modo («nuoro» e «Nuoro»): si confronta il nome dell'elenco, e per ciò che non è un comune il testo.</summary>
    private static bool SamePlace(string? a, string? b) =>
        string.Equals(Comuni.Find(a)?.Name ?? a, Comuni.Find(b)?.Name ?? b, StringComparison.Ordinal);

    /// <summary>
    /// Applica le correzioni del curatore a un contributo in attesa (testi, argomenti, autore) con le stesse regole dell'inserimento,
    /// poi rilegge i diritti sull'autore che resta. Torna la risposta da dare se qualcosa non va.
    /// </summary>
    private static async Task<IResult?> Correct(LimbasDb db, CultureItem item, ApproveCultureRequest req, DateTimeOffset now, int year, CancellationToken ct)
    {
        var poem = item.Kind == CultureKinds.Poem;
        if ((req.Author is not null || req.MergeInto is not null) && !poem) return CultureContributionEndpoints.Invalid(["author"]);
        if (req.Author is not null && req.MergeInto is not null) return CultureContributionEndpoints.Invalid(["author"]);

        // I testi si controllano come all'inserimento: la richiesta di partenza è il contributo com'è, sovrascritta dalle correzioni.
        var lines = await db.CultureLines.AsNoTracking().Where(l => l.ItemId == item.Id).OrderBy(l => l.Position).ToListAsync(ct);
        var topics = await db.CultureItemTopics.AsNoTracking().Where(t => t.ItemId == item.Id).Select(t => t.Topic).ToListAsync(ct);
        var merged = new ContributionRequest(item.Kind, req.Title ?? item.Title, item.LanguageCode, req.Place is null ? item.Place : req.Place, req.When is null ? item.When : req.When,
            req.Topics ?? topics,
            item.Kind == CultureKinds.Riddles ? null : req.Verses ?? lines.Where(l => l.Role == CultureLineRoles.Verse).Select(l => new VerseIn(l.Text, l.Translation)).ToList(),
            item.Kind == CultureKinds.Riddles ? req.Riddles ?? lines.Where(l => l.Role == CultureLineRoles.Riddle).Select(l => new RiddleIn(l.Text, l.Translation, l.Answer, l.AnswerTranslation)).ToList() : null,
            poem ? item.AuthorId : null, null, poem ? item.AuthorRelation : null, item.RelationWord, new OriginIn(item.OriginKind, item.OriginNote), true,
            req.Note ?? item.Note);
        var (form, errors) = CultureContributionForm.Check(merged, year);
        if (form is null) return CultureContributionEndpoints.Invalid(errors);
        // Solo se la correzione cambia il paese: un contributo vecchio in disaccordo si può correggere in altro.
        if (req.Place is not null && !SamePlace(form.Place, item.Place)
            && PlaceLanguage.Mismatch(form.Place, item.LanguageCode) is { } mismatch) return mismatch;

        CultureAuthor? author = null;
        var oldAuthorId = item.AuthorId;
        if (poem)
        {
            author = await db.CultureAuthors.SingleAsync(a => a.Id == item.AuthorId, ct);
            if (req.MergeInto is { } target)
            {
                if (target != author.Id)
                {
                    var chosen = await db.CultureAuthors.SingleOrDefaultAsync(a => a.Id == target, ct);
                    if (chosen is null || !await CultureContributionEndpoints.IsVisible(db, target, ct)) return Results.Json(new { error = "invalid_author" }, statusCode: 422);
                    author = chosen;
                    item.AuthorId = chosen.Id;
                    item.ShowBio = chosen.ShowBio;
                }
            }
            else if (req.Author is { } a)
            {
                // Un autore già pubblico non si cambia passando da un contributo: per lui c'è l'unione.
                if (await CultureContributionEndpoints.IsVisible(db, author.Id, ct)) return Results.Json(new { error = "author_not_editable" }, statusCode: 422);
                var edit = new NewAuthorIn(a.Name ?? author.Name, a.Place ?? author.Place, a.Born ?? author.BornYear, a.BornApprox ?? author.BornApprox,
                    a.Died ?? author.DiedYear, a.Bio is null ? author.Bio : a.Bio, a.BioBy is null ? author.BioBy : a.BioBy, a.ShowBio ?? author.ShowBio);
                var errs = new List<string>();
                var spec = CultureContributionForm.Author(edit, year, errs);
                if (spec is null) return CultureContributionEndpoints.Invalid(errs);
                var (nameKey, placeKey) = (CultureKeys.Name(spec.Name), CultureKeys.Place(spec.Place));
                var clash = await db.CultureAuthors.Where(x => x.Id != author.Id && x.NameKey == nameKey && x.PlaceKey == placeKey && x.BornYear == spec.Born).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
                if (clash is { } other) return Results.Json(new { error = "author_exists", authorId = other }, statusCode: 409);
                author.Name = spec.Name; author.Place = spec.Place; author.BornYear = spec.Born; author.NameKey = nameKey; author.PlaceKey = placeKey;
                CultureContributionEndpoints.Fill(author, spec, now);
                item.ShowBio = spec.ShowBio;
            }
            // «Altro» vale solo per un autore libero, anche dopo le correzioni.
            if (!CultureRights.Allows(item.AuthorRelation, author.DiedYear, year)) return Results.Json(new { error = "rights_required" }, statusCode: 422);
        }

        item.Title = form.Title;
        item.Place = form.Place;
        item.When = form.When;
        item.Note = form.Note;
        var newLines = CultureContributionForm.Lines(item.Id, form);
        item.SearchText = CultureContributionForm.SearchOf(form.Title, newLines);
        var sameLines = lines.Select(l => (l.Role, l.Position, l.Text, l.Translation, l.Answer, l.AnswerTranslation))
            .SequenceEqual(newLines.Select(l => (l.Role, l.Position, l.Text, l.Translation, l.Answer, l.AnswerTranslation)));
        if (!sameLines)
        {
            await db.CultureLines.Where(l => l.ItemId == item.Id).ExecuteDeleteAsync(ct);
            db.CultureLines.AddRange(newLines);
        }
        if (!topics.Order().SequenceEqual(form.Topics.Order()))
        {
            await db.CultureItemTopics.Where(t => t.ItemId == item.Id).ExecuteDeleteAsync(ct);
            db.CultureItemTopics.AddRange(form.Topics.Select(t => new CultureItemTopic { ItemId = item.Id, Topic = t }));
        }
        return null;
    }

    private static string? Reason(string? text)
    {
        var reason = (text ?? "").Trim();
        return reason.Length is 0 or > CultureContributions.ReasonMax || reason.Any(c => char.IsControl(c) && c != '\n') || TextRules.HasHidden(reason, TextRules.EmojiJoiner) ? null : reason;
    }

    private static string Described(CultureItem i) => $"«{i.Title}» ({i.Id})";

    /// <summary>Nome da mostrare ai curatori: il soprannome solo se la persona ha scelto di mostrarlo.</summary>
    private static string Display(User u) => u.ShowName && u.Nickname != null ? u.Nickname : "una persona";

    /// <summary>Curatore della lingua: solo chi è assegnato a quella lingua decide su di essa.</summary>
    private static async Task<(User?, IResult?)> Curator(HttpContext ctx, AuthService auth, LimbasDb db, string language, CancellationToken ct, bool adminToo = false)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401));
        if (user.ConsentAt is null || user.Nickname is null) return (null, Results.Json(new { error = "profile_incomplete" }, statusCode: 403));
        if (!(adminToo && user.IsAdmin) && !await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == language, ct))
            return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403));
        return (user, null);
    }

    /// <summary>L'elemento, solo se chi chiede è curatore della sua lingua (letta dall'elemento, mai dalla richiesta). Con `adminToo` (leggere, togliere, chiudere le segnalazioni) va bene anche chi amministra.</summary>
    private static async Task<(User?, IResult?, CultureItem?)> Load(string id, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct, bool adminToo = false)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401), null);
        if (user.ConsentAt is null || user.Nickname is null) return (null, Results.Json(new { error = "profile_incomplete" }, statusCode: 403), null);
        var item = await db.CultureItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return (null, Results.NotFound(new { error = "not_found" }), null);
        if (!(adminToo && user.IsAdmin) && !await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == item.LanguageCode, ct)) return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403), null);
        return (user, null, item);
    }
}
