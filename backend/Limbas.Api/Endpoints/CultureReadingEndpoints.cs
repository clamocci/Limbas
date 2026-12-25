// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Api.Metrics;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// La lettura di una poesia: chi la inserisce può registrarla (o far leggere un'altra persona maggiorenne e d'accordo). Stesse regole delle voci:
/// il file si riscrive senza metadati, il curatore della lingua ascolta e approva o rifiuta insieme al testo (<see cref="ReviewCultureEndpoints"/>),
/// in pubblico si ascolta solo con `Voices:Publish`, e si può togliere.
/// </summary>
public static class CultureReadingEndpoints
{
    public record RemoveReadingRequest(string? Reason);

    public static void MapCultureReadings(this IEndpointRouteBuilder app)
    {
        // Manda (o rimanda, al posto di quella che c'era) la registrazione di una propria poesia ancora in revisione.
        app.MapPut("/v1/culture/contributions/{id}/reading", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var item = await db.CultureItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && i.SubmittedBy == user!.Id, ct);
            if (item is null) return Results.NotFound(new { error = "not_found" });
            if (item.Status != CultureStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
            if (item.Kind != CultureKinds.Poem) return Results.Json(new { error = "voice_not_allowed" }, statusCode: 422);
            // Conta ogni tentativo, anche quello che poi viene rifiutato, e prima di leggere il file.
            if (!uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            var (form, bad) = await VoiceEndpoints.ReadVoiceForm(ctx, ct, AudioConverter.ReadingMaxBytes);
            if (bad is not null) return bad;

            var speaker = form!["speaker"].ToString();
            if (speaker is not ("self" or "other") || form["adult"] != "true" || (speaker == "other" && form["agreed"] != "true"))
                return Results.Json(new { error = "consent_required" }, statusCode: 422);
            if (form["consentVersion"] != CultureReading.CurrentConsent) return Results.Json(new { error = "consent_changed" }, statusCode: 409);
            var file = form.Files.GetFile("audio");
            if (file is null || file.Length == 0) return VoiceEndpoints.Audio("missing");
            if (file.Length > AudioConverter.ReadingMaxBytes) return VoiceEndpoints.Audio("too_big");
            var now = clock.GetUtcNow();
            if (await SentAsync(db, user.Id, now, ct) >= CultureReading.MaxPerHour) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);

            var (name, durationMs, refused) = await VoiceEndpoints.ConvertAsync(file, store, converter, ct, AudioConverter.ReadingMaxBytes, AudioConverter.ReadingMaxSeconds);
            if (refused is not null) return refused;

            var saved = false;
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                // In fila: prima la persona (il tetto orario e la cancellazione dell'account), poi l'elemento (la decisione del curatore).
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {user.Id} FOR NO KEY UPDATE", ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = {id} FOR UPDATE", ct);
                if (!await db.CultureItems.AnyAsync(i => i.Id == id && i.SubmittedBy == user.Id && i.Status == CultureStatus.Pending, ct))
                    return Results.Json(new { error = "not_pending" }, statusCode: 409);
                if (await SentAsync(db, user.Id, now, ct) >= CultureReading.MaxPerHour) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
                var old = await CloseAsync(db, id, RecordingStatus.Withdrawn, now, ct);
                var reading = new CultureReading
                {
                    Id = Guid.NewGuid(), ItemId = id, AuthorId = user.Id, OtherSpeaker = speaker == "other", ConsentVersion = CultureReading.CurrentConsent,
                    ConsentAt = now, DurationMs = durationMs, FileName = name, CreatedAt = now,
                };
                db.CultureReadings.Add(reading);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                saved = true;
                foreach (var f in old) store.Delete(f);
                return Results.Json(new { id = reading.Id, seconds = reading.DurationMs / 1000.0 }, statusCode: 201);
            }
            finally
            {
                if (!saved) store.Delete(name);
            }
        }).LimitBody(BodyLimits.Reading).CountSubmission("voci").OnePerUser();

        // Chi l'ha mandata la toglie, finché la poesia è in revisione.
        app.MapDelete("/v1/culture/contributions/{id}/reading", async (string id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = {id} FOR UPDATE", ct);
            var item = await db.CultureItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && i.SubmittedBy == user!.Id, ct);
            if (item is null) return Results.NotFound(new { error = "not_found" });
            if (item.Status != CultureStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
            var files = await CloseAsync(db, id, RecordingStatus.Withdrawn, clock.GetUtcNow(), ct);
            await tx.CommitAsync(ct);
            foreach (var f in files) store.Delete(f);
            return Results.NoContent();
        });

        // Approvata si ascolta liberamente solo se la pubblicazione delle voci è accesa; altrimenti, e finché aspetta,
        // la sentono solo chi l'ha mandata, i curatori della sua lingua e l'amministratore.
        app.MapGet("/v1/culture/readings/{id:guid}/audio", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, IConfiguration config, CancellationToken ct) =>
        {
            var found = await (from r in db.CultureReadings.AsNoTracking()
                               join i in db.CultureItems.AsNoTracking() on r.ItemId equals i.Id
                               where r.Id == id
                               select new { Reading = r, i.Id, i.Title, i.LanguageCode, i.Status, i.Active }).SingleOrDefaultAsync(ct);
            var reading = found?.Reading;
            if (reading is null || reading.Status is not (RecordingStatus.Pending or RecordingStatus.Approved)) return Results.NotFound(new { error = "not_found" });

            var open = VoiceEndpoints.Published(config) && reading.Status == RecordingStatus.Approved && found!.Active && found.Status == CultureStatus.Approved;
            if (!open)
            {
                var user = await SessionCookie.UserAsync(ctx, auth);
                var curator = user is not null && await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == found!.LanguageCode, ct);
                // 404 e non 403: a chi non può ascoltarla non si dice nemmeno che esiste.
                if (user is null || !(reading.AuthorId == user.Id || curator || user.IsAdmin)) return Results.NotFound(new { error = "not_found" });
                // Il primo ascolto di una registrazione in attesa, per ogni curatore, resta nel registro.
                if (reading.Status == RecordingStatus.Pending && reading.AuthorId != user.Id
                    && !await db.StaffActions.AnyAsync(a => a.ActorId == user.Id && a.RecordingId == id && a.Kind == StaffActionKinds.VoiceListened, ct))
                {
                    db.Record(clock.GetUtcNow(), user.Id, StaffActionKinds.VoiceListened, language: found!.LanguageCode, detail: $"la lettura di «{found.Title}» ({found.Id})", recording: id);
                    await db.SaveChangesAsync(ct);
                }
            }

            var stream = store.Open(reading.FileName);
            if (stream is null) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.CacheControl = open ? "public, max-age=60" : "private, no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(stream, "audio/mpeg", enableRangeProcessing: true);
        }).RequireRateLimiting(VoiceEndpoints.AudioPolicy);

        // «Togli la registrazione» di una poesia pubblicata: il curatore della lingua o l'amministratore, con un motivo.
        app.MapPost("/v1/culture/readings/{id:guid}/remove", async (Guid id, RemoveReadingRequest req, HttpContext ctx, AuthService auth, LimbasDb db,
            TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var reason = (req.Reason ?? "").Trim();
            if (reason.Length is 0 or > CultureContributions.ReasonMax || TextRules.HasHidden(reason, TextRules.EmojiJoiner)) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var found = await (from r in db.CultureReadings.AsNoTracking()
                               join i in db.CultureItems.AsNoTracking() on r.ItemId equals i.Id
                               where r.Id == id
                               select new { r.FileName, r.AuthorId, i.Title, ItemId = i.Id, i.LanguageCode }).SingleOrDefaultAsync(ct);
            if (found is null) return Results.NotFound(new { error = "not_found" });
            if (!user.IsAdmin && (user.ConsentAt is null || user.Nickname is null || !await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == found.LanguageCode, ct)))
                return Results.Json(new { error = "not_a_curator" }, statusCode: 403);
            var now = clock.GetUtcNow();
            // Come per le voci (UnitRemoval.Release): tolta da un curatore, il file lo cancella la pulizia più tardi.
            var atOnce = user.IsAdmin || found.AuthorId == user.Id;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.CultureReadings.Where(r => r.Id == id && r.Status == RecordingStatus.Approved)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RecordingStatus.Removed).SetProperty(r => r.Reason, reason).SetProperty(r => r.FileName, r => atOnce ? null : r.FileName)
                    .SetProperty(r => r.DecidedById, user.Id).SetProperty(r => r.DecidedAt, now), ct);
            if (changed == 0) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            db.Record(now, user.Id, StaffActionKinds.VoiceRemoved, language: found.LanguageCode, detail: $"nella lettura di «{found.Title}» ({found.ItemId})", reason: reason, recording: id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (atOnce) store.Delete(found.FileName);
            return Results.NoContent();
        }).LimitRemovals();

        // Chi amministra deve poter trovare una registrazione quando qualcuno scrive per farla togliere.
        app.MapGet("/v1/admin/readings", async (string? q, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var search = (q ?? "").Trim();
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var rows = await (from r in db.CultureReadings.AsNoTracking()
                              join i in db.CultureItems.AsNoTracking() on r.ItemId equals i.Id
                              join l in db.Languages on i.LanguageCode equals l.Code
                              where r.Status == RecordingStatus.Approved && (search == "" || EF.Functions.ILike(i.Title, pattern) || (i.Place != null && EF.Functions.ILike(i.Place, pattern)))
                              orderby r.DecidedAt descending
                              select new { readingId = r.Id, itemId = i.Id, title = i.Title, place = i.Place, languageName = l.Name, seconds = r.DurationMs / 1000.0, approvedAt = r.DecidedAt })
                              .Take(50).ToListAsync(ct);
            return Results.Ok(rows);
        });
    }

    private static Task<int> SentAsync(LimbasDb db, Guid user, DateTimeOffset now, CancellationToken ct) =>
        db.CultureReadings.CountAsync(r => r.AuthorId == user && r.CreatedAt > now.AddHours(-1), ct);

    /// <summary>La registrazione viva (in attesa o approvata) di un contributo, per il suo modulo.</summary>
    internal static async Task<object?> OwnAsync(LimbasDb db, string itemId, CancellationToken ct)
    {
        var r = await db.CultureReadings.AsNoTracking().FirstOrDefaultAsync(r => r.ItemId == itemId && (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved), ct);
        return r is null ? null : new { id = r.Id, seconds = r.DurationMs / 1000.0 };
    }

    /// <summary>
    /// Chiude la registrazione viva di un elemento (ritirata, rifiutata, tolta), dentro la transazione di chi chiama.
    /// Torna i file da cancellare a transazione conclusa. Con `keepFiles` (la toglie un curatore) il file resta alla riga e lo cancella la pulizia.
    /// </summary>
    internal static async Task<List<string?>> CloseAsync(LimbasDb db, string itemId, RecordingStatus status, DateTimeOffset now, CancellationToken ct, Guid? actor = null, string? reason = null, bool keepFiles = false)
    {
        var alive = db.CultureReadings.Where(r => r.ItemId == itemId && (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved));
        var files = keepFiles ? [] : await alive.Select(r => r.FileName).ToListAsync(ct);
        await alive.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.FileName, r => keepFiles ? r.FileName : null)
            .SetProperty(r => r.DecidedAt, now).SetProperty(r => r.DecidedById, actor).SetProperty(r => r.Reason, reason), ct);
        return files;
    }
}
