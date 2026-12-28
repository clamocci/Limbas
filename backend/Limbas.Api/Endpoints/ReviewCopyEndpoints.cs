// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Le copie in coda: «Approva e unisci» (una scelta, le altre chiuse) e «Chiudi come copia» (la forma c'è già approvata).</summary>
public static partial class ReviewEndpoints
{
    private const string OverLimit = "«{0}»{1} ha già tre voci: questa non entra.";

    /// <summary>`Copies` = le proposte che il curatore ha visto come copie della scelta; le voci della scelta si decidono come in approva.</summary>
    /// `SeenVoices` = le voci (della scelta e delle copie) che il curatore ha ascoltato: una voce in attesa che non c'è, arrivata dopo, ferma l'unione (409 `voices_changed`).
    public record MergeRequest(List<Guid>? Copies, string? Voice = null, string? VoiceReason = null, Dictionary<Guid, VoiceChoice>? SupporterVoices = null,
        string? Text = null, Dictionary<string, string?>? Forms = null, List<Guid>? SeenVoices = null);

    public static void MapReviewCopies(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/proposals/{id:guid}/merge", async (Guid id, MergeRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            if (req.Text is not null || req.Forms is not null) return Results.Json(new { error = "no_correction_in_merge" }, statusCode: 422);
            var wanted = (req.Copies ?? []).Distinct().ToList();
            if (wanted.Count == 0) return Results.Json(new { error = "no_copies" }, statusCode: 422);
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            if (!proposal!.IsVariant || wanted.Contains(id)) return Results.Json(new { error = "not_a_copy" }, statusCode: 422);
            var (unitText, slug) = await TextAndProject(db, proposal.UnitId, ct);
            if (slug == CourseProject.Slug && await CourseView.ByUnitAsync(db, proposal.UnitId, ct) is { HasFields: true }) return Results.Json(new { error = "no_fields" }, statusCode: 422);
            var lowerText = proposal.Text.ToLower();
            var lowerPlace = proposal.Place?.ToLower();
            var found = await db.Proposals.AsNoTracking().Where(x => wanted.Contains(x.Id) && x.UnitId == proposal.UnitId && x.LanguageCode == proposal.LanguageCode
                && x.Text.ToLower() == lowerText && (x.Place == null ? lowerPlace == null : x.Place.ToLower() == lowerPlace)).CountAsync(ct);
            if (found != wanted.Count) return Results.Json(new { error = "not_a_copy" }, statusCode: 422);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal.UnitId} FOR UPDATE", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {proposal.UnitId} AND \"LanguageCode\" = {proposal.LanguageCode} FOR UPDATE", ct);
            var fresh = await db.Proposals.SingleAsync(p => p.Id == id, ct);
            if (fresh.Status != ProposalStatus.Pending) return Results.Json(new { error = "already_decided" }, statusCode: 409);
            if (await DuplicateApproved(db, fresh.UnitId, fresh.LanguageCode, fresh.Text, fresh.Place, fresh.Id, ct))
                return Results.Json(new { error = "duplicate_variant" }, statusCode: 409);
            // Le copie già decise nel frattempo si saltano: non si fallisce.
            var copies = await db.Proposals.Where(p => wanted.Contains(p.Id) && p.Status == ProposalStatus.Pending).ToListAsync(ct);
            var skipped = wanted.Where(w => copies.All(c => c.Id != w)).ToList();
            // Una copia propria segue la regola delle decisioni singole: con un altro curatore la decide lui, altrimenti resta segnata.
            if (copies.Any(c => c.AuthorId == user!.Id) && await db.AnotherCuratorAsync(user!.Id, fresh.LanguageCode, ct))
                return Results.Json(new { error = "own_proposal" }, statusCode: 403);
            if (!CourseView.CheckText(slug, null, true, unitText, fresh.Text).Ok) return Results.Json(new { error = "invalid_text" }, statusCode: 422);

            if (slug == PhraseProjects.Sayings)
            {
                var detail = await db.Sayings.SingleAsync(d => d.ProposalId == id, ct);
                if (await ApproveSaying(db, new ApproveRequest(null), fresh, detail, user!.Id, now, ct) is { } refused) return refused;
            }

            // Le voci della scelta si decidono una per una; quelle delle copie entrano tutte, finché c'è posto (D1).
            var chosenVoices = await db.Recordings.Where(r => r.ProposalId == id && r.Status == RecordingStatus.Pending).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            var copyIds = copies.Select(c => c.Id).ToList();
            var copyVoices = await db.Recordings.Where(r => copyIds.Contains(r.ProposalId) && r.Status == RecordingStatus.Pending).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            // Nessuna voce entra senza essere stata ascoltata: una arrivata dopo che il curatore ha aperto la scheda ferma l'unione, e la pagina si ricarica.
            var seen = (req.SeenVoices ?? []).ToHashSet();
            if (chosenVoices.Concat(copyVoices).Any(v => !seen.Contains(v.Id))) return Results.Json(new { error = "voices_changed" }, statusCode: 409);
            var own = chosenVoices.Where(r => r.AuthorId == fresh.AuthorId).ToList();
            var supporterVoices = chosenVoices.Except(own).ToList();
            var decisions = new List<(Recording Voice, bool Keep, string? Reason)>();
            foreach (var v in own)
            {
                if (req.Voice is not ("approve" or "reject")) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                var keep = req.Voice == "approve";
                var why = keep ? null : (req.VoiceReason ?? "").Trim();
                if (!keep && (why!.Length is 0 or > 500 || TextRules.HasHidden(why, TextRules.EmojiJoiner))) return Results.Json(new { error = "reason_required" }, statusCode: 400);
                decisions.Add((v, keep, why));
            }
            foreach (var v in supporterVoices)
            {
                var choice = req.SupporterVoices?.GetValueOrDefault(v.Id);
                if (choice?.Voice is not ("approve" or "reject")) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                var keep = choice.Voice == "approve";
                var why = keep ? null : (choice.Reason ?? "").Trim();
                if (!keep && (why!.Length is 0 or > 500 || TextRules.HasHidden(why, TextRules.EmojiJoiner))) return Results.Json(new { error = "reason_required" }, statusCode: 400);
                decisions.Add((v, keep, why));
            }
            decisions.AddRange(copyVoices.Select(v => (v, true, (string?)null)));

            var approvedVoices = fresh.Place is null ? 0 : await ApprovedVoices(db, fresh.UnitId, fresh.LanguageCode, fresh.Text, fresh.Place, ct);
            int added = 0, over = 0;
            var overReason = string.Format(OverLimit, fresh.Text, fresh.Place is null ? "" : " per " + fresh.Place);
            foreach (var (voice, keep, why) in decisions)
            {
                var enters = keep && approvedVoices < VoiceEndpoints.MaxPerFormAndPlace;
                if (enters) { approvedVoices++; added++; }
                else if (keep) over++;
                voice.Status = enters ? RecordingStatus.Approved : RecordingStatus.Rejected;
                voice.Reason = enters ? null : keep ? overReason : why;
                voice.ProposalId = fresh.Id;
                voice.DecidedById = user!.Id;
                voice.DecidedAt = now;
            }

            fresh.Status = ProposalStatus.Approved;
            fresh.CuratorId = user!.Id;
            fresh.DecidedAt = now;
            db.ProposalEvents.Add(Event(fresh.Id, ProposalStatus.Pending, ProposalStatus.Approved, user.Id, fresh.AuthorId == user.Id ? "autoapprovazione" : null, now));
            foreach (var c in copies)
            {
                c.Status = ProposalStatus.Superseded;
                c.CuratorId = user.Id;
                c.DecidedAt = now;
                db.ProposalEvents.Add(Event(c.Id, ProposalStatus.Pending, ProposalStatus.Superseded, user.Id, MergePrefix + fresh.Id, now));
            }
            // Un'unione conta una decisione sola: la scelta; se è la propria (unico curatore) resta segnato.
            if (fresh.AuthorId == user.Id) db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: fresh.LanguageCode, proposal: fresh.Id, detail: fresh.Text);
            foreach (var mine in copies.Where(c => c.AuthorId == user.Id))
                db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: mine.LanguageCode, proposal: mine.Id, detail: mine.Text);
            await db.SaveChangesAsync(ct);
            await CourseChoices.PruneAsync(db, ct);

            var everyone = new[] { fresh }.Concat(copies).ToList();
            var authors = everyone.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value).Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => authors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var people = everyone.Select(p => p.AuthorNameHidden ? "una persona" : Display(p.AuthorId is { } a ? names.GetValueOrDefault(a) : null)).ToList();
            await tx.CommitAsync(ct);
            PublicEndpoints.Forget(cache, now);
            return Results.Ok(new { approvedId = fresh.Id, text = fresh.Text, place = fresh.Place, voicesAdded = added, voicesOver = over, closed = copyIds, skipped, people });
        });

        app.MapPost("/v1/proposals/{id:guid}/close-as-copy", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal!.UnitId} FOR UPDATE", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {proposal.UnitId} AND \"LanguageCode\" = {proposal.LanguageCode} FOR UPDATE", ct);
            var fresh = await db.Proposals.SingleAsync(p => p.Id == id, ct);
            if (fresh.Status != ProposalStatus.Pending) return Results.Json(new { error = "already_decided" }, statusCode: 409);
            var existing = fresh.IsVariant
                ? await SameForm(db, fresh.UnitId, fresh.LanguageCode, fresh.Text, fresh.Place, fresh.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) : null;
            if (existing is null) return Results.Json(new { error = "not_a_copy" }, statusCode: 409);

            var where = fresh.Place is null ? "" : " per " + fresh.Place;
            var full = fresh.Place is not null && await ApprovedVoices(db, fresh.UnitId, fresh.LanguageCode, fresh.Text, fresh.Place, ct) >= VoiceEndpoints.MaxPerFormAndPlace;
            var reason = $"«{fresh.Text}»{where} c'era già{(full ? ", con tre voci" : "")}.";
            fresh.Status = ProposalStatus.Superseded;
            fresh.RejectionReason = reason;
            fresh.CuratorId = user!.Id;
            fresh.DecidedAt = now;
            db.ProposalEvents.Add(Event(fresh.Id, ProposalStatus.Pending, ProposalStatus.Superseded, user.Id, CopyPrefix + existing, now));
            foreach (var v in await db.Recordings.Where(r => r.ProposalId == id && r.Status == RecordingStatus.Pending).ToListAsync(ct))
            {
                v.Status = RecordingStatus.Rejected;
                v.Reason = reason + " La voce non entra.";
                v.DecidedById = user.Id;
                v.DecidedAt = now;
            }
            if (fresh.AuthorId == user.Id)
                db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: fresh.LanguageCode, proposal: fresh.Id, detail: fresh.Text, reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { approvedId = existing, reason });
        });
    }
}
