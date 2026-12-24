// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le voci: mandarle insieme alla parola scritta, ascoltarle, segnalarle e toglierle dopo l'approvazione.
/// La decisione di approvarle o rifiutarle sta nella revisione.
/// </summary>
public static class VoiceEndpoints
{
    /// <summary>La versione del testo del consenso mostrato da web/src/components/RigheVoce.astro, ripetuta in web/src/lib/registra.ts (VERSIONE_CONSENSO). Se il testo cambia, cambiano anche queste.</summary>
    public const string ConsentVersion = "voce-2026-12-13";
    public const string AudioPolicy = "voice-audio";
    public const int MaxPerFormAndPlace = 3;
    public const int MaxPerHour = 30;
    public const int MaxReportsPerHour = 30;
    private const int NoteMax = 500;

    public record ReportRequest(Guid? ProposalId, Guid? RecordingId, string? Reason, string? Note);
    public record RemoveRequest(Guid? RecordingId, string? Reason);
    public record CloseRequest(Guid? ProposalId, Guid? RecordingId);

    /// <summary>Le voci si pubblicano solo se l'impostazione è accesa (`Voices:Publish`, spenta di default).</summary>
    public static bool Published(IConfiguration config) => config.GetValue("Voices:Publish", false);

    public static void MapVoices(this IEndpointRouteBuilder app)
    {
        // La parola scritta e la voce, insieme: la voce da sola non si manda.
        app.MapPost("/v1/units/{id:guid}/proposals/voice", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, UnitReservations reservations, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            // Conta ogni tentativo, anche quello che poi viene rifiutato, e prima di leggere il file.
            if (!uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            var (form, bad) = await ReadVoiceForm(ctx, ct);
            if (bad is not null) return bad;
            var saved = await SaveWithVoice(form!, user!, now => TranslateEndpoints.Prepare(db, id, form!["language"], form["text"], form["comune"], null, user!, now, ct),
                null, db, clock, store, converter, ct);
            reservations.Release(id, form!["language"].ToString(), user!.Id);
            return saved;
        }).LimitBody(BodyLimits.Voice).CountSubmission("voci").OnePerUser();

        // Una voce non si manda da sola: quando c'è già una forma da sostenere, la voce è il sostegno.
        app.MapPost("/v1/proposals/{id:guid}/support/voice", (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, CancellationToken ct) =>
            SupportWithVoice(id, ctx, auth, db, clock, store, converter, uploads, ct)).LimitBody(BodyLimits.Voice).CountSubmission("voci").OnePerUser();

        // Una voce approvata si ascolta liberamente solo se la pubblicazione è accesa; altrimenti, e finché aspetta,
        // la sentono solo chi l'ha mandata, i curatori della sua lingua e l'amministratore.
        app.MapGet("/v1/voices/{id:guid}/audio", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, IConfiguration config, Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            var found = await (from r in db.Recordings.AsNoTracking()
                               join p in db.Proposals on r.ProposalId equals p.Id
                               join u in db.Units on p.UnitId equals u.Id
                               where r.Id == id
                               select new { Recording = r, Proposal = p, u.Text, u.Context, u.Active }).SingleOrDefaultAsync(ct);
            var recording = found?.Recording;
            if (recording is null || recording.Status is not (RecordingStatus.Pending or RecordingStatus.Approved)) return Results.NotFound(new { error = "not_found" });

            var open = Published(config) && recording.Status == RecordingStatus.Approved && found!.Proposal.Status == ProposalStatus.Approved && found.Active;
            if (!open)
            {
                var user = await SessionCookie.UserAsync(ctx, auth);
                var curator = user is not null && await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == found!.Proposal.LanguageCode, ct);
                // 404 e non 403: a chi non può ascoltarla non si dice nemmeno che esiste.
                if (user is null || !(recording.AuthorId == user.Id || curator || user.IsAdmin)) return Results.NotFound(new { error = "not_found" });
                // Il primo ascolto di una voce in attesa, per ogni curatore, resta nel registro.
                if (recording.Status == RecordingStatus.Pending && recording.AuthorId != user.Id
                    && !await db.StaffActions.AnyAsync(a => a.ActorId == user.Id && a.RecordingId == id && a.Kind == StaffActionKinds.VoiceListened, ct))
                {
                    db.Record(clock.GetUtcNow(), user.Id, StaffActionKinds.VoiceListened, language: found!.Proposal.LanguageCode,
                        proposal: found.Proposal.Id, detail: $"«{found.Proposal.Text}», {recording.Place}", recording: id);
                    await db.SaveChangesAsync(ct);
                }
            }

            var stream = store.Open(recording.FileName);
            if (stream is null) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.CacheControl = open ? "public, max-age=60" : "private, no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            // Si conta quando la voce parte dall'inizio, non a ogni pezzo (`bytes=0-1` è la sola domanda di prova di Safari).
            var range = ctx.Request.Headers.Range.ToString();
            if (open && (range.Length == 0 || (range.StartsWith("bytes=0-", StringComparison.Ordinal) && range != "bytes=0-1")))
                metrics.View(ctx, "ascolto", found!.Proposal.LanguageCode, recording.Place);
            return Results.File(stream, "audio/mpeg", enableRangeProcessing: true);
        }).RequireRateLimiting(AudioPolicy);

        // «Segnala» su una forma approvata o su una sua voce.
        app.MapPost("/v1/reports", async (ReportRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            var note = req.Note?.Trim();
            if (!ReportReasons.All.Contains(req.Reason) || note is { Length: > NoteMax } || (note is not null && TextRules.HasHidden(note, TextRules.EmojiJoiner))) return Results.Json(new { error = "invalid_reason" }, statusCode: 422);
            if (!await db.Proposals.AnyAsync(p => p.Id == req.ProposalId && p.Status == ProposalStatus.Approved, ct)
                || (req.RecordingId is { } rid && !await db.Recordings.AnyAsync(r => r.Id == rid && r.ProposalId == req.ProposalId && r.Status == RecordingStatus.Approved, ct)))
                return Results.NotFound(new { error = "not_found" });
            var now = clock.GetUtcNow();
            // Una segnalazione aperta per persona e bersaglio: ripetere non ne aggiunge.
            if (await db.Reports.AnyAsync(r => r.ReporterId == user!.Id && r.ProposalId == req.ProposalId && r.RecordingId == req.RecordingId && r.ClosedAt == null, ct))
                return Results.NoContent();
            if (await db.Reports.CountAsync(r => r.ReporterId == user!.Id && r.CreatedAt > now.AddHours(-1), ct) >= MaxReportsPerHour)
                return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            db.Reports.Add(new Report
            {
                Id = Guid.NewGuid(), ProposalId = req.ProposalId!.Value, RecordingId = req.RecordingId, ReporterId = user!.Id,
                Reason = req.Reason!, Note = string.IsNullOrEmpty(note) ? null : note, CreatedAt = now,
            });
            try { await db.SaveChangesAsync(ct); }
            // Due invii insieme: l'indice unico ne tiene una sola.
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }) { }
            return Results.NoContent();
        }).OnePerUser();

        // La coda delle segnalazioni di una lingua: una voce per bersaglio, senza dire chi ha segnalato.
        app.MapGet("/v1/review/reports", async (string language, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            // Le segnalazioni le vede e le chiude anche chi amministra, per tutte le lingue.
            if (!await Moderation.CanModerateAsync(db, user, language, ct))
                return Results.Json(new { error = "not_a_curator" }, statusCode: 403);
            var open = await (from r in db.Reports.AsNoTracking()
                              join p in db.Proposals on r.ProposalId equals p.Id
                              where r.ClosedAt == null && p.LanguageCode == language
                              orderby r.CreatedAt
                              select r).ToListAsync(ct);
            var ids = open.Select(r => r.ProposalId).Distinct().ToList();
            var proposals = await (from p in db.Proposals.AsNoTracking()
                                   join u in db.Units on p.UnitId equals u.Id
                                   join pr in db.Projects on u.ProjectId equals pr.Id
                                   where ids.Contains(p.Id)
                                   select new { p, u.Text, u.Context, pr.AllowsVariants, pr.Slug }).ToDictionaryAsync(x => x.p.Id, ct);
            var recordingIds = open.Where(r => r.RecordingId != null).Select(r => r.RecordingId!.Value).Distinct().ToList();
            var recordings = await db.Recordings.AsNoTracking().Where(r => recordingIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
            // Di una correzione conta chi aveva proposto l'originale.
            var originals = proposals.Values.Where(x => x.p.OriginalProposalId != null).Select(x => x.p.OriginalProposalId!.Value).ToList();
            var roots = await db.Proposals.AsNoTracking().Where(p => originals.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            var authorIds = proposals.Values.Select(x => x.p.AuthorId).Concat(roots.Values.Select(p => p.AuthorId))
                .Concat(recordings.Values.Select(r => r.AuthorId)).Where(a => a != null).Select(a => a!.Value).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var supports = await db.Supports.AsNoTracking().Where(s => ids.Contains(s.ProposalId)).GroupBy(s => s.ProposalId)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, ct);
            var voices = await db.Recordings.AsNoTracking().Where(r => ids.Contains(r.ProposalId) && r.Status == RecordingStatus.Approved).ToListAsync(ct);

            var targets = open.GroupBy(r => (r.ProposalId, r.RecordingId)).Select(g =>
            {
                var x = proposals[g.Key.ProposalId];
                var recording = g.Key.RecordingId is { } rid ? recordings.GetValueOrDefault(rid) : null;
                var root = x.p.OriginalProposalId is { } o && roots.TryGetValue(o, out var found) ? found : x.p;
                var author = recording?.AuthorId ?? root.AuthorId;
                var hidden = root.AuthorNameHidden;
                return new
                {
                    proposalId = g.Key.ProposalId, recordingId = g.Key.RecordingId,
                    text = x.p.Text, unitText = x.Text, context = PhraseProjects.Context(x.Slug, x.Context),
                    example = x.AllowsVariants ? Limbas.Application.Examples.Find(x.Text, x.Context) : null,
                    place = recording?.Place ?? x.p.Place, approvedAt = recording?.DecidedAt ?? x.p.DecidedAt,
                    seconds = recording is null ? (double?)null : recording.DurationMs / 1000.0,
                    voices = voices.Where(v => v.ProposalId == g.Key.ProposalId).OrderBy(v => v.DecidedAt)
                        .Select(v => new { id = v.Id, place = v.Place, seconds = v.DurationMs / 1000.0 }),
                    author = hidden ? "una persona" : author is { } a && people.TryGetValue(a, out var au) ? (au.ShowName && au.Nickname != null ? au.Nickname : "una persona") : null,
                    supports = supports.GetValueOrDefault(g.Key.ProposalId),
                    credit = Limbas.Application.Credit.Of(x.p.License, x.p.Source, x.p.SourceUrl, x.p.CuratorId),
                    items = g.OrderBy(r => r.CreatedAt).Select(r => new { reason = r.Reason, note = r.Note, at = r.CreatedAt }),
                };
            });
            return Results.Ok(new { items = targets });
        });

        // «Lascia com'è»: chiude tutte le segnalazioni aperte su quel bersaglio.
        app.MapPost("/v1/review/reports/close", async (CloseRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Staff(req.ProposalId, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var closed = await db.Reports.Where(r => r.ProposalId == proposal!.Id && r.RecordingId == req.RecordingId && r.ClosedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user!.Id).SetProperty(r => r.Outcome, "kept"), ct);
            if (closed == 0) return Results.Json(new { error = "already_closed" }, statusCode: 409);
            db.Record(now, user!.Id, StaffActionKinds.ReportsClosed, language: proposal!.LanguageCode, proposal: proposal.Id,
                detail: $"{closed}|«{proposal.Text}»{(proposal.Place is null ? "" : " da " + proposal.Place)}", recording: req.RecordingId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        // «Togli»: una voce approvata, o la forma con le sue voci. Lo fa il curatore della lingua o l'amministratore, con un motivo.
        app.MapPost("/v1/proposals/{id:guid}/remove", async (Guid id, RemoveRequest req, HttpContext ctx, AuthService auth, LimbasDb db,
            TimeProvider clock, AudioStore store, IMemoryCache cache, CancellationToken ct) =>
        {
            var reason = (req.Reason ?? "").Trim();
            if (reason.Length is 0 or > 500 || TextRules.HasHidden(reason, TextRules.EmojiJoiner)) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            var (user, error, proposal) = await Staff(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal!.UnitId} FOR UPDATE", ct);
            var fresh = await db.Proposals.SingleAsync(p => p.Id == id, ct);
            if (fresh.Status != ProposalStatus.Approved) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == fresh.UnitId, ct);
            var recordings = await db.Recordings.Where(r => r.ProposalId == id && r.Status == RecordingStatus.Approved
                && (req.RecordingId == null || r.Id == req.RecordingId)).ToListAsync(ct);
            if (req.RecordingId != null && recordings.Count == 0) return Results.Json(new { error = "not_approved" }, statusCode: 409);

            var files = recordings.Select(r => r.FileName).ToList();
            foreach (var r in recordings)
            {
                r.Status = RecordingStatus.Removed;
                r.Reason = reason;
                r.DecidedById = user!.Id;
                r.DecidedAt = now;
                r.FileName = null;
            }
            if (req.RecordingId is null)
            {
                fresh.Status = ProposalStatus.Removed;
                fresh.RejectionReason = reason;
                fresh.CuratorId = user!.Id;
                fresh.DecidedAt = now;
                db.ProposalEvents.Add(new ProposalEvent
                    { Id = Guid.NewGuid(), ProposalId = id, FromStatus = ProposalStatus.Approved, ToStatus = ProposalStatus.Removed, ActorId = user.Id, Reason = reason, At = now });
            }
            await db.Reports.Where(r => r.ProposalId == id && r.ClosedAt == null && (req.RecordingId == null || r.RecordingId == req.RecordingId))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user!.Id).SetProperty(r => r.Outcome, "removed"), ct);
            var where = req.RecordingId is null ? fresh.Place : recordings[0].Place;
            db.Record(now, user!.Id, req.RecordingId is null ? StaffActionKinds.FormRemoved : StaffActionKinds.VoiceRemoved,
                recording: req.RecordingId, language: fresh.LanguageCode, proposal: id,
                detail: $"{(where is null ? "" : "da " + where + " ")}di «{fresh.Text}» ({unit.Text})", reason: reason);
            await db.SaveChangesAsync(ct);
            // Tolta la forma, non è più quella del corso.
            await CourseChoices.PruneAsync(db, ct);
            await tx.CommitAsync(ct);
            foreach (var file in files) store.Delete(file);
            PublicEndpoints.Forget(cache, now);
            return Results.NoContent();
        }).LimitRemovals();

        // Chi amministra deve poter trovare una voce quando qualcuno scrive per farla togliere.
        app.MapGet("/v1/admin/voices", async (string? q, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var search = (q ?? "").Trim();
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var rows = await (from r in db.Recordings.AsNoTracking()
                              join p in db.Proposals on r.ProposalId equals p.Id
                              join u in db.Units on p.UnitId equals u.Id
                              join l in db.Languages on p.LanguageCode equals l.Code
                              where r.Status == RecordingStatus.Approved
                                    && (search == "" || EF.Functions.ILike(p.Text, pattern) || EF.Functions.ILike(u.Text, pattern) || EF.Functions.ILike(r.Place, pattern))
                              orderby r.DecidedAt descending
                              select new
                              {
                                  recordingId = r.Id, proposalId = p.Id, text = p.Text, unitText = u.Text, place = r.Place, languageName = l.Name,
                                  seconds = r.DurationMs / 1000.0, approvedAt = r.DecidedAt,
                              }).Take(50).ToListAsync(ct);
            return Results.Ok(rows);
        });
    }

    internal static IResult Audio(string reason) => Results.Json(new { error = "invalid_audio", reason }, statusCode: 422);

    /// <summary>Il modulo con il file della voce, entro la misura ammessa.</summary>
    internal static async Task<(IFormCollection?, IResult?)> ReadVoiceForm(HttpContext ctx, CancellationToken ct, long maxBytes = AudioConverter.MaxBytes)
    {
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = maxBytes + 64 * 1024;
        if (!ctx.Request.HasFormContentType) return (null, Results.BadRequest(new { error = "invalid_payload" }));
        try { return (await ctx.Request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = maxBytes + 64 * 1024 }, ct), null); }
        catch (Exception e) when (e is InvalidDataException or BadHttpRequestException) { return (null, Audio("too_big")); }
    }

    /// <summary>
    /// Salva insieme la proposta scritta e la sua voce: consenso, limiti, conversione del file.
    /// `prepare` controlla il testo; `also` aggiunge nella stessa transazione ciò che la proposta ha in più (un modo di dire).
    /// </summary>
    internal static async Task<IResult> SaveWithVoice(IFormCollection form, User user, Func<DateTimeOffset, Task<(TranslateEndpoints.Draft?, IResult?)>> prepare,
        Action<Proposal>? also, LimbasDb db, TimeProvider clock, AudioStore store, AudioConverter converter, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (draft, refused) = await prepare(now);
        if (refused is not null) return refused;
        if (!draft!.Variants) return Results.Json(new { error = "voice_not_allowed" }, statusCode: 422);
        if (draft.Place is null) return Results.Json(new { error = "invalid_text", errors = new[] { "comune_required" } }, statusCode: 422);

        var (input, notAllowed) = await ReadConsent(form, user, db, now, ct);
        if (notAllowed is not null) return notAllowed;
        var speaker = input!.Speaker;

        var id = draft.UnitId;
        var lower = draft.Text.ToLower();
        var place = draft.Place.ToLower();
        if (await db.Proposals.AsNoTracking().AnyAsync(p => p.UnitId == id && p.LanguageCode == draft.Language && p.AuthorId == user.Id
                && p.Status == ProposalStatus.Pending && p.Text.ToLower() == lower && p.Place != null && p.Place.ToLower() == place, ct))
            return Results.Json(new { error = "already_proposed" }, statusCode: 409);
        if (await VoicesOf(db, id, draft.Language, draft.Text, draft.Place, ct) >= MaxPerFormAndPlace)
            return Results.Json(new { error = "voice_limit" }, statusCode: 409);

        var (name, durationMs, converted) = await ConvertAsync(input.File, store, converter, ct);
        if (converted is not null) return converted;

        var saved = false;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // In fila: due invii insieme non superano i massimi, né della persona (prima) né della forma (poi).
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {user.Id} FOR NO KEY UPDATE", ct);
            if (await db.Recordings.CountAsync(r => r.AuthorId == user.Id && r.CreatedAt > now.AddHours(-1), ct) >= MaxPerHour)
                return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {id} FOR UPDATE", ct);
            // Sotto il blocco dell'unità anche «l'hai già mandata»: due invii insieme della stessa forma ne lasciano una sola.
            if (await db.Proposals.AsNoTracking().AnyAsync(p => p.UnitId == id && p.LanguageCode == draft.Language && p.AuthorId == user.Id
                    && p.Status == ProposalStatus.Pending && p.Text.ToLower() == lower && p.Place != null && p.Place.ToLower() == place, ct))
                return Results.Json(new { error = "already_proposed" }, statusCode: 409);
            if (await VoicesOf(db, id, draft.Language, draft.Text, draft.Place, ct) >= MaxPerFormAndPlace)
                return Results.Json(new { error = "voice_limit" }, statusCode: 409);
            var proposal = TranslateEndpoints.NewProposal(db, draft, user.Id, now);
            also?.Invoke(proposal);
            var recording = new Recording
            {
                Id = Guid.NewGuid(), ProposalId = proposal.Id, SubmittedProposalId = proposal.Id, AuthorId = user.Id, Place = draft.Place,
                OtherSpeaker = speaker == "other", ConsentVersion = ConsentVersion, ConsentAt = now, DurationMs = durationMs,
                FileName = name, CreatedAt = now,
            };
            db.Recordings.Add(recording);
            // Se la forma c'è già approvata la voce si aggiunge a lei: lo si dice a chi l'ha mandata.
            var approved = await db.Proposals.AsNoTracking().Where(x => x.UnitId == id && x.LanguageCode == draft.Language && x.Status == ProposalStatus.Approved
                    && x.Text.ToLower() == lower && x.Place != null && x.Place.ToLower() == place)
                .Select(x => new { x.Id, x.Text, x.Place }).FirstOrDefaultAsync(ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            saved = true;
            return Results.Json(new { id = proposal.Id, recordingId = recording.Id, warnings = draft.Warnings, addsTo = approved }, statusCode: 201);
        }
        finally
        {
            if (!saved) store.Delete(name);
        }
    }

    /// <summary>Chi parla e il file: il consenso (maggiorenne, e d'accordo se è un'altra persona), la versione del testo, il file e il limite orario.</summary>
    internal sealed record VoiceInput(string Speaker, IFormFile File);

    internal static async Task<(VoiceInput?, IResult?)> ReadConsent(IFormCollection form, User user, LimbasDb db, DateTimeOffset now, CancellationToken ct)
    {
        var speaker = form["speaker"].ToString();
        if (speaker is not ("self" or "other") || form["adult"] != "true" || (speaker == "other" && form["agreed"] != "true"))
            return (null, Results.Json(new { error = "consent_required" }, statusCode: 422));
        if (form["consentVersion"] != ConsentVersion) return (null, Results.Json(new { error = "consent_changed" }, statusCode: 409));

        var file = form.Files.GetFile("audio");
        if (file is null || file.Length == 0) return (null, Audio("missing"));
        if (file.Length > AudioConverter.MaxBytes) return (null, Audio("too_big"));
        if (await db.Recordings.CountAsync(r => r.AuthorId == user.Id && r.CreatedAt > now.AddHours(-1), ct) >= MaxPerHour)
            return (null, Results.Json(new { error = "too_many_requests" }, statusCode: 429));
        return (new VoiceInput(speaker, file), null);
    }

    /// <summary>Converte il file nel formato dell'archivio; il nome è quello da cancellare se poi non si salva.</summary>
    internal static async Task<(string? Name, int DurationMs, IResult? Refused)> ConvertAsync(IFormFile file, AudioStore store, AudioConverter converter, CancellationToken ct,
        long maxBytes = AudioConverter.MaxBytes, int maxSeconds = AudioConverter.MaxSeconds)
    {
        var name = AudioStore.NewName();
        await using var audio = file.OpenReadStream();
        var converted = await converter.ConvertAsync(audio, store.PathOf(name), ct, maxBytes, maxSeconds);
        if (converted.Error == "busy") return (null, 0, new BusyResult());
        if (converted.Error is { } why) return (null, 0, Audio(why));
        return (name, converted.DurationMs, null);
    }

    /// <summary>Un'altra voce sulla proposta di un'altra persona: il sostegno, con la voce.</summary>
    private static async Task<IResult> SupportWithVoice(Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
        AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, CancellationToken ct)
    {
        var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
        if (error is not null) return error;
        if (!uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
        var (form, bad) = await ReadVoiceForm(ctx, ct);
        if (bad is not null) return bad;

        var p = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Results.NotFound(new { error = "not_found" });
        if (p.Status != ProposalStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
        if (!await TranslateEndpoints.OpenFor(db, p.UnitId, p.LanguageCode, ct)) return Results.Json(new { error = "not_available" }, statusCode: 409);
        if (p.AuthorId == user.Id) return Results.Json(new { error = "own_proposal" }, statusCode: 403);
        if (!p.IsVariant || await db.ProposalForms.AnyAsync(f => f.ProposalId == id, ct)) return Results.Json(new { error = "voice_not_allowed" }, statusCode: 422);
        if (p.Place is null) return Results.Json(new { error = "place_required" }, statusCode: 422);
        if (PlaceLanguage.Mismatch(p.Place, p.LanguageCode) is { } mismatch) return mismatch;

        var now = clock.GetUtcNow();
        var (input, notAllowed) = await ReadConsent(form!, user, db, now, ct);
        if (notAllowed is not null) return notAllowed;
        if (await db.Supports.AnyAsync(s => s.ProposalId == id && s.UserId == user.Id && s.RecordingId != null, ct))
            return Results.Json(new { error = "already_supported" }, statusCode: 409);
        if (await VoicesOf(db, p.UnitId, p.LanguageCode, p.Text, p.Place, ct) >= MaxPerFormAndPlace)
            return Results.Json(new { error = "voice_limit" }, statusCode: 409);

        var (name, durationMs, refused) = await ConvertAsync(input!.File, store, converter, ct);
        if (refused is not null) return refused;

        var saved = false;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Stesso ordine di `SaveWithVoice`: prima la persona, poi la frase.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {user.Id} FOR NO KEY UPDATE", ct);
            if (await db.Recordings.CountAsync(r => r.AuthorId == user.Id && r.CreatedAt > now.AddHours(-1), ct) >= MaxPerHour)
                return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {p.UnitId} FOR UPDATE", ct);
            // Riletta sotto il blocco: se nel frattempo è passata di mano o decisa, il sostegno non si infila.
            var fresh = await db.Proposals.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            if (fresh.Status != ProposalStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
            var support = await db.Supports.SingleOrDefaultAsync(s => s.ProposalId == id && s.UserId == user.Id, ct);
            if (support?.RecordingId != null) return Results.Json(new { error = "already_supported" }, statusCode: 409);
            if (await VoicesOf(db, p.UnitId, p.LanguageCode, p.Text, p.Place, ct) >= MaxPerFormAndPlace)
                return Results.Json(new { error = "voice_limit" }, statusCode: 409);
            var recording = new Recording
            {
                Id = Guid.NewGuid(), ProposalId = id, SubmittedProposalId = id, AuthorId = user.Id, Place = p.Place,
                OtherSpeaker = input.Speaker == "other", ConsentVersion = ConsentVersion, ConsentAt = now, DurationMs = durationMs,
                FileName = name, CreatedAt = now,
            };
            db.Recordings.Add(recording);
            await db.SaveChangesAsync(ct);
            if (support is null) db.Supports.Add(new Support { ProposalId = id, UserId = user.Id, CreatedAt = now, RecordingId = recording.Id });
            else support.RecordingId = recording.Id;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            saved = true;
            return Results.Json(new { supports = await db.Supports.CountAsync(s => s.ProposalId == id, ct), recordingId = recording.Id }, statusCode: 201);
        }
        finally
        {
            if (!saved) store.Delete(name);
        }
    }

    /// <summary>Troppe conversioni insieme: 503, con quando riprovare.</summary>
    private sealed class BusyResult : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.Headers.RetryAfter = "30";
            return Results.Json(new { error = "busy" }, statusCode: 503).ExecuteAsync(ctx);
        }
    }

    /// <summary>Quante voci, approvate o in attesa, ha già quella grafia in quel paese per quel significato; contano solo quelle legate a una proposta in attesa o approvata.</summary>
    internal static Task<int> VoicesOf(LimbasDb db, Guid unitId, string language, string text, string place, CancellationToken ct)
    {
        var lower = text.ToLower();
        var where = place.ToLower();
        return db.Recordings.CountAsync(r => (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved) && r.Place.ToLower() == where
            && db.Proposals.Any(p => p.Id == r.ProposalId && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved)
                && p.UnitId == unitId && p.LanguageCode == language && p.Text.ToLower() == lower), ct);
    }

    private static async Task<(User?, IResult?, Proposal?)> Staff(Guid? proposalId, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401), null);
        if (!user.IsAdmin && (user.ConsentAt is null || string.IsNullOrEmpty(user.Nickname)))
            return (null, Results.Json(new { error = "profile_incomplete" }, statusCode: 403), null);
        var p = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == proposalId, ct);
        if (p is null) return (null, Results.NotFound(new { error = "not_found" }), null);
        if (!await Moderation.CanModerateAsync(db, user, p.LanguageCode, ct))
            return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403), null);
        return (user, null, p);
    }
}
