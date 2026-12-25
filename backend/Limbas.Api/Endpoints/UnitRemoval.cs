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
/// «Togli la parola» (o la frase italiana): l'unità si spegne, le sue proposte diventano «removed» con il motivo, le segnalazioni si chiudono.
/// Le righe restano nel database e nel registro dello staff; i file delle voci seguono <see cref="Release"/>, come quando si toglie una forma.
/// La può togliere chi amministra, o un curatore se c'è almeno una forma approvata di una sua lingua e nessuna forma, approvata o in attesa, di altre.
/// </summary>
public static class UnitRemoval
{
    public record Request(string? Reason);

    public static void MapUnitRemoval(this IEndpointRouteBuilder app) =>
        app.MapPost("/v1/units/{id:guid}/remove", (Guid id, Request req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
                AudioStore store, IMemoryCache cache, CancellationToken ct) =>
            RemoveAsync(id, [PublicEndpoints.ArchiveId, WordProjects.LocalId], req, ctx, auth, db, clock, store, cache, ct)).LimitRemovals();

    /// <summary>
    /// Il file di una voce tolta. Se la toglie un curatore resta per il tempo delle rifiutate (<see cref="Cleanup.RejectedVoiceGrace"/>: non si
    /// ascolta più, poi lo cancella la pulizia). Se la toglie chi amministra (le richieste di cancellazione arrivano lì) o chi l'ha registrata
    /// va via subito: si torna il nome del file, da cancellare a transazione conclusa.
    /// </summary>
    internal static string? Release(Recording recording, User user)
    {
        if (!user.IsAdmin && recording.AuthorId != user.Id) return null;
        var file = recording.FileName;
        recording.FileName = null;
        return file;
    }

    internal static async Task<IResult> RemoveAsync(Guid id, Guid[] projects, Request req, HttpContext ctx, AuthService auth, LimbasDb db,
        TimeProvider clock, AudioStore store, IMemoryCache cache, CancellationToken ct)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length is 0 or > 500 || TextRules.HasHidden(reason, TextRules.EmojiJoiner)) return Results.Json(new { error = "reason_required" }, statusCode: 400);
        if (!user.IsAdmin && (user.ConsentAt is null || string.IsNullOrEmpty(user.Nickname)))
            return Results.Json(new { error = "profile_incomplete" }, statusCode: 403);
        var mine = await db.Curators.Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).ToListAsync(ct);
        if (!user.IsAdmin && mine.Count == 0) return Results.Json(new { error = "not_a_curator" }, statusCode: 403);
        var now = clock.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {id} FOR UPDATE", ct);
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id && u.Active && projects.Contains(u.ProjectId), ct);
        if (unit is null) return Results.NotFound(new { error = "not_found" });
        var live = await db.Proposals.Where(p => p.UnitId == id && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Pending)).ToListAsync(ct);
        // Senza forme approvate di una lingua sua (quelle in attesa non contano) la parola vale per tutte le lingue: la toglie solo l'amministratore.
        if (!user.IsAdmin && (!live.Any(p => p.Status == ProposalStatus.Approved && mine.Contains(p.LanguageCode)) || live.Any(p => !mine.Contains(p.LanguageCode)))) return Results.Json(new { error = "other_languages" }, statusCode: 403);

        var ids = live.Select(p => p.Id).ToList();
        var recordings = await db.Recordings.Where(r => ids.Contains(r.ProposalId)
            && (r.Status == RecordingStatus.Approved || r.Status == RecordingStatus.Pending)).ToListAsync(ct);
        var files = new List<string?>();
        foreach (var r in recordings)
        {
            r.Status = RecordingStatus.Removed;
            r.Reason = reason;
            r.DecidedById = user.Id;
            r.DecidedAt = now;
            files.Add(Release(r, user));
        }
        foreach (var p in live)
        {
            db.ProposalEvents.Add(new ProposalEvent
                { Id = Guid.NewGuid(), ProposalId = p.Id, FromStatus = p.Status, ToStatus = ProposalStatus.Removed, ActorId = user.Id, Reason = reason, At = now });
            p.Status = ProposalStatus.Removed;
            p.RejectionReason = reason;
            p.CuratorId = user.Id;
            p.DecidedAt = now;
        }
        var all = db.Proposals.Where(p => p.UnitId == id).Select(p => p.Id);
        await db.Reports.Where(r => all.Contains(r.ProposalId) && r.ClosedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.ClosedById, user.Id).SetProperty(r => r.Outcome, "removed"), ct);

        var phrase = unit.ProjectId == PhraseProjects.DailyId;
        unit.Active = false;
        if (!phrase)
        {
            // Senza migrazione: i caricamenti (load-words, load-course) non toccano le parole «aggiunte da una persona», quindi non la riaccendono.
            // La priorità non è zero perché la pulizia delle proposte rifiutate cancella le unità aggiunte rimaste vuote: cancellata, il caricamento la rifarebbe.
            unit.AddedByPeople = true;
            unit.Priority = Math.Max(unit.Priority, 1);
        }
        db.Record(now, user.Id, phrase ? StaffActionKinds.PhraseRemoved : StaffActionKinds.WordRemoved, detail: $"«{unit.Text}»", reason: reason);
        await db.SaveChangesAsync(ct);
        await CourseChoices.PruneAsync(db, ct);
        await tx.CommitAsync(ct);
        foreach (var file in files) store.Delete(file);
        PublicEndpoints.Forget(cache, now);
        return Results.NoContent();
    }
}
