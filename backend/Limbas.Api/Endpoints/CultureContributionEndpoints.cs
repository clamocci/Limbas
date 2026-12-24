// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le persone inseriscono poesie, filastrocche, canti, ninne nanne e indovinelli (S2): il contributo resta «in attesa» e non esce da nessuna rotta
/// pubblica finché il curatore della lingua non lo approva (<see cref="ReviewCultureEndpoints"/>). Stesso modello dei modi di dire:
/// profilo completo, tetto di invii all'ora, «I miei contributi», ritiro, segnalazioni. Forme definitive nel contratto (`contratto-sezioni.md`, «Chiarimenti del server S2»).
/// </summary>
public static class CultureContributionEndpoints
{
    public const int SuggestMax = 8;

    public static void MapCultureContributions(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/culture/contributions", async (ContributionRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            if (await db.CultureItems.CountAsync(i => i.SubmittedBy == user!.Id && i.SubmittedAt > now.AddHours(-1), ct) >= CultureContributions.MaxPerHour)
                return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            var (form, errors) = CultureContributionForm.Check(req, CultureContributionForm.Year(clock));
            if (form is null) return Invalid(errors);
            var (item, refused) = await Save(db, user!, form, null, now, CultureContributionForm.Year(clock), ct);
            return refused ?? Results.Json(new { id = item!.Id, status = item.Status }, statusCode: 201);
        }).CountSubmission("cultura").OnePerUser();

        app.MapPut("/v1/culture/contributions/{id}", async (string id, ContributionRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var own = await db.CultureItems.SingleOrDefaultAsync(i => i.Id == id && i.SubmittedBy == user!.Id, ct);
            if (own is null) return Results.NotFound(new { error = "not_found" });
            if (own.Status != CultureStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
            var year = CultureContributionForm.Year(clock);
            var (form, errors) = CultureContributionForm.Check(req, year);
            if (form is null) return Invalid(errors);
            if (form.Kind != own.Kind) return Invalid(["kind"]);
            var (_, refused) = await Save(db, user!, form, own, clock.GetUtcNow(), year, ct);
            return refused ?? Results.NoContent();
        }).LimitCultureEdits().OnePerUser();

        app.MapDelete("/v1/culture/contributions/{id}", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            // La riga si cambia solo se è ancora in attesa: una decisione arrivata nel frattempo vince.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.CultureItems.Where(i => i.Id == id && i.SubmittedBy == user!.Id && i.Status == CultureStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, CultureStatus.Withdrawn).SetProperty(i => i.Active, false).SetProperty(i => i.DecidedAt, now).SetProperty(i => i.UpdatedAt, now), ct);
            if (changed > 0)
            {
                var files = await CultureReadingEndpoints.CloseAsync(db, id, RecordingStatus.Withdrawn, now, ct);
                await tx.CommitAsync(ct);
                foreach (var file in files) store.Delete(file);
                return Results.NoContent();
            }
            return await db.CultureItems.AnyAsync(i => i.Id == id && i.SubmittedBy == user!.Id, ct)
                ? Results.Json(new { error = "not_pending" }, statusCode: 409) : Results.NotFound(new { error = "not_found" });
        });

        // Il contributo proprio, in qualunque stato, nella forma della richiesta: per riaprire il modulo.
        app.MapGet("/v1/culture/contributions/{id}", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var item = await db.CultureItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && i.SubmittedBy == user!.Id, ct);
            if (item is null) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await FormOf(db, item, ct));
        });

        app.MapGet("/v1/me/culture", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var rows = await (from i in db.CultureItems.AsNoTracking()
                              join l in db.Languages.AsNoTracking() on i.LanguageCode equals l.Code
                              where i.SubmittedBy == user.Id
                              orderby i.SubmittedAt descending, i.Id
                              select new { Item = i, Language = l.Name }).ToListAsync(ct);
            var authorIds = rows.Where(r => r.Item.AuthorId != null).Select(r => r.Item.AuthorId!.Value).Distinct().ToList();
            var authors = await db.CultureAuthors.AsNoTracking().Where(a => authorIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
            var itemIds = rows.Select(r => r.Item.Id).ToList();
            // L'ultima registrazione mandata per ogni poesia: per dire che non è stata pubblicata, e perché.
            var readings = (await db.CultureReadings.AsNoTracking().Where(r => r.ItemId != null && itemIds.Contains(r.ItemId)).OrderBy(r => r.CreatedAt).ToListAsync(ct))
                .GroupBy(r => r.ItemId!).ToDictionary(g => g.Key, g => g.Last());
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new
            {
                items = rows.Select(r => new
                {
                    id = r.Item.Id, kind = r.Item.Kind, title = r.Item.Title, language = new CultureEndpoints.Language(r.Item.LanguageCode, r.Language), place = r.Item.Place,
                    status = r.Item.Status, reason = r.Item.Status is CultureStatus.Rejected or CultureStatus.Removed ? r.Item.DecisionNote : null,
                    submittedAt = r.Item.SubmittedAt, decidedAt = r.Item.DecidedAt,
                    author = r.Item.AuthorId is { } a && authors.TryGetValue(a, out var au) ? new { name = au.Name, place = au.Place, born = au.BornYear } : null,
                    reading = readings.TryGetValue(r.Item.Id, out var lettura)
                        ? new { status = lettura.Status.ToString().ToLowerInvariant(), reason = lettura.Status is RecordingStatus.Rejected or RecordingStatus.Removed ? lettura.Reason : null } : null,
                }),
            });
        });

        // Gli autori con lo stesso nome, per scegliere invece di creare un omonimo: solo chi ha almeno una poesia approvata.
        app.MapGet("/v1/culture/authors/suggest", async (string? name, string? place, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            ctx.Response.Headers.CacheControl = "private, no-store";
            var key = CultureKeys.Name(name ?? "");
            if (key.Length < 2) return Results.Ok(new { authors = Array.Empty<object>() });
            var placeKey = CultureKeys.Place(place ?? "");
            var found = await CultureQueries.VisibleAuthors(db).Where(a => a.NameKey == key).OrderBy(a => a.PlaceKey).ThenBy(a => a.BornYear).Take(SuggestMax * 3).ToListAsync(ct);
            var ids = found.Select(a => a.Id).ToList();
            var counts = await db.CultureItems.AsNoTracking().Where(i => i.Active && i.Status == CultureStatus.Approved && i.Kind == CultureKinds.Poem && ids.Contains(i.AuthorId!.Value))
                .GroupBy(i => i.AuthorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var authors = found.Select(a => new { a, same = placeKey.Length > 0 && a.PlaceKey == placeKey })
                .OrderByDescending(x => x.same).ThenBy(x => x.a.PlaceKey, StringComparer.Ordinal).ThenBy(x => x.a.BornYear).Take(SuggestMax)
                .Select(x => new { id = x.a.Id, name = x.a.Name, place = x.a.Place, born = x.a.BornYear, bornApprox = x.a.BornApprox, died = x.a.DiedYear, poemCount = counts.GetValueOrDefault(x.a.Id), samePlace = x.same });
            return Results.Ok(new { authors });
        }).RequireRateLimiting(PublicEndpoints.Policy);

        // «Segnala» un elemento pubblicato: una segnalazione aperta per persona, il curatore decide.
        app.MapPost("/v1/culture/{id}/report", async (string id, CultureReportRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var note = req.Note?.Trim();
            if (!CultureReportReasons.All.Contains(req.Reason) || note is { Length: > CultureContributions.NoteMax } || (note is not null && (note.Any(c => char.IsControl(c) && c != '\n') || TextRules.HasHidden(note, TextRules.EmojiJoiner))))
                return Results.Json(new { error = "invalid_reason" }, statusCode: 422);
            if (!await db.CultureItems.AnyAsync(i => i.Id == id && i.Active && i.Status == CultureStatus.Approved, ct)) return Results.NotFound(new { error = "not_found" });
            var now = clock.GetUtcNow();
            if (await db.CultureReports.AnyAsync(r => r.ItemId == id && r.ReporterId == user!.Id && r.ClosedAt == null, ct)) return Results.NoContent();
            if (await db.CultureReports.CountAsync(r => r.ReporterId == user!.Id && r.CreatedAt > now.AddHours(-1), ct) >= CultureContributions.ReportsPerHour)
                return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            db.CultureReports.Add(new CultureReport { Id = Guid.NewGuid(), ItemId = id, ReporterId = user!.Id, Reason = req.Reason!, Note = string.IsNullOrEmpty(note) ? null : note, CreatedAt = now });
            try { await db.SaveChangesAsync(ct); }
            // Due invii insieme: l'indice unico ne tiene una sola.
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }) { }
            return Results.NoContent();
        }).OnePerUser();
    }

    public record CultureReportRequest(string? Reason, string? Note);

    internal static IResult Invalid(IEnumerable<string> errors) => Results.Json(new { error = "invalid_text", errors }, statusCode: 422);

    /// <summary>
    /// Scrive (o riscrive, se `own`) un contributo controllato: lingua, autore, diritti, doppioni, righe e argomenti, in una transazione.
    /// Torna l'elemento, o la risposta da dare. Chi chiama ha già limitato gli invii e controllato la forma.
    /// </summary>
    private static async Task<(CultureItem? Item, IResult? Refused)> Save(LimbasDb db, User user, ContributionForm f, CultureItem? own, DateTimeOffset now, int year, CancellationToken ct)
    {
        if (!f.Consent) return (null, Results.Json(new { error = "consent_required" }, statusCode: 422));
        if (!await db.Languages.AnyAsync(l => l.Code == f.Language, ct)) return (null, Results.NotFound(new { error = "not_found" }));
        // Un `place` che non è un comune dell'elenco resta accettato (i dati importati hanno anche nomi liberi).
        if (PlaceLanguage.Mismatch(f.Place, f.Language) is { } mismatch) return (null, mismatch);

        var titleKey = CultureKeys.Fold(f.Title);
        var mine = await db.CultureItems.AsNoTracking().Where(i => i.SubmittedBy == user.Id && i.Status == CultureStatus.Pending && i.Kind == f.Kind && i.LanguageCode == f.Language
            && (own == null || i.Id != own.Id)).Select(i => i.Title).ToListAsync(ct);
        if (mine.Any(t => CultureKeys.Fold(t) == titleKey)) return (null, Results.Json(new { error = "already_proposed" }, statusCode: 409));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (own is not null)
        {
            // Lo stato si ricontrolla sotto il blocco della riga: una decisione del curatore arrivata nel frattempo vince.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = {own.Id} FOR UPDATE", ct);
            await db.Entry(own).ReloadAsync(ct);
            if (own.Status != CultureStatus.Pending) return (null, Results.Json(new { error = "not_pending" }, statusCode: 409));
        }
        var oldAuthor = own?.AuthorId;
        CultureAuthor? author = null;
        if (f.Kind == CultureKinds.Poem)
        {
            (author, var refused) = await ResolveAuthor(db, f, own, user.Id, now, ct);
            if (refused is not null) return (null, refused);
            // «Altro» vale solo per un autore libero: lo decide la regola dei diritti, sull'autore vero (anche quello scelto dall'elenco).
            if (!CultureRights.Allows(f.Relation, author!.DiedYear, year)) return (null, Results.Json(new { error = "rights_required" }, statusCode: 422));
        }

        var item = own ?? new CultureItem
        {
            Id = CultureContributions.IdPrefix + Guid.NewGuid().ToString("N")[..12], Status = CultureStatus.Pending, Active = false, SubmittedBy = user.Id, SubmittedAt = now,
            SourceFile = CultureContributions.SourceFile, SourceAuthor = CultureContributions.SourceAuthor, SourceWork = CultureContributions.SourceWork, SourceYear = now.UtcDateTime.Year,
            SourcePage = "", SourceImageUrl = "", License = CultureKinds.CcBySa, LoadedAt = now, Kind = f.Kind,
        };
        item.Title = f.Title;
        item.LanguageCode = f.Language;
        item.Place = f.Place;
        item.When = f.When;
        item.AuthorId = author?.Id;
        item.AuthorRelation = f.Relation;
        item.RelationWord = f.RelationWord;
        item.RightsConsentAt = now;
        item.RightsConsentVersion = CultureContributions.ConsentVersion;
        item.OriginKind = f.OriginKind;
        item.OriginNote = f.OriginNote;
        item.Note = f.Note;
        item.ShowBio = author?.ShowBio ?? true;
        item.UpdatedAt = now;
        var lines = CultureContributionForm.Lines(item.Id, f);
        item.SearchText = CultureContributionForm.SearchOf(f.Title, lines);

        if (own is null) db.CultureItems.Add(item);
        else
        {
            await db.CultureLines.Where(l => l.ItemId == item.Id).ExecuteDeleteAsync(ct);
            await db.CultureItemTopics.Where(t => t.ItemId == item.Id).ExecuteDeleteAsync(ct);
        }
        db.CultureLines.AddRange(lines);
        db.CultureItemTopics.AddRange(f.Topics.Select(t => new CultureItemTopic { ItemId = item.Id, Topic = t }));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Due persone hanno inserito lo stesso autore nuovo insieme: ha vinto l'altra.
            return (null, Results.Json(new { error = "author_exists" }, statusCode: 409));
        }
        if (oldAuthor is { } old && old != item.AuthorId) await DropIfOrphan(db, old, ct);
        await tx.CommitAsync(ct);
        return (item, null);
    }

    /// <summary>
    /// L'autore del contributo: scelto dall'elenco (deve avere una poesia approvata, o essere già quello di questo stesso contributo) oppure nuovo.
    /// Un nuovo autore con la chiave di uno visibile è 409 `author_exists`; con la chiave di uno non ancora visibile lo si riusa
    /// (e ne prende i dati nuovi solo se nessun altro contributo in attesa e nessun contributo approvato di un'altra persona lo usa).
    /// </summary>
    internal static async Task<(CultureAuthor? Author, IResult? Refused)> ResolveAuthor(LimbasDb db, ContributionForm f, CultureItem? own, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        if (f.AuthorId is { } id)
        {
            var chosen = await db.CultureAuthors.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (chosen is null || (own?.AuthorId != id && !await IsVisible(db, id, ct))) return (null, Results.NotFound(new { error = "not_found" }));
            return (chosen, null);
        }
        var spec = f.NewAuthor!;
        var (nameKey, placeKey) = (CultureKeys.Name(spec.Name), CultureKeys.Place(spec.Place));
        var existing = await db.CultureAuthors.SingleOrDefaultAsync(a => a.NameKey == nameKey && a.PlaceKey == placeKey && a.BornYear == spec.Born, ct);
        if (existing is null)
        {
            var created = new CultureAuthor
            {
                Id = Guid.NewGuid(), Name = spec.Name, Place = spec.Place, BornYear = spec.Born, NameKey = nameKey, PlaceKey = placeKey, CreatedAt = now, UpdatedAt = now,
            };
            Fill(created, spec, now);
            db.CultureAuthors.Add(created);
            return (created, null);
        }
        if (await IsVisible(db, existing.Id, ct)) return (null, Results.Json(new { error = "author_exists", authorId = existing.Id }, statusCode: 409));
        if (!await db.CultureItems.AnyAsync(i => i.AuthorId == existing.Id && (own == null || i.Id != own.Id) && (i.Status == CultureStatus.Pending || (i.Status == CultureStatus.Approved && i.SubmittedBy != userId)), ct))
            Fill(existing, spec, now);
        return (existing, null);
    }

    /// <summary>I dati dell'autore che sono suoi (non la chiave): chi li scrive li dichiara, il curatore li rilegge.</summary>
    internal static void Fill(CultureAuthor a, AuthorSpec spec, DateTimeOffset now)
    {
        a.BornApprox = spec.BornApprox;
        a.DiedYear = spec.Died;
        a.Bio = spec.Bio;
        a.BioBy = spec.BioBy;
        a.ShowBio = spec.ShowBio;
        a.UpdatedAt = now;
    }

    internal static Task<bool> IsVisible(LimbasDb db, Guid authorId, CancellationToken ct) =>
        db.CultureItems.AnyAsync(i => i.AuthorId == authorId && i.Active && i.Status == CultureStatus.Approved, ct);

    /// <summary>Un autore che nessun elemento nomina più (un contributo cambiato o un'unione) non resta in giro: sparisce, non era mai stato pubblico.</summary>
    internal static async Task DropIfOrphan(LimbasDb db, Guid authorId, CancellationToken ct)
    {
        if (await db.CultureItems.AnyAsync(i => i.AuthorId == authorId, ct)) return;
        await db.CultureAuthors.Where(a => a.Id == authorId).ExecuteDeleteAsync(ct);
    }

    /// <summary>Un contributo nella forma della richiesta, più stato e motivo: per riaprire il modulo e per il curatore.</summary>
    internal static async Task<object> FormOf(LimbasDb db, CultureItem item, CancellationToken ct)
    {
        var lines = await db.CultureLines.AsNoTracking().Where(l => l.ItemId == item.Id).OrderBy(l => l.Position).ToListAsync(ct);
        var topics = (await db.CultureItemTopics.AsNoTracking().Where(t => t.ItemId == item.Id).Select(t => t.Topic).ToListAsync(ct)).OrderBy(CultureTopics.Order).ToList();
        var author = item.AuthorId is { } id ? await db.CultureAuthors.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) : null;
        var visible = author is not null && await IsVisible(db, author.Id, ct);
        // Un autore non ancora pubblico che nomina anche un'altra persona: biografia e date non sono di chi riapre il modulo.
        var shared = author is not null && !visible && await db.CultureItems.AnyAsync(i => i.AuthorId == author.Id && i.SubmittedBy != item.SubmittedBy
            && (i.Status == CultureStatus.Pending || i.Status == CultureStatus.Approved), ct);
        return new
        {
            id = item.Id, status = item.Status, reason = item.Status is CultureStatus.Rejected or CultureStatus.Removed ? item.DecisionNote : null,
            kind = item.Kind, title = item.Title, language = item.LanguageCode, place = item.Place, when = item.When, topics,
            verses = lines.Where(l => l.Role == CultureLineRoles.Verse).Select(l => new { text = l.Text, translation = l.Translation }),
            riddles = lines.Where(l => l.Role == CultureLineRoles.Riddle).Select(l => new { question = l.Text, translation = l.Translation, answer = l.Answer, answerTranslation = l.AnswerTranslation }),
            authorId = visible ? author!.Id : (Guid?)null,
            newAuthor = author is not null && !visible
                ? new
                {
                    name = author.Name, place = author.Place, born = author.BornYear, bornApprox = !shared && author.BornApprox,
                    died = shared ? null : author.DiedYear, bio = shared ? null : author.Bio, bioBy = shared ? null : author.BioBy, showBio = shared || author.ShowBio,
                }
                : null,
            relation = item.AuthorRelation, relationWord = item.RelationWord, note = item.Note, reading = await CultureReadingEndpoints.OwnAsync(db, item.Id, ct),
            origin = new { kind = item.OriginKind, note = item.OriginNote }, consent = item.RightsConsentAt != null,
        };
    }
}
